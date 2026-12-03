using System.Numerics;
using Raylib_cs;
using static CardGame.Visuals;

namespace CardGame;

/// <summary>
/// Fifth implementation of the combat loop: a behavior tree, i.e. the
/// sequence described as data.
///
/// BuildTree() assembles the whole combat once, from small nodes:
///   Sequence(a, b, c)      a then b then c; fails as soon as one fails
///   Selector(a, b)         the first one that does not fail
///   Race(a, b)             all at once, the first to finish wins
///   Repeat(n, x), RepeatUntil(cond, x), Forever(x)
///   Do(action), Condition(test), Wait(s), WaitUntil(test), Tween(s, apply)
///   Label("name", x)       names a branch (shown on screen while it runs)
/// Then the tree is ticked once per frame: each node answers Running,
/// Success or Failure. No code "runs" the combat: the tree is the combat.
/// The game variables stay flat; the nodes read and write them through lambdas.
/// </summary>
public static class GameplayTree
{
    // =====================================================================
    // VARIABLES (flat)
    // =====================================================================

    // ---- Constants ------------------------------------------------------
    const int DeckSize = 12, HandSize = 5, MaxHand = 10, StartEnergy = 3, StartHp = 70;
    const float BannerDuration = 1.3f;

    // ---- Tree -------------------------------------------------------------
    static Node root = null!;
    static float clock;
    static int frame;
    static readonly List<string> activeLabels = new();

    // ---- Run ------------------------------------------------------------
    static int combatNumber;
    static int turnNumber;
    static bool combatOver, turnEnded;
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
    static int enemyIndex;

    // ---- Player choices ---------------------------------------------------
    static bool choosingCard;
    static Card? chosenCard;
    static Card? targetingCard;
    static Enemy? pickedEnemy;
    static Card? playingCard;
    static float actionDelay;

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
    static bool endScreenShown, endScreenWin;
    static float endScreenStart;

    // =====================================================================
    // THE TREE : the main gameplay sequence, as data
    // =====================================================================

    static Node BuildTree() =>
        Forever(Sequence(
            Label("Combat", Race(
                CombatTree(),
                WaitUntil(() => combatOver))),
            Label("End screen", Sequence(
                Do(ShowEndScreen),
                Wait(1.0f),
                WaitUntil(() => click),
                Tween(0.5f, t => fadeAlpha = t),
                Do(NextCombat)))));

    static Node CombatTree() =>
        Sequence(
            Tween(0.5f, t => fadeAlpha = 1 - t),
            Do(() => ShowBanner($"Combat {combatNumber}")),
            Wait(1.3f),
            Forever(Sequence(
                Label("Player turn", PlayerTurn()),
                Label("Enemy turn", EnemyTurn()))));

    static Node PlayerTurn() =>
        Sequence(
            Do(StartPlayerTurn),
            Wait(0.6f),
            Label("Draw", Repeat(HandSize, Sequence(
                Do(DrawOneCard),
                Wait(0.12f)))),
            RepeatUntil(() => turnEnded, Label("Choose", PlayerAction())),
            Do(EndPlayerTurn),
            Label("Discard", RepeatUntil(() => hand.Count == 0, Sequence(
                Do(DiscardLastCard),
                Wait(0.06f)))));

    /// <summary>One choice of the player: a card (played, or refused), or the end of the turn.</summary>
    static Node PlayerAction() =>
        Sequence(
            Do(() => { choosingCard = true; chosenCard = null; }),
            Race(
                Sequence(WaitUntil(() => click && hoveredCard >= 0), Do(() => chosenCard = hand[hoveredCard])),
                Sequence(WaitUntil(() => (click && endTurnHovered) || endTurnKey), Do(() => turnEnded = true))),
            Do(() => choosingCard = false),
            Condition(() => chosenCard != null),
            Selector(
                Sequence(
                    Condition(() => chosenCard!.Cost > playerEnergy),
                    Do(NotEnoughEnergy)),
                Sequence(
                    Selector(
                        Condition(() => chosenCard!.Target != CardTarget.Enemy),
                        Label("Target", PickTarget())),
                    Label("Play card", Sequence(
                        Do(StartPlayingCard),
                        Wait(0.22f),
                        Do(PlayCardEffects),
                        ResolveActions())))));

