using System.Numerics;
using System.Runtime.ExceptionServices;
using Raylib_cs;
using static CardGame.Visuals;

namespace CardGame;

/// <summary>
/// Alternative implementation of Gameplay.cs, written with async / await.
///
/// There is no State enum here: the combat is plain sequential code
/// (RunAsync -> CombatAsync -> PlayerTurnAsync / EnemyTurnAsync), and the
/// "current state" is simply where the code is awaiting.
///
/// Everything runs on the main thread, one step per frame: a small frame
/// scheduler (Wait, NextFrame, Until, Tween) completes the awaited tasks
/// from Update(), so the code after each "await" runs there. No Task.Delay,
/// no Task.Run, no thread: the game stays deterministic and raylib is only
/// called from the main thread.
/// </summary>
public static class GameplayAsync
{
    // =====================================================================
    // VARIABLES (flat, like in Gameplay.cs)
    // =====================================================================

    // ---- Constants ------------------------------------------------------
    const int DeckSize = 12, HandSize = 5, MaxHand = 10, StartEnergy = 3, StartHp = 70;
    const float BannerDuration = 1.3f;

    // ---- Run ------------------------------------------------------------
    static int combatNumber;
    static int turnNumber;
    static readonly List<Card> deck = new();

    // ---- Player ---------------------------------------------------------
    static int playerHp, playerMaxHp, playerBlock, playerEnergy, playerMaxEnergy;
    static int playerStrength, playerWeak, playerVulnerable;
    static float playerDisplayHp, playerFlash, playerHitShake, playerLungeT;

    // ---- Piles ----------------------------------------------------------
    static readonly List<Card> drawPile = new();
    static readonly List<Card> hand = new();
    static readonly List<Card> discardPile = new();
    static readonly List<Card> flyingCards = new();   // visual only: cards on their way to the discard pile

    // ---- Enemies --------------------------------------------------------
    static readonly List<Enemy> enemies = new();

    // ---- What the sequence currently allows (read by input and drawing) --
    static bool choosingCard;      // the player may click a card or end the turn
    static Card? targetingCard;    // the arrow is shown from this card
    static Card? playingCard;      // card flying to the center

    // ---- Input of this frame --------------------------------------------
    static Vector2 mouse;
    static bool click, cancel, endTurnKey;
    static int hoveredCard = -1;
    static Enemy? hoveredEnemy;
    static bool endTurnHovered;

    // ---- Effects --------------------------------------------------------
    static readonly List<FloatingText> floatingTexts = new();
    static float screenShake;
    static float fadeAlpha = 1f;
    static string bannerText = "";
    static float bannerProgress;
    static int bannerId;
    static float energyPulse, drawPilePulse, discardPilePulse;
    static bool endScreenShown, endScreenWin;
    static float endScreenStart;

    // ---- Scheduler ------------------------------------------------------
    static float clock;
    static readonly List<(float at, TaskCompletionSource tcs)> timers = new();
    static readonly List<(Func<bool> condition, TaskCompletionSource tcs)> conditions = new();
    static FrameContext context = new();
    static Task? mainTask;
    static Exception? backgroundError;
    static CancellationTokenSource combatCts = new();

    // =====================================================================
    // INIT / UPDATE / DRAW : called by Program
    // =====================================================================

    public static void Init()
    {
        // Fresh scheduler: tasks of a previous run are dropped and never resume.
        context = new FrameContext();
        SynchronizationContext.SetSynchronizationContext(context);
        timers.Clear();
        conditions.Clear();
        clock = 0;
        backgroundError = null;
        Game.Actions.Clear();

        floatingTexts.Clear();
        flyingCards.Clear();
        screenShake = 0;
        fadeAlpha = 1;
        bannerProgress = 0;
        endScreenShown = false;
        choosingCard = false;
        targetingCard = null;
        playingCard = null;

        // Starts the game: runs synchronously until its first await.
        mainTask = RunAsync();
    }

