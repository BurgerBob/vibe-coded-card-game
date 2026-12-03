using System.Numerics;
using Raylib_cs;
using static CardGame.Visuals;

namespace CardGame;

/// <summary>
/// Fourth implementation of the combat loop: a pushdown automaton, the
/// object-oriented version of the big State enum of Gameplay.cs.
///
/// Each state is a small class (Enter / Update / Exit / Resume) with its own
/// data. States live on a stack: only the top one runs.
///   Replace(s)  the top state becomes s      (PlayerIdle -> DiscardingHand)
///   Push(s)     s goes on top of the current (PlayerIdle + Targeting)
///   Pop()       back to the state below, which gets Resume()
/// So "resolve the actions, then come back to whoever asked" needs no
/// afterActions variable: PlayerIdle and EnemyActing both push
/// ResolvingActions, which pops itself when the queue is empty.
/// The game variables stay flat, next to the stack.
/// </summary>
public static class GameplayStateStack
{
    // =====================================================================
    // VARIABLES (flat)
    // =====================================================================

    // ---- Constants ------------------------------------------------------
    const int DeckSize = 12, HandSize = 5, MaxHand = 10, StartEnergy = 3, StartHp = 70;
    const float BannerDuration = 1.3f;

    // ---- State stack ------------------------------------------------------
    static readonly List<GameState> stack = new();   // the top state is the last one
    static GameState Top => stack[^1];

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
    static float bannerTimer;
    static float energyPulse, drawPilePulse, discardPilePulse;

    // =====================================================================
    // STACK OPERATIONS
    // =====================================================================

    static void Push(GameState s)
    {
        stack.Add(s);
        s.Enter();
    }

    static void Pop()
    {
        var old = Top;
        stack.RemoveAt(stack.Count - 1);
        old.Exit();
        if (stack.Count > 0)
            Top.Resume();
    }

    static void Replace(GameState s)
    {
        var old = Top;
        stack.RemoveAt(stack.Count - 1);
        old.Exit();
        Push(s);
    }

    /// <summary>Empties the whole stack, then pushes s (end of combat).</summary>
    static void ResetTo(GameState s)
    {
        while (stack.Count > 0)
        {
            var old = Top;
            stack.RemoveAt(stack.Count - 1);
            old.Exit();
        }
        Push(s);
    }

    /// <summary>
    /// Base class of the states. A state that changes the stack must return
    /// right after: it is no longer the top state.
    /// </summary>
    abstract class GameState
    {
        /// <summary>Seconds since the state was entered.</summary>
        public float T;
        public string Name => GetType().Name.Replace("State", "");
        public virtual void Enter() { }
        public virtual void Update() { }
        public virtual void Exit() { }
        /// <summary>The state above this one was popped.</summary>
        public virtual void Resume() { }
    }

    // =====================================================================
    // STATES : the main gameplay sequence, one class per state
    // =====================================================================

    sealed class FadeInState : GameState
    {
        public override void Update()
        {
            fadeAlpha = 1 - T / 0.5f;
            if (T >= 0.5f)
            {
                fadeAlpha = 0;
                Replace(new CombatIntroState());
            }
        }
    }

    sealed class CombatIntroState : GameState
    {
        public override void Enter() => ShowBanner($"Combat {combatNumber}");

        public override void Update()
        {
            if (T >= 1.3f)
                Replace(new PlayerTurnStartState());
        }
    }

    sealed class PlayerTurnStartState : GameState
    {
        public override void Enter()
        {
            turnNumber++;
            playerBlock = 0;
            playerEnergy = playerMaxEnergy;
            energyPulse = 1;
            ShowBanner("Your Turn");
        }

        public override void Update()
        {
            if (T >= 0.6f)
                Replace(new DrawingCardsState(HandSize));
        }
    }

    sealed class DrawingCardsState : GameState
    {
        int left;
        float next;

        public DrawingCardsState(int count) => left = count;

        public override void Update()
        {
            if (left > 0 && T >= next)
            {
                DrawOneCard();
                left--;
                next = T + 0.12f;
            }
            if (left == 0 && T >= next)
                Replace(new PlayerIdleState());
        }
    }