    /// <summary>Fails if the player cancels.</summary>
    static Node PickTarget() =>
        Sequence(
            Do(() => { targetingCard = chosenCard; pickedEnemy = null; }),
            Race(
                Sequence(WaitUntil(() => click && hoveredEnemy != null), Do(() => pickedEnemy = hoveredEnemy)),
                WaitUntil(() => cancel || (click && hoveredEnemy == null))),
            Do(() => targetingCard = null),
            Condition(() => pickedEnemy != null));

    static Node EnemyTurn() =>
        Sequence(
            Do(StartEnemyTurn),
            Wait(0.9f),
            RepeatUntil(() => enemyIndex >= enemies.Count, Sequence(
                Selector(
                    Condition(() => enemies[enemyIndex].Dead),
                    Label("Enemy acts", Sequence(
                        Do(() => enemies[enemyIndex].LungeT = 0.001f),
                        Wait(0.2f),
                        Do(() => enemies[enemyIndex].ExecuteIntent()),
                        ResolveActions()))),
                Do(() => enemyIndex++))),
            Do(EndEnemyTurn),
            Wait(0.4f));

    /// <summary>Resolves the queued actions one by one. Once the combat is over, it waits forever (the Race stops it).</summary>
    static Node ResolveActions() =>
        Label("Resolve", RepeatUntil(() => Game.Actions.Count == 0, Sequence(
            Do(ExecuteNextAction),
            Wait(() => combatOver ? float.MaxValue : actionDelay))));

    // ---- What the Do() nodes do -------------------------------------------

    static void StartPlayerTurn()
    {
        turnNumber++;
        turnEnded = false;
        playerBlock = 0;
        playerEnergy = playerMaxEnergy;
        energyPulse = 1;
        ShowBanner("Your Turn");
    }

    static void EndPlayerTurn()
    {
        if (playerWeak > 0) playerWeak--;
        if (playerVulnerable > 0) playerVulnerable--;
    }

    static void DiscardLastCard()
    {
        var card = hand[^1];
        hand.RemoveAt(hand.Count - 1);
        SendToDiscard(card);
    }

    static void NotEnoughEnergy()
    {
        chosenCard!.Shake = 1;
        AddText(chosenCard.Pos - new Vector2(0, 150), "Not enough energy", new Color(255, 200, 80, 255), 26);
    }

    static void StartPlayingCard()
    {
        var card = chosenCard!;
        playerEnergy -= card.Cost;
        energyPulse = 1;
        hand.Remove(card);
        playingCard = card;
    }

    static void PlayCardEffects()
    {
        var card = playingCard!;
        playingCard = null;
        card.Play(card.Target == CardTarget.Enemy ? pickedEnemy : null);
        SendToDiscard(card);
    }

    static void StartEnemyTurn()
    {
        ShowBanner("Enemy Turn");
        foreach (var e in enemies)
            e.Block = 0;
        enemyIndex = 0;
    }

    static void EndEnemyTurn()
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

    static void ExecuteNextAction()
    {
        actionDelay = ExecuteAction(Game.Actions.Dequeue());
        if (playerHp <= 0 || enemies.All(e => e.Dead))
        {
            Game.Actions.Clear();
            combatOver = true;
        }
    }

    static void ShowEndScreen()
    {
        choosingCard = false;
        targetingCard = null;
        playingCard = null;
        endScreenShown = true;
        endScreenWin = playerHp > 0;
        endScreenStart = clock;
    }

    static void NextCombat()
    {
        endScreenShown = false;
        if (!endScreenWin)
            NewRun();
        StartCombat();
    }

    // =====================================================================
    // INIT / UPDATE / DRAW : called by Program
    // =====================================================================

    public static void Init()
    {
        Game.Actions.Clear();
        floatingTexts.Clear();
        clock = 0;
        frame = 0;
        bannerTimer = 0;
        screenShake = 0;
        fadeAlpha = 1;
        endScreenShown = false;
        choosingCard = false;
        targetingCard = null;
        playingCard = null;
        NewRun();
        StartCombat();
        root = BuildTree();
    }