    public static void Update(float dt)
    {
        // 1. Input of this frame, read by the awaited conditions.
        mouse = Raylib.GetMousePosition();
        click = Raylib.IsMouseButtonPressed(MouseButton.Left);
        cancel = Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsKeyPressed(KeyboardKey.Escape);
        endTurnKey = Raylib.IsKeyPressed(KeyboardKey.E);
        hoveredCard = choosingCard ? HandCardAt(mouse, hand.Count) : -1;
        hoveredEnemy = targetingCard != null ? EnemyAt(mouse, enemies) : null;
        endTurnHovered = choosingCard && Raylib.CheckCollisionPointRec(mouse, EndTurnButton);

        // 2. Advance the game: completes the due waits, runs the continuations.
        Tick(dt);

        // 3. Frame-by-frame smoothing (the rest is animated by tweens).
        UpdateVisuals(dt);

        // 4. A bug in the async code must not go unnoticed.
        if (mainTask is { IsFaulted: true })
            ExceptionDispatchInfo.Capture(mainTask.Exception!.InnerException!).Throw();
        if (backgroundError != null)
            ExceptionDispatchInfo.Capture(backgroundError).Throw();
    }

    public static void Draw()
    {
        BeginWorld(screenShake);
        DrawBackground();
        DrawPlayer(playerHp, playerMaxHp, playerDisplayHp, playerBlock, playerStrength, playerWeak, playerVulnerable,
                   playerFlash, playerHitShake, playerLungeT);
        for (int i = 0; i < enemies.Count; i++)
        {
            var e = enemies[i];
            DrawEnemy(e, i, targetingCard != null && hoveredEnemy == e, EnemyDamage(e, e.IntentValue));
        }
        DrawPiles(drawPile.Count, discardPile.Count - flyingCards.Count, drawPilePulse, discardPilePulse);
        DrawEnergy(playerEnergy, playerMaxEnergy, energyPulse);
        DrawEndTurnButton(choosingCard, endTurnHovered, choosingCard && hand.All(c => c.Cost > playerEnergy));
        DrawHand(hand, RaisedCard(), flyingCards, c => choosingCard && c.Cost <= playerEnergy, playerEnergy);
        if (playingCard != null)
            DrawCard(playingCard, 1, true, playerEnergy);
        if (targetingCard != null)
            DrawTargetingArrow(targetingCard.Pos - new Vector2(0, CardH * HoverScale / 2), mouse, hoveredEnemy != null);
        foreach (var t in floatingTexts)
            DrawFloatingText(t);
        DrawTopInfo(combatNumber, turnNumber, deck.Count, targetingCard != null);
        EndWorld();

        BeginScreen();
        DrawBanner(bannerText, bannerProgress);
        if (endScreenShown)
            DrawEndScreen(endScreenWin, clock - endScreenStart);
        DrawFade(fadeAlpha);
        EndScreen();
    }

    // =====================================================================
    // THE GAME : the main gameplay sequence, as sequential async code
    // =====================================================================

    static async Task RunAsync()
    {
        NewRun();
        while (true)
        {
            combatCts = new CancellationTokenSource();
            StartCombat();

            // The combat never returns by itself: it is cancelled when it is over.
            try
            {
                await CombatAsync(combatCts.Token);
            }
            catch (OperationCanceledException) when (combatCts.IsCancellationRequested)
            {
            }

            choosingCard = false;
            targetingCard = null;
            playingCard = null;
            bool win = playerHp > 0;

            await EndScreenAsync(win);
            await Tween(0.5f, t => fadeAlpha = t);
            endScreenShown = false;
            if (!win)
                NewRun();
        }
    }

    static async Task CombatAsync(CancellationToken ct)
    {
        await Tween(0.5f, t => fadeAlpha = 1 - t, ct);
        Fire(BannerAsync($"Combat {combatNumber}"));

        // All enemies drop in together, each with its own delay.
        await Task.WhenAll(enemies.Select((e, i) => SpawnAsync(e, 0.15f + i * 0.2f, ct)));
        await Wait(0.5f, ct);

        while (true)
        {
            await PlayerTurnAsync(ct);
            await EnemyTurnAsync(ct);
        }
    }

