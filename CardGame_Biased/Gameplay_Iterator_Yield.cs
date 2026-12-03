using System.Collections;
using System.Numerics;
using Raylib_cs;
using static CardGame.Visuals;

namespace CardGame;

/// <summary>
/// Third implementation of the combat loop, with iterators ("yield return"),
/// in the style of coroutines.
///
/// Like Gameplay_Await_Async.cs, the combat is plain sequential code with no
/// State enum (RunRoutine -> CombatRoutine -> PlayerTurnRoutine /
/// EnemyTurnRoutine). Each routine is an IEnumerator: it runs until its next
/// "yield return", which says what to wait for:
///   yield return null;                  next frame
///   yield return Wait(0.3f);            some seconds
///   yield return Until(() => click);    a condition
///   yield return OtherRoutine();        a sub-routine, run to its end
///   yield return All(a, b, c);          several routines in parallel, all of them
///   yield return Race(a, b);            several routines in parallel, the first to end
///   yield return handle;                a routine started earlier with Start()
/// A small coroutine runner, stepped once per frame by Update(), does the rest.
/// Stopping a routine disposes its iterators, which runs their "finally" blocks.
/// </summary>
public static class GameplayYield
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
    static bool combatOver;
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

    // ---- Results of the player's choices (iterators cannot return values) --
    static Card? chosenCard;       // null: end of turn
    static Enemy? pickedEnemy;     // null: targeting cancelled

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

    // ---- Coroutine runner -----------------------------------------------
    static float clock;
    static readonly List<Coroutine> running = new();

    // =====================================================================
    // INIT / UPDATE / DRAW : called by Program
    // =====================================================================

    public static void Init()
    {
        running.Clear();   // routines of a previous run are dropped
        clock = 0;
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

        Start(RunRoutine());
    }

    public static void Update(float dt)
    {
        // 1. Input of this frame, read by the conditions the routines wait for.
        mouse = Raylib.GetMousePosition();
        click = Raylib.IsMouseButtonPressed(MouseButton.Left);
        cancel = Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsKeyPressed(KeyboardKey.Escape);
        endTurnKey = Raylib.IsKeyPressed(KeyboardKey.E);
        hoveredCard = choosingCard ? HandCardAt(mouse, hand.Count) : -1;
        hoveredEnemy = targetingCard != null ? EnemyAt(mouse, enemies) : null;
        endTurnHovered = choosingCard && Raylib.CheckCollisionPointRec(mouse, EndTurnButton);

        // 2. Advance every running routine by one step.
        clock += dt;
        foreach (var c in running.ToList())
            c.Step();
        running.RemoveAll(c => c.Done);

        // 3. Frame-by-frame smoothing (the rest is animated by tween routines).
        UpdateVisuals(dt);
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
    // THE GAME : the main gameplay sequence, as routines
    // =====================================================================

    static IEnumerator RunRoutine()
    {
        NewRun();
        while (true)
        {
            combatOver = false;
            StartCombat();

            // The combat never ends by itself: it is stopped as soon as it is over.
            yield return Race(CombatRoutine(), UntilRoutine(() => combatOver));

            choosingCard = false;
            targetingCard = null;
            playingCard = null;
            bool win = playerHp > 0;

            yield return EndScreenRoutine(win);
            yield return Tween(0.5f, t => fadeAlpha = t);
            endScreenShown = false;
            if (!win)
                NewRun();
        }
    }

    static IEnumerator CombatRoutine()
    {
        yield return Tween(0.5f, t => fadeAlpha = 1 - t);
        Start(BannerRoutine($"Combat {combatNumber}"));

        // All enemies drop in together, each with its own delay.
        yield return All(enemies.Select((e, i) => SpawnRoutine(e, 0.15f + i * 0.2f)).ToArray());
        yield return Wait(0.5f);

        while (true)
        {
            yield return PlayerTurnRoutine();
            yield return EnemyTurnRoutine();
        }
    }

    static IEnumerator PlayerTurnRoutine()
    {
        turnNumber++;
        playerBlock = 0;
        playerEnergy = playerMaxEnergy;
        energyPulse = 1;
        Start(BannerRoutine("Your Turn"));
        yield return Wait(0.6f);

        for (int i = 0; i < HandSize; i++)
        {
            DrawOneCard();
            yield return Wait(0.12f);
        }

        // Play cards until the player ends the turn.
        while (true)
        {
            yield return ChooseCardOrEndTurnRoutine();
            var card = chosenCard;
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
                yield return PickTargetRoutine(card);
                target = pickedEnemy;
                if (target == null)
                    continue;   // cancelled: back to choosing a card
            }

            yield return PlayCardRoutine(card, target);
        }

        // End of the turn
        if (playerWeak > 0) playerWeak--;
        if (playerVulnerable > 0) playerVulnerable--;
        yield return DiscardHandRoutine();
    }

    static IEnumerator EnemyTurnRoutine()
    {
        Start(BannerRoutine("Enemy Turn"));
        foreach (var e in enemies)
            e.Block = 0;
        yield return Wait(0.9f);

        foreach (var e in enemies.ToList())
        {
            if (e.Dead) continue;
            var lunge = Start(LungeRoutine(e));   // starts now, runs in parallel
            yield return Wait(0.2f);
            e.ExecuteIntent();
            yield return ResolveActionsRoutine();
            yield return lunge;                   // waits for it to end
        }

        foreach (var e in enemies)
        {
            if (e.Dead) continue;
            if (e.Weak > 0) e.Weak--;
            if (e.Vulnerable > 0) e.Vulnerable--;
            e.Turn++;
            e.ChooseIntent(Game.Rng);
            Start(Tween(0.35f, t => e.IntentPop = 1 - t));
        }
        yield return Wait(0.4f);
    }

    // ---- Player choices -------------------------------------------------

    /// <summary>Sets chosenCard to the clicked card, or to null if the player ends the turn.</summary>
    static IEnumerator ChooseCardOrEndTurnRoutine()
    {
        choosingCard = true;
        chosenCard = null;
        try
        {
            yield return Race(ClickedCardRoutine(), EndTurnRoutine());
        }
        finally
        {
            choosingCard = false;
        }
    }

    static IEnumerator ClickedCardRoutine()
    {
        yield return Until(() => click && hoveredCard >= 0);
        chosenCard = hand[hoveredCard];
    }

    static IEnumerator EndTurnRoutine()
    {
        yield return Until(() => (click && endTurnHovered) || endTurnKey);
    }

    /// <summary>Shows the targeting arrow. Sets pickedEnemy to the clicked enemy, or to null if the player cancels.</summary>
    static IEnumerator PickTargetRoutine(Card card)
    {
        targetingCard = card;
        pickedEnemy = null;
        try
        {
            yield return Race(ClickedEnemyRoutine(), TargetCancelRoutine());
        }
        finally
        {
            targetingCard = null;
        }
    }

    static IEnumerator ClickedEnemyRoutine()
    {
        yield return Until(() => click && hoveredEnemy != null);
        pickedEnemy = hoveredEnemy;
    }

    static IEnumerator TargetCancelRoutine()
    {
        yield return Until(() => cancel || (click && hoveredEnemy == null));
    }

    // ---- Cards ------------------------------------------------------------

    static IEnumerator PlayCardRoutine(Card card, Enemy? target)
    {
        playerEnergy -= card.Cost;
        energyPulse = 1;
        hand.Remove(card);
        playingCard = card;

        // Fly to the center of the screen.
        var from = card.Pos;
        float fromRot = card.Rot, fromScale = card.Scale;
        yield return Tween(0.22f, t =>
        {
            float k = EaseOut(t);
            card.Pos = Vector2.Lerp(from, PlayPos, k);
            card.Rot = Lerp(fromRot, 0, k);
            card.Scale = Lerp(fromScale, 1.35f, k);
        });

        playingCard = null;
        card.Play(target);
        Start(FlyToDiscardRoutine(card));
        yield return ResolveActionsRoutine();
    }

    /// <summary>Discards the hand: the cards leave one after the other, then we wait for all of them.</summary>
    static IEnumerator DiscardHandRoutine()
    {
        var flights = new List<Coroutine>();
        while (hand.Count > 0)
        {
            var card = hand[^1];
            hand.RemoveAt(hand.Count - 1);
            flights.Add(Start(FlyToDiscardRoutine(card)));
            yield return Wait(0.06f);
        }
        foreach (var flight in flights)
            yield return flight;
    }

    static IEnumerator FlyToDiscardRoutine(Card card)
    {
        discardPile.Add(card);
        flyingCards.Add(card);
        var from = card.Pos;
        float fromRot = card.Rot, fromScale = card.Scale;
        yield return Tween(0.35f, t =>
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

    static IEnumerator ResolveActionsRoutine()
    {
        while (Game.Actions.Count > 0)
        {
            yield return ExecuteActionRoutine(Game.Actions.Dequeue());

            if (playerHp <= 0 || enemies.All(e => e.Dead))
            {
                // Combat over: RunRoutine stops the whole combat routine this frame.
                Game.Actions.Clear();
                combatOver = true;
                yield return Until(() => false);
            }
        }
    }

    static IEnumerator ExecuteActionRoutine(GameAction a)
    {
        switch (a.Type)
        {
            case ActionType.DamageEnemy:
                if (a.Target == null || a.Target.Dead) break;
                HitEnemy(a.Target, a.Amount);
                yield return Wait(0.25f);
                break;

            case ActionType.DamageAllEnemies:
                // Every enemy is hit, in a quick ripple, and we wait for the whole ripple.
                var targets = enemies.Where(e => !e.Dead).ToList();
                yield return All(targets.Select((e, i) => HitEnemyAfterRoutine(e, a.Amount, i * 0.07f)).ToArray());
                yield return Wait(0.2f);
                break;

            case ActionType.DamageRandomEnemy:
                var alive = enemies.Where(e => !e.Dead).ToList();
                if (alive.Count == 0) break;
                HitEnemy(alive[Game.Rng.Next(alive.Count)], a.Amount);
                yield return Wait(0.2f);
                break;

            case ActionType.DamagePlayer:
                if (a.Source == null || a.Source.Dead) break;
                HitPlayer(a.Source, a.Amount);
                yield return Wait(0.3f);
                break;

            case ActionType.PlayerBlock:
                playerBlock += a.Amount;
                AddText(PlayerHome + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                yield return Wait(0.15f);
                break;

            case ActionType.EnemyBlock:
                if (a.Source == null || a.Source.Dead) break;
                a.Source.Block += a.Amount;
                AddText(a.Source.Home + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                yield return Wait(0.25f);
                break;

            case ActionType.DrawCard:
                DrawOneCard();
                yield return Wait(0.12f);
                break;

            case ActionType.GainEnergy:
                playerEnergy += a.Amount;
                energyPulse = 1;
                AddText(EnergyPos + new Vector2(0, -50), $"+{a.Amount} Energy", new Color(255, 200, 80, 255), 28);
                yield return Wait(0.15f);
                break;

            case ActionType.LoseHp:
                playerHp = Math.Max(0, playerHp - a.Amount);
                Start(PlayerHurtRoutine(0.6f));
                AddText(PlayerHome + new Vector2(0, -90), $"-{a.Amount}", new Color(255, 80, 80, 255), 40);
                yield return Wait(0.2f);
                break;

            case ActionType.StatusEnemy:
                if (a.Target == null || a.Target.Dead) break;
                AddStatus(a.Target, a.Status, a.Amount);
                yield return Wait(0.15f);
                break;

            case ActionType.StatusAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead))
                    AddStatus(e, a.Status, a.Amount);
                yield return Wait(0.3f);
                break;

            case ActionType.StatusPlayer:
                switch (a.Status)
                {
                    case StatusKind.Strength: playerStrength += a.Amount; break;
                    case StatusKind.Weak: playerWeak += a.Amount; break;
                    case StatusKind.Vulnerable: playerVulnerable += a.Amount; break;
                }
                AddText(PlayerHome + new Vector2(0, -110), $"+{a.Amount} {a.Status}", StatusColor(a.Status), 28);
                yield return Wait(0.2f);
                break;

            case ActionType.Say:
                if (a.Source == null || a.Source.Dead) break;
                AddText(a.Source.Home + new Vector2(0, -100), a.Text ?? "", new Color(255, 120, 100, 255), 30);
                yield return Wait(0.4f);
                break;
        }
    }

    static IEnumerator HitEnemyAfterRoutine(Enemy e, int baseDamage, float delay)
    {
        yield return Wait(delay);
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
        Start(Tween(0.3f, t => e.IntentPop = 0.6f * (1 - t)));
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
        Start(PlayerLungeRoutine());
        Start(Tween(0.35f, t => { e.Flash = 1 - t; e.HitShake = 1 - t; }));
        var at = e.Home + new Vector2(Game.Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 90, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
        if (e.Hp <= 0)
        {
            e.Dead = true;
            Start(Tween(0.7f, t => e.DeathT = t));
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
        Start(PlayerHurtRoutine(1));
        var at = PlayerHome + new Vector2(Game.Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 70, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
    }

    // =====================================================================
    // ANIMATIONS : each one is a small routine
    // =====================================================================

    static IEnumerator SpawnRoutine(Enemy e, float delay)
    {
        e.SpawnT = 0;
        yield return Wait(delay);
        yield return Tween(0.4f, t => e.SpawnT = t);
    }

    static IEnumerator LungeRoutine(Enemy e)
    {
        yield return Tween(0.45f, t => e.LungeT = t);
        e.LungeT = 0;
    }

    static IEnumerator PlayerLungeRoutine()
    {
        yield return Tween(0.33f, t => playerLungeT = t);
        playerLungeT = 0;
    }

    static IEnumerator PlayerHurtRoutine(float strength) =>
        Tween(0.3f, t => { playerFlash = 1 - t; playerHitShake = strength * (1 - t); });

    static IEnumerator BannerRoutine(string text)
    {
        int id = ++bannerId;   // a newer banner replaces this one
        bannerText = text;
        yield return Tween(BannerDuration, t => { if (id == bannerId) bannerProgress = t; });
        if (id == bannerId)
            bannerProgress = 0;
    }

    static void AddText(Vector2 pos, string text, Color color, float size)
    {
        Start(FloatingTextRoutine(new FloatingText { Pos = pos, Text = text, Color = color, Size = size }));
    }

    static IEnumerator FloatingTextRoutine(FloatingText ft)
    {
        floatingTexts.Add(ft);
        float startY = ft.Pos.Y;
        yield return Tween(ft.Life, t =>
        {
            ft.Time = t * ft.Life;
            ft.Pos.Y = startY - 45 * ft.Time;
        });
        floatingTexts.Remove(ft);
    }

    static IEnumerator EndScreenRoutine(bool win)
    {
        endScreenShown = true;
        endScreenWin = win;
        endScreenStart = clock;
        yield return Wait(1.0f);
        yield return Until(() => click);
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
    // COROUTINE RUNNER : what makes "yield return" follow the game frames
    // =====================================================================

    // ---- Yield instructions -----------------------------------------------

    sealed class NextFrameInstruction { public static readonly NextFrameInstruction Instance = new(); }
    sealed class WaitSeconds { public float Seconds; public float End; }
    sealed class WaitUntil { public Func<bool> Condition = null!; }

    /// <summary>Routines running in parallel: wait for all of them, or for the first one (a race).</summary>
    sealed class Parallel
    {
        public Coroutine[] Children = Array.Empty<Coroutine>();
        public bool FirstOnly;
    }

    static object Wait(float seconds) => new WaitSeconds { Seconds = seconds };
    static object Until(Func<bool> condition) => new WaitUntil { Condition = condition };
    static object All(params IEnumerator[] routines) => new Parallel { Children = routines.Select(r => new Coroutine(r)).ToArray() };
    static object Race(params IEnumerator[] routines) => new Parallel { Children = routines.Select(r => new Coroutine(r)).ToArray(), FirstOnly = true };

    static IEnumerator UntilRoutine(Func<bool> condition)
    {
        yield return Until(condition);
    }

    /// <summary>Calls apply(t) every frame with t going from 0 to 1 over the duration.</summary>
    static IEnumerator Tween(float duration, Action<float> apply)
    {
        float start = clock;
        apply(0);
        while (clock - start < duration)
        {
            yield return null;
            apply(Math.Clamp((clock - start) / duration, 0, 1));
        }
        apply(1);
    }

    /// <summary>Starts a routine alongside the others ("fire and forget"). It runs right away until its first wait.</summary>
    static Coroutine Start(IEnumerator routine)
    {
        var c = new Coroutine(routine);
        running.Add(c);
        c.Step();
        return c;
    }

    /// <summary>
    /// A running routine: a stack of iterators (a routine and the sub-routines
    /// it is running), plus what the top one is waiting for.
    /// </summary>
    sealed class Coroutine
    {
        readonly Stack<IEnumerator> stack = new();
        object? waiting;

        public bool Done { get; private set; }

        public Coroutine(IEnumerator routine) => stack.Push(routine);

        /// <summary>Called once per frame: if the wait is over, runs the routine until its next wait.</summary>
        public void Step()
        {
            if (Done) return;
            if (waiting != null)
            {
                if (!IsOver(waiting, stepChildren: true)) return;
                waiting = null;
            }

            while (true)
            {
                var top = stack.Peek();
                if (!top.MoveNext())
                {
                    stack.Pop();
                    (top as IDisposable)?.Dispose();
                    if (stack.Count == 0)
                    {
                        Done = true;
                        return;
                    }
                    continue;   // back to the routine that called this one
                }

                switch (top.Current)
                {
                    case null:
                        waiting = NextFrameInstruction.Instance;
                        return;

                    case IEnumerator subRoutine:
                        stack.Push(subRoutine);   // runs right away, like a function call
                        continue;

                    case WaitSeconds w:
                        w.End = clock + w.Seconds;
                        waiting = w;
                        return;

                    case WaitUntil u:
                        waiting = u;          // checked from the next frame on
                        return;

                    case Parallel p:
                        foreach (var child in p.Children)
                            child.Step();     // each child starts right away
                        if (IsOver(p, stepChildren: false))
                            continue;
                        waiting = p;
                        return;

                    case Coroutine other:
                        if (other.Done)
                            continue;
                        waiting = other;
                        return;

                    default:
                        throw new InvalidOperationException($"Cannot yield {top.Current.GetType().Name} in a routine.");
                }
            }
        }

        static bool IsOver(object wait, bool stepChildren)
        {
            switch (wait)
            {
                case NextFrameInstruction:
                    return true;
                case WaitSeconds w:
                    return clock >= w.End;
                case WaitUntil u:
                    return u.Condition();
                case Coroutine c:
                    return c.Done;
                case Parallel p:
                    if (stepChildren)
                        foreach (var child in p.Children)
                            child.Step();
                    if (!p.FirstOnly)
                        return p.Children.All(c => c.Done);
                    if (!p.Children.Any(c => c.Done))
                        return false;
                    foreach (var child in p.Children)
                        child.Stop();     // the race is over: stop the others
                    return true;
                default:
                    return true;
            }
        }

        /// <summary>Stops the routine: disposes its iterators, which runs their "finally" blocks.</summary>
        public void Stop()
        {
            if (Done) return;
            Done = true;
            if (waiting is Parallel p)
                foreach (var child in p.Children)
                    child.Stop();
            while (stack.Count > 0)
                (stack.Pop() as IDisposable)?.Dispose();
        }
    }
}
