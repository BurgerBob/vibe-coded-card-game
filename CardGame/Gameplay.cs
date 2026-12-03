using System.Numerics;
using Raylib_cs;
using static CardGame.Visuals;

namespace CardGame;

/// <summary>
/// The whole combat loop as a state machine: one big State enum, every
/// variable flat next to it, one Update() switch and one Draw().
/// Alternative implementation of the same game: Gameplay_Await_Async.cs.
/// </summary>
public static class Gameplay
{
    // =====================================================================
    // STATE
    // =====================================================================

    public enum State
    {
        FadeIn,            // black screen fades out
        CombatIntro,       // enemies drop in
        PlayerTurnStart,   // "Your Turn" banner, energy refill, block reset
        DrawingCards,      // cards fly from the draw pile, one by one
        PlayerIdle,        // waiting for the player: hover / click a card / end turn
        Targeting,         // a card needs a target: arrow follows the mouse
        CardPlaying,       // the played card flies to the center
        ResolvingActions,  // actions of the queue resolve one by one
        DiscardingHand,    // end of turn: hand flies to the discard pile
        EnemyTurnStart,    // "Enemy Turn" banner, enemy block reset
        EnemyActing,       // each enemy lunges and executes its intent
        EnemyTurnEnd,      // statuses tick down, new intents
        Victory,
        Defeat,
        FadeOut,           // screen fades to black, then a new combat starts
    }

    // ---- Constants ------------------------------------------------------
    const int DeckSize = 12, HandSize = 5, MaxHand = 10, StartEnergy = 3, StartHp = 70;
    const float BannerDuration = 1.3f;

    // ---- State machine --------------------------------------------------
    public static State state;
    static float stateTimer;
    static bool stateEnter;

    // ---- Run ------------------------------------------------------------
    static int combatNumber;
    static bool newRunAfterFade;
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
    static int actingEnemyIndex;

    // ---- Turn -----------------------------------------------------------
    static int turnNumber;
    static int cardsToDraw;

    // ---- Input ----------------------------------------------------------
    static Vector2 mouse;
    static int hoveredCard = -1;
    static Enemy? hoveredEnemy;
    static bool endTurnHovered;
    static Card? selectedCard;
    static Enemy? targetEnemy;

    // ---- Action queue (the queue itself is Game.Actions) -----------------
    static float actionTimer;
    static State afterActions;

    // ---- Effects --------------------------------------------------------
    static readonly List<FloatingText> floatingTexts = new();
    static float screenShake;
    static float fadeAlpha = 1f;
    static string bannerText = "";
    static float bannerTimer;
    static float energyPulse, drawPilePulse, discardPilePulse;

    // =====================================================================
    // INIT
    // =====================================================================

    public static void Init()
    {
        Game.Actions.Clear();
        bannerTimer = 0;
        screenShake = 0;
        fadeAlpha = 1;
        NewRun();
        StartCombat();
        SetState(State.FadeIn);
    }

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
        floatingTexts.Clear();
        selectedCard = null;
        targetEnemy = null;