    static async Task PlayerTurnAsync(CancellationToken ct)
    {
        turnNumber++;
        playerBlock = 0;
        playerEnergy = playerMaxEnergy;
        energyPulse = 1;
        Fire(BannerAsync("Your Turn"));
        await Wait(0.6f, ct);

        for (int i = 0; i < HandSize; i++)
        {
            DrawOneCard();
            await Wait(0.12f, ct);
        }

        // Play cards until the player ends the turn.
        while (true)
        {
            var card = await ChooseCardOrEndTurnAsync(ct);
            if (card == null)
                break;

            if (card.Cost > playerEnergy)
            {
                card.Shake = 1;
                AddText(card.Pos - new Vector2(0, 150), "Not enough energy", new Color(255, 200, 80, 255), 26);
                continue;
            }

            Enemy? target = null;
            if (card.Target == CardTarget.Enemy)
            {
                target = await PickTargetAsync(card, ct);
                if (target == null)
                    continue;   // cancelled: back to choosing a card
            }

            await PlayCardAsync(card, target, ct);
        }

        // End of the turn
        if (playerWeak > 0) playerWeak--;
        if (playerVulnerable > 0) playerVulnerable--;
        await DiscardHandAsync(ct);
    }

    static async Task EnemyTurnAsync(CancellationToken ct)
    {
        Fire(BannerAsync("Enemy Turn"));
        foreach (var e in enemies)
            e.Block = 0;
        await Wait(0.9f, ct);

        foreach (var e in enemies.ToList())
        {
            if (e.Dead) continue;
            var lunge = LungeAsync(e);   // starts now, runs in parallel
            await Wait(0.2f, ct);
            e.ExecuteIntent();
            await ResolveActionsAsync(ct);
            await lunge;
        }

        foreach (var e in enemies)
        {
            if (e.Dead) continue;
            if (e.Weak > 0) e.Weak--;
            if (e.Vulnerable > 0) e.Vulnerable--;
            e.Turn++;
            e.ChooseIntent(Game.Rng);
            Fire(Tween(0.35f, t => e.IntentPop = 1 - t));
        }
        await Wait(0.4f, ct);
    }

    // ---- Player choices -------------------------------------------------