    sealed class PlayerIdleState : GameState
    {
        public override void Update()
        {
            if (click && hoveredCard >= 0)
            {
                var card = hand[hoveredCard];
                if (card.Cost > playerEnergy)
                {
                    card.Shake = 1;
                    AddText(card.Pos - new Vector2(0, 150), "Not enough energy", new Color(255, 200, 80, 255), 26);
                }
                else if (card.Target == CardTarget.Enemy)
                    Push(new TargetingState(card));
                else
                    Push(new CardPlayingState(card, null));
            }
            else if ((click && endTurnHovered) || endTurnKey)
                Replace(new DiscardingHandState());
        }
    }

    /// <summary>Pushed on top of PlayerIdle: popping it cancels the targeting.</summary>
    sealed class TargetingState : GameState
    {
        public readonly Card Card;

        public TargetingState(Card card) => Card = card;

        public override void Update()
        {
            if (cancel)
                Pop();
            else if (click)
            {
                if (hoveredEnemy != null)
                    Replace(new CardPlayingState(Card, hoveredEnemy));
                else
                    Pop();
            }
        }
    }

    /// <summary>On top of PlayerIdle: the card flies to the center, then its actions resolve.</summary>
    sealed class CardPlayingState : GameState
    {
        public readonly Card Card;
        readonly Enemy? target;

        public CardPlayingState(Card card, Enemy? target)
        {
            Card = card;
            this.target = target;
        }

        public override void Enter()
        {
            playerEnergy -= Card.Cost;
            energyPulse = 1;
            hand.Remove(Card);
        }

        public override void Update()
        {
            if (T >= 0.22f)
            {
                Card.Play(target);
                SendToDiscard(Card);
                Replace(new ResolvingActionsState());   // pops back to PlayerIdle when done
            }
        }
    }

    /// <summary>Resolves the queued actions one by one, then pops back to the state that pushed it.</summary>
    sealed class ResolvingActionsState : GameState
    {
        float wait;

        public override void Update()
        {
            while (T >= wait && Game.Actions.Count > 0)
            {
                wait += ExecuteAction(Game.Actions.Dequeue());
                if (playerHp <= 0 || enemies.All(e => e.Dead))
                {
                    Game.Actions.Clear();
                    ResetTo(new EndScreenState(playerHp > 0));
                    return;
                }
            }
            if (T >= wait && Game.Actions.Count == 0)
                Pop();
        }
    }

    sealed class DiscardingHandState : GameState
    {
        float next;

        public override void Enter()
        {
            if (playerWeak > 0) playerWeak--;
            if (playerVulnerable > 0) playerVulnerable--;
        }

        public override void Update()
        {
            if (hand.Count > 0 && T >= next)
            {
                var card = hand[^1];
                hand.RemoveAt(hand.Count - 1);
                SendToDiscard(card);
                next = T + 0.06f;
            }
            if (hand.Count == 0 && T >= next)
                Replace(new EnemyTurnStartState());
        }
    }

    sealed class EnemyTurnStartState : GameState
    {
        public override void Enter()
        {
            ShowBanner("Enemy Turn");
            foreach (var e in enemies)
                e.Block = 0;
        }

        public override void Update()
        {
            if (T >= 0.9f)
                Replace(new EnemyActingState(0));
        }
    }

    /// <summary>One enemy acts: lunge, intent, then ResolvingActions is pushed on top.</summary>
    sealed class EnemyActingState : GameState
    {
        int index;
        bool executed;

        public EnemyActingState(int index) => this.index = index;

        public override void Enter()
        {
            while (index < enemies.Count && enemies[index].Dead)
                index++;
            if (index >= enemies.Count)
            {
                Replace(new EnemyTurnEndState());
                return;
            }
            enemies[index].LungeT = 0.001f;
        }

        public override void Update()
        {
            if (!executed && T >= 0.2f)
            {
                executed = true;
                enemies[index].ExecuteIntent();
                Push(new ResolvingActionsState());
            }
        }

        /// <summary>Its actions are resolved: next enemy.</summary>
        public override void Resume() => Replace(new EnemyActingState(index + 1));
    }