        enemies.Clear();
        int count = Game.Rng.Next(2, 4);
        float[] xs = count == 2 ? new[] { 820f, 1060f } : new[] { 730f, 910f, 1090f };
        for (int i = 0; i < count; i++)
        {
            var e = Enemy.All[Game.Rng.Next(Enemy.All.Length)]();
            e.Init(Game.Rng, new Vector2(xs[i], 330), 0.15f + i * 0.2f);
            enemies.Add(e);
        }
    }

    static void SetState(State s)
    {
        state = s;
        stateTimer = 0;
        stateEnter = true;
    }

    // =====================================================================
    // UPDATE : the main gameplay sequence
    // =====================================================================

    public static void Update(float dt)
    {
        mouse = Raylib.GetMousePosition();
        UpdateHover();

        bool click = Raylib.IsMouseButtonPressed(MouseButton.Left);
        bool cancel = Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsKeyPressed(KeyboardKey.Escape);
        bool enter = stateEnter;
        stateEnter = false;

        switch (state)
        {
            case State.FadeIn:
                fadeAlpha = 1f - stateTimer / 0.5f;
                if (stateTimer >= 0.5f)
                {
                    fadeAlpha = 0;
                    SetState(State.CombatIntro);
                }
                break;

            case State.CombatIntro:
                if (enter)
                    ShowBanner($"Combat {combatNumber}");
                if (stateTimer >= 1.3f)
                    SetState(State.PlayerTurnStart);
                break;

            case State.PlayerTurnStart:
                if (enter)
                {
                    turnNumber++;
                    playerBlock = 0;
                    playerEnergy = playerMaxEnergy;
                    energyPulse = 1;
                    cardsToDraw = HandSize;
                    ShowBanner("Your Turn");
                }
                if (stateTimer >= 0.6f)
                    SetState(State.DrawingCards);
                break;

            case State.DrawingCards:
                if (enter)
                    actionTimer = 0;
                actionTimer -= dt;
                if (actionTimer <= 0 && cardsToDraw > 0)
                {
                    DrawOneCard();
                    cardsToDraw--;
                    actionTimer = 0.12f;
                }
                if (cardsToDraw == 0 && actionTimer <= 0)
                    SetState(State.PlayerIdle);
                break;

            case State.PlayerIdle:
                if (click && hoveredCard >= 0)
                    TryPlayCard(hand[hoveredCard]);
                else if ((click && endTurnHovered) || Raylib.IsKeyPressed(KeyboardKey.E))
                    SetState(State.DiscardingHand);
                break;

            case State.Targeting:
                if (cancel)
                {
                    selectedCard = null;
                    SetState(State.PlayerIdle);
                }
                else if (click)
                {
                    if (hoveredEnemy != null)
                        StartPlayingCard(selectedCard!, hoveredEnemy);
                    else
                    {
                        selectedCard = null;
                        SetState(State.PlayerIdle);
                    }
                }
                break;

            case State.CardPlaying:
                if (stateTimer >= 0.22f)
                {
                    var card = selectedCard!;
                    card.Play(targetEnemy);
                    SendToDiscard(card);
                    selectedCard = null;
                    StartResolving(State.PlayerIdle);
                }
                break;

            case State.ResolvingActions:
                if (enter)
                    actionTimer = 0;
                actionTimer -= dt;
                while (actionTimer <= 0 && Game.Actions.Count > 0)
                {
                    ExecuteAction(Game.Actions.Dequeue());
                    if (CheckCombatEnd())
                        return;
                }
                if (actionTimer <= 0 && Game.Actions.Count == 0)
                    SetState(afterActions);
                break;

            case State.DiscardingHand:
                if (enter)
                {
                    actionTimer = 0;
                    if (playerWeak > 0) playerWeak--;
                    if (playerVulnerable > 0) playerVulnerable--;
                }
                actionTimer -= dt;
                if (actionTimer <= 0 && hand.Count > 0)
                {
                    var card = hand[^1];
                    hand.RemoveAt(hand.Count - 1);
                    SendToDiscard(card);
                    actionTimer = 0.06f;
                }
                if (hand.Count == 0 && actionTimer <= 0)
                    SetState(State.EnemyTurnStart);
                break;

            case State.EnemyTurnStart:
                if (enter)
                {
                    ShowBanner("Enemy Turn");
                    foreach (var e in enemies)
                        e.Block = 0;
                }
                if (stateTimer >= 0.9f)
                {
                    actingEnemyIndex = 0;
                    SetState(State.EnemyActing);
                }
                break;

            case State.EnemyActing:
                if (enter)
                {
                    while (actingEnemyIndex < enemies.Count && enemies[actingEnemyIndex].Dead)
                        actingEnemyIndex++;
                    if (actingEnemyIndex >= enemies.Count)
                    {
                        SetState(State.EnemyTurnEnd);
                        break;
                    }
                    enemies[actingEnemyIndex].LungeT = 0.001f;
                }
                if (stateTimer >= 0.2f)
                {
                    enemies[actingEnemyIndex].ExecuteIntent();
                    actingEnemyIndex++;
                    StartResolving(State.EnemyActing);
                }
                break;

            case State.EnemyTurnEnd:
                if (enter)
                {
                    foreach (var e in enemies)
                    {
                        if (e.Dead) continue;
                        if (e.Weak > 0) e.Weak--;
                        if (e.Vulnerable > 0) e.Vulnerable--;
                        e.Turn++;
                        e.ChooseIntent(Game.Rng);
                        e.IntentPop = 1;
                    }
                }
                if (stateTimer >= 0.4f)
                    SetState(State.PlayerTurnStart);
                break;

            case State.Victory:
                if (stateTimer >= 1.0f && click)
                {
                    newRunAfterFade = false;
                    SetState(State.FadeOut);
                }
                break;

            case State.Defeat:
                if (stateTimer >= 1.0f && click)
                {
                    newRunAfterFade = true;
                    SetState(State.FadeOut);
                }
                break;

            case State.FadeOut:
                fadeAlpha = stateTimer / 0.5f;
                if (stateTimer >= 0.5f)
                {
                    fadeAlpha = 1;
                    if (newRunAfterFade)
                        NewRun();
                    StartCombat();
                    SetState(State.FadeIn);
                }
                break;
        }

        if (!stateEnter)
            stateTimer += dt;

        UpdateVisuals(dt);
    }

    // ---- Gameplay helpers used by Update --------------------------------

    static void TryPlayCard(Card card)
    {
        if (card.Cost > playerEnergy)
        {
            card.Shake = 1;
            AddText(card.Pos - new Vector2(0, 150), "Not enough energy", new Color(255, 200, 80, 255), 26);
            return;
        }
        if (card.Target == CardTarget.Enemy)
        {
            selectedCard = card;
            SetState(State.Targeting);
        }
        else
            StartPlayingCard(card, null);
    }

    static void StartPlayingCard(Card card, Enemy? target)
    {
        playerEnergy -= card.Cost;
        energyPulse = 1;
        hand.Remove(card);
        selectedCard = card;
        targetEnemy = target;
        SetState(State.CardPlaying);
    }

    static void StartResolving(State next)
    {
        afterActions = next;
        SetState(State.ResolvingActions);
    }

    static bool CheckCombatEnd()
    {
        if (playerHp <= 0)
        {
            Game.Actions.Clear();
            SetState(State.Defeat);
            return true;
        }
        if (enemies.All(e => e.Dead))
        {
            Game.Actions.Clear();
            SetState(State.Victory);
            return true;
        }
        return false;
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

    static void SendToDiscard(Card card)
    {
        discardPile.Add(card);
        flyingCards.Add(card);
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
    // ACTIONS : resolution of the actions queued by cards and enemies
    // =====================================================================

    static void ExecuteAction(GameAction a)
    {
        switch (a.Type)
        {
            case ActionType.DamageEnemy:
                if (a.Target == null || a.Target.Dead) break;
                HitEnemy(a.Target, a.Amount);
                actionTimer += 0.25f;
                break;

            case ActionType.DamageAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead).ToList())
                    HitEnemy(e, a.Amount);
                actionTimer += 0.3f;
                break;

            case ActionType.DamageRandomEnemy:
                var alive = enemies.Where(e => !e.Dead).ToList();
                if (alive.Count == 0) break;
                HitEnemy(alive[Game.Rng.Next(alive.Count)], a.Amount);
                actionTimer += 0.2f;
                break;

            case ActionType.DamagePlayer:
                if (a.Source == null || a.Source.Dead) break;
                HitPlayer(a.Source, a.Amount);
                actionTimer += 0.3f;
                break;

            case ActionType.PlayerBlock:
                playerBlock += a.Amount;
                AddText(PlayerHome + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                actionTimer += 0.15f;
                break;

            case ActionType.EnemyBlock:
                if (a.Source == null || a.Source.Dead) break;
                a.Source.Block += a.Amount;
                AddText(a.Source.Home + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                actionTimer += 0.25f;
                break;

            case ActionType.DrawCard:
                DrawOneCard();
                actionTimer += 0.12f;
                break;

            case ActionType.GainEnergy:
                playerEnergy += a.Amount;
                energyPulse = 1;
                AddText(EnergyPos + new Vector2(0, -50), $"+{a.Amount} Energy", new Color(255, 200, 80, 255), 28);
                actionTimer += 0.15f;
                break;

            case ActionType.LoseHp:
                playerHp = Math.Max(0, playerHp - a.Amount);
                playerFlash = 1;
                playerHitShake = 0.6f;
                AddText(PlayerHome + new Vector2(0, -90), $"-{a.Amount}", new Color(255, 80, 80, 255), 40);
                actionTimer += 0.2f;
                break;

            case ActionType.StatusEnemy:
                if (a.Target == null || a.Target.Dead) break;
                AddStatus(a.Target, a.Status, a.Amount);
                actionTimer += 0.15f;
                break;

            case ActionType.StatusAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead))
                    AddStatus(e, a.Status, a.Amount);
                actionTimer += 0.3f;
                break;

            case ActionType.StatusPlayer:
                switch (a.Status)
                {
                    case StatusKind.Strength: playerStrength += a.Amount; break;
                    case StatusKind.Weak: playerWeak += a.Amount; break;
                    case StatusKind.Vulnerable: playerVulnerable += a.Amount; break;
                }
                AddText(PlayerHome + new Vector2(0, -110), $"+{a.Amount} {a.Status}", StatusColor(a.Status), 28);
                actionTimer += 0.2f;
                break;

            case ActionType.Say:
                if (a.Source == null || a.Source.Dead) break;
                AddText(a.Source.Home + new Vector2(0, -100), a.Text ?? "", new Color(255, 120, 100, 255), 30);
                actionTimer += 0.4f;
                break;
        }
    }

    static void AddStatus(Enemy e, StatusKind status, int amount)
    {
        switch (status)
        {
            case StatusKind.Strength: e.Strength += amount; break;
            case StatusKind.Weak: e.Weak += amount; break;
            case StatusKind.Vulnerable: e.Vulnerable += amount; break;
        }
        e.IntentPop = 0.6f;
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
        e.Flash = 1;
        e.HitShake = 1;
        playerLungeT = 0.001f;
        screenShake = Math.Max(screenShake, 4 + hpLoss * 0.4f);
        var at = e.Home + new Vector2(Game.Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 90, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
        if (e.Hp <= 0)
            e.Dead = true;
    }

    static void HitPlayer(Enemy source, int baseDamage)
    {
        int damage = EnemyDamage(source, baseDamage);
        int blocked = Math.Min(playerBlock, damage);
        playerBlock -= blocked;
        int hpLoss = damage - blocked;
        playerHp = Math.Max(0, playerHp - hpLoss);
        playerFlash = 1;
        playerHitShake = 1;
        screenShake = Math.Max(screenShake, 6 + hpLoss * 0.6f);
        var at = PlayerHome + new Vector2(Game.Rng.Next(-30, 31), -70);
        if (hpLoss > 0)
            AddText(at, hpLoss.ToString(), new Color(255, 70, 70, 255), 44 + Math.Min(hpLoss, 20));
        else
            AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
    }

    // =====================================================================
    // VISUALS : smooth animations, frame by frame
    // =====================================================================

    static int RaisedCard()
    {
        if (state == State.PlayerIdle) return hoveredCard;
        if (state == State.Targeting && selectedCard != null) return hand.IndexOf(selectedCard);
        return -1;
    }

    static void UpdateHover()
    {
        hoveredCard = state == State.PlayerIdle ? HandCardAt(mouse, hand.Count) : -1;
        hoveredEnemy = state == State.Targeting ? EnemyAt(mouse, enemies) : null;
        endTurnHovered = state == State.PlayerIdle && Raylib.CheckCollisionPointRec(mouse, EndTurnButton);
    }

    static void UpdateVisuals(float dt)
    {
        AnimateHand(hand, RaisedCard(), dt);

        // Card being played goes to the center.
        if (state == State.CardPlaying && selectedCard != null)
        {
            selectedCard.Pos = Damp(selectedCard.Pos, PlayPos, 18, dt);
            selectedCard.Rot = Damp(selectedCard.Rot, 0, 18, dt);
            selectedCard.Scale = Damp(selectedCard.Scale, 1.35f, 18, dt);
        }

        // Cards flying to the discard pile.
        for (int i = flyingCards.Count - 1; i >= 0; i--)
        {
            var c = flyingCards[i];
            c.Pos = Damp(c.Pos, DiscardPilePos, 9, dt);
            c.Rot = Damp(c.Rot, 40, 9, dt);
            c.Scale = Damp(c.Scale, 0.25f, 9, dt);
            if (Vector2.Distance(c.Pos, DiscardPilePos) < 20)
            {
                flyingCards.RemoveAt(i);
                discardPilePulse = 1;
            }
        }

        // Enemies
        foreach (var e in enemies)
        {
            e.DisplayHp = Damp(e.DisplayHp, e.Hp, 6, dt);
            e.Flash = Math.Max(0, e.Flash - dt * 5);
            e.HitShake = Math.Max(0, e.HitShake - dt * 3);
            e.IntentPop = Math.Max(0, e.IntentPop - dt * 3);
            if (e.SpawnDelay > 0) e.SpawnDelay -= dt;
            else e.SpawnT = Math.Min(1, e.SpawnT + dt * 2.5f);
            if (e.LungeT > 0) { e.LungeT += dt * 2.2f; if (e.LungeT >= 1) e.LungeT = 0; }
            if (e.Dead) e.DeathT = Math.Min(1, e.DeathT + dt * 1.5f);
        }

        // Player
        playerDisplayHp = Damp(playerDisplayHp, playerHp, 6, dt);
        playerFlash = Math.Max(0, playerFlash - dt * 5);
        playerHitShake = Math.Max(0, playerHitShake - dt * 3);
        if (playerLungeT > 0) { playerLungeT += dt * 3f; if (playerLungeT >= 1) playerLungeT = 0; }

        // Misc
        for (int i = floatingTexts.Count - 1; i >= 0; i--)
        {
            var t = floatingTexts[i];
            t.Time += dt;
            t.Pos.Y -= 45 * dt;
            if (t.Time >= t.Life) floatingTexts.RemoveAt(i);
        }
        screenShake = Damp(screenShake, 0, 9, dt);
        energyPulse = Math.Max(0, energyPulse - dt * 3);
        drawPilePulse = Math.Max(0, drawPilePulse - dt * 4);
        discardPilePulse = Math.Max(0, discardPilePulse - dt * 4);
        bannerTimer = Math.Max(0, bannerTimer - dt);
    }

    static void AddText(Vector2 pos, string text, Color color, float size)
    {
        floatingTexts.Add(new FloatingText { Pos = pos, Text = text, Color = color, Size = size });
    }

    static void ShowBanner(string text)
    {
        bannerText = text;
        bannerTimer = BannerDuration;
    }

    // =====================================================================
    // DRAW
    // =====================================================================

    public static void Draw()
    {
        BeginWorld(screenShake);
        DrawBackground();
        DrawPlayer(playerHp, playerMaxHp, playerDisplayHp, playerBlock, playerStrength, playerWeak, playerVulnerable,
                   playerFlash, playerHitShake, playerLungeT);
        for (int i = 0; i < enemies.Count; i++)
        {
            var e = enemies[i];
            DrawEnemy(e, i, state == State.Targeting && hoveredEnemy == e, EnemyDamage(e, e.IntentValue));
        }
        DrawPiles(drawPile.Count, discardPile.Count - flyingCards.Count, drawPilePulse, discardPilePulse);
        DrawEnergy(playerEnergy, playerMaxEnergy, energyPulse);
        bool idle = state == State.PlayerIdle;
        DrawEndTurnButton(idle, endTurnHovered, idle && hand.All(c => c.Cost > playerEnergy));
        DrawHand(hand, RaisedCard(), flyingCards, c => idle && c.Cost <= playerEnergy, playerEnergy);
        if (state == State.CardPlaying && selectedCard != null)
            DrawCard(selectedCard, 1 - Math.Clamp((stateTimer - 0.1f) / 0.15f, 0, 1) * 0.3f, true, playerEnergy);
        if (state == State.Targeting && selectedCard != null)
            DrawTargetingArrow(selectedCard.Pos - new Vector2(0, CardH * HoverScale / 2), mouse, hoveredEnemy != null);
        foreach (var t in floatingTexts)
            DrawFloatingText(t);
        DrawTopInfo(combatNumber, turnNumber, deck.Count, state == State.Targeting);
        EndWorld();

        BeginScreen();
        DrawBanner(bannerText, bannerTimer > 0 ? 1 - bannerTimer / BannerDuration : 0);
        if (state == State.Victory || state == State.Defeat)
            DrawEndScreen(state == State.Victory, stateTimer);
        DrawFade(fadeAlpha);
        EndScreen();
    }
}