    public static void Update(float dt)
    {
        // Input of this frame, read by the conditions of the tree.
        mouse = Raylib.GetMousePosition();
        click = Raylib.IsMouseButtonPressed(MouseButton.Left);
        cancel = Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsKeyPressed(KeyboardKey.Escape);
        endTurnKey = Raylib.IsKeyPressed(KeyboardKey.E);
        hoveredCard = choosingCard ? HandCardAt(mouse, hand.Count) : -1;
        hoveredEnemy = targetingCard != null ? EnemyAt(mouse, enemies) : null;
        endTurnHovered = choosingCard && Raylib.CheckCollisionPointRec(mouse, EndTurnButton);

        // One tick of the whole tree.
        clock += dt;
        frame++;
        activeLabels.Clear();
        root.Tick();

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
        // The running branches of the tree, from the root.
        DrawTextLeft("Tree: " + string.Join(" > ", activeLabels), new Vector2(16, 38), 16, new Color(170, 160, 190, 255));
        EndWorld();

        BeginScreen();
        DrawBanner(bannerText, bannerTimer > 0 ? 1 - bannerTimer / BannerDuration : 0);
        if (endScreenShown)
            DrawEndScreen(endScreenWin, clock - endScreenStart);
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
        combatOver = false;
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
        if (choosingCard) return hoveredCard;
        if (targetingCard != null) return hand.IndexOf(targetingCard);
        return -1;
    }