    sealed class EnemyTurnEndState : GameState
    {
        public override void Enter()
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

        public override void Update()
        {
            if (T >= 0.4f)
                Replace(new PlayerTurnStartState());
        }
    }

    sealed class EndScreenState : GameState
    {
        public readonly bool Win;

        public EndScreenState(bool win) => Win = win;

        public override void Update()
        {
            if (T >= 1.0f && click)
                Replace(new FadeOutState(newRun: !Win));
        }
    }

    sealed class FadeOutState : GameState
    {
        readonly bool newRun;

        public FadeOutState(bool newRun) => this.newRun = newRun;

        public override void Update()
        {
            fadeAlpha = T / 0.5f;
            if (T >= 0.5f)
            {
                fadeAlpha = 1;
                if (newRun)
                    NewRun();
                StartCombat();
                Replace(new FadeInState());
            }
        }
    }

    // =====================================================================
    // INIT / UPDATE / DRAW : called by Program
    // =====================================================================

    public static void Init()
    {
        Game.Actions.Clear();
        floatingTexts.Clear();
        bannerTimer = 0;
        screenShake = 0;
        fadeAlpha = 1;
        NewRun();
        StartCombat();
        stack.Clear();
        Push(new FadeInState());
    }

    public static void Update(float dt)
    {
        // Input of this frame, read by the top state.
        mouse = Raylib.GetMousePosition();
        click = Raylib.IsMouseButtonPressed(MouseButton.Left);
        cancel = Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsKeyPressed(KeyboardKey.Escape);
        endTurnKey = Raylib.IsKeyPressed(KeyboardKey.E);
        hoveredCard = Top is PlayerIdleState ? HandCardAt(mouse, hand.Count) : -1;
        hoveredEnemy = Top is TargetingState ? EnemyAt(mouse, enemies) : null;
        endTurnHovered = Top is PlayerIdleState && Raylib.CheckCollisionPointRec(mouse, EndTurnButton);

        // Only the top state runs.
        var top = Top;
        top.T += dt;
        top.Update();

        UpdateVisuals(dt);
    }