    /// <summary>Waits for a click on a card (returns it) or for the end of the turn (returns null).</summary>
    static async Task<Card?> ChooseCardOrEndTurnAsync(CancellationToken ct)
    {
        choosingCard = true;
        using var choice = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var cardClicked = ClickedCardAsync(choice.Token);
            var endTurn = Until(() => (click && endTurnHovered) || endTurnKey, choice.Token);

            var first = await Task.WhenAny(cardClicked, endTurn);
            ct.ThrowIfCancellationRequested();
            return first == cardClicked ? await cardClicked : null;
        }
        finally
        {
            choice.Cancel();      // stops the wait that lost the race
            choosingCard = false;
        }
    }

    static async Task<Card> ClickedCardAsync(CancellationToken ct)
    {
        await Until(() => click && hoveredCard >= 0, ct);
        return hand[hoveredCard];
    }

    /// <summary>Shows the targeting arrow. Returns the clicked enemy, or null if the player cancels.</summary>
    static async Task<Enemy?> PickTargetAsync(Card card, CancellationToken ct)
    {
        targetingCard = card;
        using var picking = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            var picked = Until(() => click && hoveredEnemy != null, picking.Token);
            var cancelled = Until(() => cancel || (click && hoveredEnemy == null), picking.Token);

            var first = await Task.WhenAny(picked, cancelled);
            ct.ThrowIfCancellationRequested();
            return first == picked ? hoveredEnemy : null;
        }
        finally
        {
            picking.Cancel();
            targetingCard = null;
        }
    }

    // ---- Cards ------------------------------------------------------------

    static async Task PlayCardAsync(Card card, Enemy? target, CancellationToken ct)
    {
        playerEnergy -= card.Cost;
        energyPulse = 1;
        hand.Remove(card);
        playingCard = card;

        // Fly to the center of the screen.
        var from = card.Pos;
        float fromRot = card.Rot, fromScale = card.Scale;
        await Tween(0.22f, t =>
        {
            float k = EaseOut(t);
            card.Pos = Vector2.Lerp(from, PlayPos, k);
            card.Rot = Lerp(fromRot, 0, k);
            card.Scale = Lerp(fromScale, 1.35f, k);
        }, ct);

        playingCard = null;
        card.Play(target);
        Fire(FlyToDiscardAsync(card));
        await ResolveActionsAsync(ct);
    }

    /// <summary>Discards the hand: the cards leave one after the other, then we wait for all of them.</summary>
    static async Task DiscardHandAsync(CancellationToken ct)
    {
        var flights = new List<Task>();
        while (hand.Count > 0)
        {
            var card = hand[^1];
            hand.RemoveAt(hand.Count - 1);
            flights.Add(FlyToDiscardAsync(card));
            await Wait(0.06f, ct);
        }
        await Task.WhenAll(flights);
    }

    static async Task FlyToDiscardAsync(Card card)
    {
        discardPile.Add(card);
        flyingCards.Add(card);
        var from = card.Pos;
        float fromRot = card.Rot, fromScale = card.Scale;
        await Tween(0.35f, t =>
        {
            if (!flyingCards.Contains(card)) return;   // drawn again by a reshuffle meanwhile
            float k = EaseIn(t);
            card.Pos = Vector2.Lerp(from, DiscardPilePos, k);
            card.Rot = Lerp(fromRot, 40, k);
            card.Scale = Lerp(fromScale, 0.25f, k);
        });
        if (flyingCards.Remove(card))
            discardPilePulse = 1;
    }

    static void DrawOneCard()
    {
        if (hand.Count >= MaxHand)
        {
            AddText(new Vector2(640, 480), "Hand is full", Color.White, 26);
            return;
        }
        if (drawPile.Count == 0)
        {
            if (discardPile.Count == 0)
                return;
            drawPile.AddRange(discardPile);
            discardPile.Clear();
            Shuffle(drawPile);
            foreach (var c in drawPile)
                flyingCards.Remove(c);
            drawPilePulse = 1;
            AddText(DrawPilePos - new Vector2(-20, 80), "Shuffle!", new Color(180, 220, 255, 255), 26);
        }
        var card = drawPile[^1];
        drawPile.RemoveAt(drawPile.Count - 1);
        flyingCards.Remove(card);
        card.Pos = DrawPilePos;
        card.Scale = 0.3f;
        card.Rot = -30;
        card.Shake = 0;
        hand.Add(card);
        drawPilePulse = 1;
    }

    // =====================================================================
    // ACTIONS : resolution of the actions queued by cards and enemies
    // =====================================================================

    static async Task ResolveActionsAsync(CancellationToken ct)
    {
        while (Game.Actions.Count > 0)
        {
            await ExecuteActionAsync(Game.Actions.Dequeue(), ct);

            if (playerHp <= 0 || enemies.All(e => e.Dead))
            {
                // Combat over: cancel everything that belongs to it.
                Game.Actions.Clear();
                combatCts.Cancel();
                ct.ThrowIfCancellationRequested();
            }
        }
    }

    static async Task ExecuteActionAsync(GameAction a, CancellationToken ct)
    {
        switch (a.Type)
        {
            case ActionType.DamageEnemy:
                if (a.Target == null || a.Target.Dead) break;
                HitEnemy(a.Target, a.Amount);
                await Wait(0.25f, ct);
                break;

            case ActionType.DamageAllEnemies:
                // Every enemy is hit, in a quick ripple, and we wait for the whole ripple.
                var targets = enemies.Where(e => !e.Dead).ToList();
                await Task.WhenAll(targets.Select((e, i) => HitEnemyAfterAsync(e, a.Amount, i * 0.07f, ct)));
                await Wait(0.2f, ct);
                break;

            case ActionType.DamageRandomEnemy:
                var alive = enemies.Where(e => !e.Dead).ToList();
                if (alive.Count == 0) break;
                HitEnemy(alive[Game.Rng.Next(alive.Count)], a.Amount);
                await Wait(0.2f, ct);
                break;

            case ActionType.DamagePlayer:
                if (a.Source == null || a.Source.Dead) break;
                HitPlayer(a.Source, a.Amount);
                await Wait(0.3f, ct);
                break;

            case ActionType.PlayerBlock:
                playerBlock += a.Amount;
                AddText(PlayerHome + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                await Wait(0.15f, ct);
                break;

            case ActionType.EnemyBlock:
                if (a.Source == null || a.Source.Dead) break;
                a.Source.Block += a.Amount;
                AddText(a.Source.Home + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                await Wait(0.25f, ct);
                break;

            case ActionType.DrawCard:
                DrawOneCard();
                await Wait(0.12f, ct);
                break;

            case ActionType.GainEnergy:
                playerEnergy += a.Amount;
                energyPulse = 1;
                AddText(EnergyPos + new Vector2(0, -50), $"+{a.Amount} Energy", new Color(255, 200, 80, 255), 28);
                await Wait(0.15f, ct);
                break;

            case ActionType.LoseHp:
                playerHp = Math.Max(0, playerHp - a.Amount);
                Fire(PlayerHurtAsync(0.6f));
                AddText(PlayerHome + new Vector2(0, -90), $"-{a.Amount}", new Color(255, 80, 80, 255), 40);
                await Wait(0.2f, ct);
                break;

            case ActionType.StatusEnemy:
                if (a.Target == null || a.Target.Dead) break;
                AddStatus(a.Target, a.Status, a.Amount);
                await Wait(0.15f, ct);
                break;

            case ActionType.StatusAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead))
                    AddStatus(e, a.Status, a.Amount);
                await Wait(0.3f, ct);
                break;

            case ActionType.StatusPlayer:
                switch (a.Status)
                {
                    case StatusKind.Strength: playerStrength += a.Amount; break;
                    case StatusKind.Weak: playerWeak += a.Amount; break;
                    case StatusKind.Vulnerable: playerVulnerable += a.Amount; break;
                }
                AddText(PlayerHome + new Vector2(0, -110), $"+{a.Amount} {a.Status}", StatusColor(a.Status), 28);
                await Wait(0.2f, ct);
                break;

            case ActionType.Say:
                if (a.Source == null || a.Source.Dead) break;
                AddText(a.Source.Home + new Vector2(0, -100), a.Text ?? "", new Color(255, 120, 100, 255), 30);
                await Wait(0.4f, ct);
                break;
        }
    }

    static async Task HitEnemyAfterAsync(Enemy e, int baseDamage, float delay, CancellationToken ct)
    {
        await Wait(delay, ct);
        if (!e.Dead)
            HitEnemy(e, baseDamage);
    }

    static void AddStatus(Enemy e, StatusKind status, int amount)
    {
        switch (status)
        {
            case StatusKind.Strength: e.Strength += amount; break;
            case StatusKind.Weak: e.Weak += amount; break;
            case StatusKind.Vulnerable: e.Vulnerable += amount; break;
        }
        Fire(Tween(0.3f, t => e.IntentPop = 0.6f * (1 - t)));
        AddText(e.Home + new Vector2(0, -110), $"+{amount} {status}", StatusColor(status), 28);
    }

    static int PlayerDamage(int baseDamage, Enemy target)
    {
        float d = baseDamage + playerStrength;
        if (playerWeak > 0) d *= 0.75f;
        if (target.Vulnerable > 0) d *= 1.5f;
        return Math.Max(0, (int)d);
    }

    static int EnemyDamage(Enemy source, int baseDamage)
    {
        float d = baseDamage + source.Strength;
        if (source.Weak > 0) d *= 0.75f;
        if (playerVulnerable > 0) d *= 1.5f;
        return Math.Max(0, (int)d);
    }

    static void HitEnemy(Enemy e, int baseDamage)
    {
        int damage = PlayerDamage(baseDamage, e);
        int blocked = Math.Min(e.Block, damage);
        e.Block -= blocked;
        int hpLoss = damage - blocked;
        e.Hp = Math.Max(0, e.Hp - hpLoss);
        screenShake = Math.Max(screenShake, 4 + hpLoss * 0.4f);
        Fire(PlayerLungeAsync());
        Fire(Tween(0.35f, t => { e.Flash = 1 - t; e.HitShake = 1 - t; }));
        var at = e.Home + new Vector2(Game.Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 90, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
        if (e.Hp <= 0)
        {
            e.Dead = true;
            Fire(Tween(0.7f, t => e.DeathT = t));
        }
    }

    static void HitPlayer(Enemy source, int baseDamage)
    {
        int damage = EnemyDamage(source, baseDamage);
        int blocked = Math.Min(playerBlock, damage);
        playerBlock -= blocked;
        int hpLoss = damage - blocked;
        playerHp = Math.Max(0, playerHp - hpLoss);
        screenShake = Math.Max(screenShake, 6 + hpLoss * 0.6f);
        Fire(PlayerHurtAsync(1));
        var at = PlayerHome + new Vector2(Game.Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 70, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
    }

    // =====================================================================
    // ANIMATIONS : each one is a small async method
    // =====================================================================

    static async Task SpawnAsync(Enemy e, float delay, CancellationToken ct)
    {
        e.SpawnT = 0;
        await Wait(delay, ct);
        await Tween(0.4f, t => e.SpawnT = t, ct);
    }

    static async Task LungeAsync(Enemy e)
    {
        await Tween(0.45f, t => e.LungeT = t);
        e.LungeT = 0;
    }

    static async Task PlayerLungeAsync()
    {
        await Tween(0.33f, t => playerLungeT = t);
        playerLungeT = 0;
    }

    static Task PlayerHurtAsync(float strength) =>
        Tween(0.3f, t => { playerFlash = 1 - t; playerHitShake = strength * (1 - t); });

    static async Task BannerAsync(string text)
    {
        int id = ++bannerId;   // a newer banner replaces this one
        bannerText = text;
        await Tween(BannerDuration, t => { if (id == bannerId) bannerProgress = t; });
        if (id == bannerId)
            bannerProgress = 0;
    }

    static void AddText(Vector2 pos, string text, Color color, float size)
    {
        Fire(FloatingTextAsync(new FloatingText { Pos = pos, Text = text, Color = color, Size = size }));
    }

    static async Task FloatingTextAsync(FloatingText ft)
    {
        floatingTexts.Add(ft);
        float startY = ft.Pos.Y;
        await Tween(ft.Life, t =>
        {
            ft.Time = t * ft.Life;
            ft.Pos.Y = startY - 45 * ft.Time;
        });
        floatingTexts.Remove(ft);
    }

    static async Task EndScreenAsync(bool win)
    {
        endScreenShown = true;
        endScreenWin = win;
        endScreenStart = clock;
        await Wait(1.0f);
        await Until(() => click);
    }

    /// <summary>Things that stay frame-by-frame smoothing rather than tweens.</summary>
    static void UpdateVisuals(float dt)
    {
        AnimateHand(hand, RaisedCard(), dt);
        playerDisplayHp = Damp(playerDisplayHp, playerHp, 6, dt);
        foreach (var e in enemies)
            e.DisplayHp = Damp(e.DisplayHp, e.Hp, 6, dt);
        screenShake = Damp(screenShake, 0, 9, dt);
        energyPulse = Math.Max(0, energyPulse - dt * 3);
        drawPilePulse = Math.Max(0, drawPilePulse - dt * 4);
        discardPilePulse = Math.Max(0, discardPilePulse - dt * 4);
    }

    static int RaisedCard()
    {
        if (choosingCard) return hoveredCard;
        if (targetingCard != null) return hand.IndexOf(targetingCard);
        return -1;
    }

    // =====================================================================
    // RUN / COMBAT SETUP
    // =====================================================================

    static void NewRun()
    {
        combatNumber = 0;
        playerMaxHp = StartHp;
        playerHp = StartHp;
        playerDisplayHp = StartHp;
        deck.Clear();
        for (int i = 0; i < DeckSize; i++)
            deck.Add(Card.All[Game.Rng.Next(Card.All.Length)]());
    }

    static void StartCombat()
    {
        combatNumber++;
        turnNumber = 0;
        playerBlock = 0;
        playerStrength = playerWeak = playerVulnerable = 0;
        playerMaxEnergy = StartEnergy;
        playerEnergy = 0;
        hand.Clear();
        discardPile.Clear();
        flyingCards.Clear();
        drawPile.Clear();
        drawPile.AddRange(deck);
        Shuffle(drawPile);
        Game.Actions.Clear();

        enemies.Clear();
        int count = Game.Rng.Next(2, 4);
        float[] xs = count == 2 ? new[] { 820f, 1060f } : new[] { 730f, 910f, 1090f };
        for (int i = 0; i < count; i++)
        {
            var e = Enemy.All[Game.Rng.Next(Enemy.All.Length)]();
            e.Init(Game.Rng, new Vector2(xs[i], 330), 0);
            enemies.Add(e);
        }
    }

    static void Shuffle(List<Card> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Game.Rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // =====================================================================
    // FRAME SCHEDULER : what makes "await" follow the game frames
    // =====================================================================

    /// <summary>Completes after the given number of seconds of game time.</summary>
    static Task Wait(float seconds, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource();
        timers.Add((clock + seconds, tcs));
        CancelWith(tcs, ct);
        return tcs.Task;
    }

    /// <summary>Completes on the next frame.</summary>
    static Task NextFrame(CancellationToken ct = default) => Wait(0, ct);

    /// <summary>Completes on the first frame where the condition is true (checked from the next frame on).</summary>
    static Task Until(Func<bool> condition, CancellationToken ct = default)
    {
        var tcs = new TaskCompletionSource();
        conditions.Add((condition, tcs));
        CancelWith(tcs, ct);
        return tcs.Task;
    }

    /// <summary>Calls apply(t) every frame with t going from 0 to 1 over the duration.</summary>
    static async Task Tween(float duration, Action<float> apply, CancellationToken ct = default)
    {
        float start = clock;
        apply(0);
        while (clock - start < duration)
        {
            await NextFrame(ct);
            apply(Math.Clamp((clock - start) / duration, 0, 1));
        }
        apply(1);
    }

    static void CancelWith(TaskCompletionSource tcs, CancellationToken ct)
    {
        if (ct.CanBeCanceled)
            ct.Register(() => tcs.TrySetCanceled(ct));
    }

    /// <summary>Starts a task without awaiting it ("fire and forget"), but still reports its errors.</summary>
    static async void Fire(Task task)
    {
        try { await task; }
        catch (OperationCanceledException) { }
        catch (Exception e) { backgroundError ??= e; }
    }

    /// <summary>One frame of the scheduler: completes the due waits, then runs every continuation.</summary>
    static void Tick(float dt)
    {
        clock += dt;
        timers.RemoveAll(t => t.tcs.Task.IsCompleted);        // cancelled meanwhile
        conditions.RemoveAll(c => c.tcs.Task.IsCompleted);

        // Snapshots: a wait created during this frame completes on a later frame.
        var dueTimers = timers.Where(t => t.at <= clock).ToList();
        timers.RemoveAll(t => t.at <= clock);
        var readyConditions = conditions.Where(c => c.condition()).ToList();
        conditions.RemoveAll(c => readyConditions.Contains(c));

        foreach (var t in dueTimers) t.tcs.TrySetResult();
        foreach (var c in readyConditions) c.tcs.TrySetResult();

        context.RunPending();
    }

    /// <summary>
    /// Safety net for "await": all tasks here are completed by Tick() on the
    /// main thread, so their continuations normally run right there, inline.
    /// A continuation that cannot run inline is posted to this context instead
    /// of the thread pool, and Tick() runs it on the main thread too.
    /// </summary>
    sealed class FrameContext : SynchronizationContext
    {
        readonly Queue<(SendOrPostCallback callback, object? state)> pending = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (pending) pending.Enqueue((d, state));
        }

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        public void RunPending()
        {
            while (true)
            {
                (SendOrPostCallback callback, object? state) item;
                lock (pending)
                {
                    if (pending.Count == 0) return;
                    item = pending.Dequeue();
                }
                item.callback(item.state);
            }
        }
    }
}