    static void UpdateVisuals(float dt)
    {
        AnimateHand(hand, RaisedCard(), dt);

        if (playingCard != null)
        {
            playingCard.Pos = Damp(playingCard.Pos, PlayPos, 18, dt);
            playingCard.Rot = Damp(playingCard.Rot, 0, 18, dt);
            playingCard.Scale = Damp(playingCard.Scale, 1.35f, 18, dt);
        }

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

    // =====================================================================
    // NODES : the building blocks of the tree
    // =====================================================================

    enum Status { Running, Success, Failure }

    abstract class Node
    {
        /// <summary>Advances the node by one frame.</summary>
        public abstract Status Tick();
        /// <summary>Back to the start, before the node runs again.</summary>
        public virtual void Reset() { }
    }

    static Node Do(Action action) => new DoNode(action);
    static Node Condition(Func<bool> test) => new ConditionNode(test);
    static Node Wait(float seconds) => new WaitNode(() => seconds);
    static Node Wait(Func<float> seconds) => new WaitNode(seconds);
    static Node WaitUntil(Func<bool> test) => new WaitUntilNode(test);
    static Node Tween(float duration, Action<float> apply) => new TweenNode(duration, apply);
    static Node Sequence(params Node[] children) => new SequenceNode(children);
    static Node Selector(params Node[] children) => new SelectorNode(children);
    static Node Race(params Node[] children) => new RaceNode(children);
    static Node Repeat(int count, Node child) => new RepeatNode(count, () => false, child);
    static Node RepeatUntil(Func<bool> done, Node child) => new RepeatNode(int.MaxValue, done, child);
    static Node Forever(Node child) => new RepeatNode(int.MaxValue, () => false, child);
    static Node Label(string name, Node child) => new LabelNode(name, child);

    sealed class DoNode : Node
    {
        readonly Action action;
        public DoNode(Action action) => this.action = action;
        public override Status Tick()
        {
            action();
            return Status.Success;
        }
    }

    sealed class ConditionNode : Node
    {
        readonly Func<bool> test;
        public ConditionNode(Func<bool> test) => this.test = test;
        public override Status Tick() => test() ? Status.Success : Status.Failure;
    }

    sealed class WaitNode : Node
    {
        readonly Func<float> seconds;
        float end = float.NaN;
        public WaitNode(Func<float> seconds) => this.seconds = seconds;
        public override Status Tick()
        {
            if (float.IsNaN(end))
                end = clock + seconds();
            return clock >= end ? Status.Success : Status.Running;
        }
        public override void Reset() => end = float.NaN;
    }

    /// <summary>Succeeds on the first frame where the test is true, from the frame after it started.</summary>
    sealed class WaitUntilNode : Node
    {
        readonly Func<bool> test;
        int startFrame = -1;
        public WaitUntilNode(Func<bool> test) => this.test = test;
        public override Status Tick()
        {
            if (startFrame < 0)
                startFrame = frame;
            return frame > startFrame && test() ? Status.Success : Status.Running;
        }
        public override void Reset() => startFrame = -1;
    }

    sealed class TweenNode : Node
    {
        readonly float duration;
        readonly Action<float> apply;
        float start = float.NaN;
        public TweenNode(float duration, Action<float> apply)
        {
            this.duration = duration;
            this.apply = apply;
        }
        public override Status Tick()
        {
            if (float.IsNaN(start))
                start = clock;
            float t = Math.Clamp((clock - start) / duration, 0, 1);
            apply(t);
            return t >= 1 ? Status.Success : Status.Running;
        }
        public override void Reset() => start = float.NaN;
    }

    sealed class SequenceNode : Node
    {
        readonly Node[] children;
        int current;
        public SequenceNode(Node[] children) => this.children = children;
        public override Status Tick()
        {
            while (current < children.Length)
            {
                var s = children[current].Tick();
                if (s != Status.Success)
                    return s;   // Running: continue next frame; Failure: the whole sequence fails
                current++;
            }
            return Status.Success;
        }
        public override void Reset()
        {
            current = 0;
            foreach (var c in children) c.Reset();
        }
    }

    sealed class SelectorNode : Node
    {
        readonly Node[] children;
        int current;
        public SelectorNode(Node[] children) => this.children = children;
        public override Status Tick()
        {
            while (current < children.Length)
            {
                var s = children[current].Tick();
                if (s != Status.Failure)
                    return s;   // Running or Success: this branch is the chosen one
                current++;
            }
            return Status.Failure;
        }
        public override void Reset()
        {
            current = 0;
            foreach (var c in children) c.Reset();
        }
    }

    /// <summary>Ticks all its children every frame; the first one to finish gives the result.</summary>
    sealed class RaceNode : Node
    {
        readonly Node[] children;
        public RaceNode(Node[] children) => this.children = children;
        public override Status Tick()
        {
            foreach (var c in children)
            {
                var s = c.Tick();
                if (s != Status.Running)
                    return s;
            }
            return Status.Running;
        }
        public override void Reset()
        {
            foreach (var c in children) c.Reset();
        }
    }

    /// <summary>Runs its child again and again (whatever its result), up to count times or until done() is true.</summary>
    sealed class RepeatNode : Node
    {
        readonly int count;
        readonly Func<bool> done;
        readonly Node child;
        int iteration;
        bool childStarted;
        public RepeatNode(int count, Func<bool> done, Node child)
        {
            this.count = count;
            this.done = done;
            this.child = child;
        }
        public override Status Tick()
        {
            int loopsThisFrame = 0;
            while (true)
            {
                if (!childStarted)
                {
                    if (iteration >= count || done())
                        return Status.Success;
                    child.Reset();
                    childStarted = true;
                }
                if (child.Tick() == Status.Running)
                    return Status.Running;
                childStarted = false;
                iteration++;
                if (++loopsThisFrame > 10000)
                    throw new InvalidOperationException("A Repeat node loops without ever waiting.");
            }
        }
        public override void Reset()
        {
            iteration = 0;
            childStarted = false;
        }
    }

    /// <summary>Names a branch: while it runs, its name is shown on screen.</summary>
    sealed class LabelNode : Node
    {
        readonly string name;
        readonly Node child;
        public LabelNode(string name, Node child)
        {
            this.name = name;
            this.child = child;
        }
        public override Status Tick()
        {
            int index = activeLabels.Count;
            activeLabels.Add(name);
            var s = child.Tick();
            if (s != Status.Running)
                activeLabels.RemoveRange(index, activeLabels.Count - index);
            return s;
        }
        public override void Reset() => child.Reset();
    }
}