    public static void Draw()
    {
        var top = Top;
        bool idle = top is PlayerIdleState;
        var targeting = top as TargetingState;

        BeginWorld(screenShake);
        DrawBackground();
        DrawPlayer(playerHp, playerMaxHp, playerDisplayHp, playerBlock, playerStrength, playerWeak, playerVulnerable,
                   playerFlash, playerHitShake, playerLungeT);
        for (int i = 0; i < enemies.Count; i++)
        {
            var e = enemies[i];
            DrawEnemy(e, i, targeting != null && hoveredEnemy == e, EnemyDamage(e, e.IntentValue));
        }
        DrawPiles(drawPile.Count, discardPile.Count - flyingCards.Count, drawPilePulse, discardPilePulse);
        DrawEnergy(playerEnergy, playerMaxEnergy, energyPulse);
        DrawEndTurnButton(idle, endTurnHovered, idle && hand.All(c => c.Cost > playerEnergy));
        DrawHand(hand, RaisedCard(), flyingCards, c => idle && c.Cost <= playerEnergy, playerEnergy);
        if (top is CardPlayingState playing)
            DrawCard(playing.Card, 1, true, playerEnergy);
        if (targeting != null)
            DrawTargetingArrow(targeting.Card.Pos - new Vector2(0, CardH * HoverScale / 2), mouse, hoveredEnemy != null);
        foreach (var t in floatingTexts)
            DrawFloatingText(t);
        DrawTopInfo(combatNumber, turnNumber, deck.Count, targeting != null);
        // The stack, bottom to top: shows how states pile up.
        DrawTextLeft("Stack: " + string.Join(" > ", stack.Select(s => s.Name)), new Vector2(16, 38), 16, new Color(170, 160, 190, 255));
        EndWorld();

        BeginScreen();
        DrawBanner(bannerText, bannerTimer > 0 ? 1 - bannerTimer / BannerDuration : 0);
        if (top is EndScreenState end)
            DrawEndScreen(end.Win, end.T);
        DrawFade(fadeAlpha);
        EndScreen();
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
        floatingTexts.Clear();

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

    /// <summary>Executes one action, returns how long to wait before the next one.</summary>
    static float ExecuteAction(GameAction a)
    {
        switch (a.Type)
        {
            case ActionType.DamageEnemy:
                if (a.Target == null || a.Target.Dead) return 0;
                HitEnemy(a.Target, a.Amount);
                return 0.25f;

            case ActionType.DamageAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead).ToList())
                    HitEnemy(e, a.Amount);
                return 0.3f;

            case ActionType.DamageRandomEnemy:
                var alive = enemies.Where(e => !e.Dead).ToList();
                if (alive.Count == 0) return 0;
                HitEnemy(alive[Game.Rng.Next(alive.Count)], a.Amount);
                return 0.2f;

            case ActionType.DamagePlayer:
                if (a.Source == null || a.Source.Dead) return 0;
                HitPlayer(a.Source, a.Amount);
                return 0.3f;

            case ActionType.PlayerBlock:
                playerBlock += a.Amount;
                AddText(PlayerHome + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                return 0.15f;

            case ActionType.EnemyBlock:
                if (a.Source == null || a.Source.Dead) return 0;
                a.Source.Block += a.Amount;
                AddText(a.Source.Home + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30);
                return 0.25f;

            case ActionType.DrawCard:
                DrawOneCard();
                return 0.12f;

            case ActionType.GainEnergy:
                playerEnergy += a.Amount;
                energyPulse = 1;
                AddText(EnergyPos + new Vector2(0, -50), $"+{a.Amount} Energy", new Color(255, 200, 80, 255), 28);
                return 0.15f;

            case ActionType.LoseHp:
                playerHp = Math.Max(0, playerHp - a.Amount);
                playerFlash = 1;
                playerHitShake = 0.6f;
                AddText(PlayerHome + new Vector2(0, -90), $"-{a.Amount}", new Color(255, 80, 80, 255), 40);
                return 0.2f;

            case ActionType.StatusEnemy:
                if (a.Target == null || a.Target.Dead) return 0;
                AddStatus(a.Target, a.Status, a.Amount);
                return 0.15f;

            case ActionType.StatusAllEnemies:
                foreach (var e in enemies.Where(e => !e.Dead))
                    AddStatus(e, a.Status, a.Amount);
                return 0.3f;

            case ActionType.StatusPlayer:
                switch (a.Status)
                {
                    case StatusKind.Strength: playerStrength += a.Amount; break;
                    case StatusKind.Weak: playerWeak += a.Amount; break;
                    case StatusKind.Vulnerable: playerVulnerable += a.Amount; break;
                }
                AddText(PlayerHome + new Vector2(0, -110), $"+{a.Amount} {a.Status}", StatusColor(a.Status), 28);
                return 0.2f;

            case ActionType.Say:
                if (a.Source == null || a.Source.Dead) return 0;
                AddText(a.Source.Home + new Vector2(0, -100), a.Text ?? "", new Color(255, 120, 100, 255), 30);
                return 0.4f;
        }
        return 0;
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
        if (Top is PlayerIdleState) return hoveredCard;
        if (Top is TargetingState t) return hand.IndexOf(t.Card);
        return -1;
    }

    static void UpdateVisuals(float dt)
    {
        AnimateHand(hand, RaisedCard(), dt);

        // Card being played goes to the center.
        if (Top is CardPlayingState playing)
        {
            var c = playing.Card;
            c.Pos = Damp(c.Pos, PlayPos, 18, dt);
            c.Rot = Damp(c.Rot, 0, 18, dt);
            c.Scale = Damp(c.Scale, 1.35f, 18, dt);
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

        playerDisplayHp = Damp(playerDisplayHp, playerHp, 6, dt);
        playerFlash = Math.Max(0, playerFlash - dt * 5);
        playerHitShake = Math.Max(0, playerHitShake - dt * 3);
        if (playerLungeT > 0) { playerLungeT += dt * 3f; if (playerLungeT >= 1) playerLungeT = 0; }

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
}
