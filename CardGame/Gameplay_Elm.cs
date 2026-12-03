using System.Collections.Immutable;
using System.Numerics;
using Raylib_cs;
using static CardGame.Visuals;

namespace CardGame;

/// <summary>
/// Sixth implementation of the combat loop: the Elm architecture.
///
///   Model    one immutable value holds the whole game state (records, immutable lists).
///   Msg      everything that can happen: a frame passed, a card was clicked...
///   Update   a pure function (Model, Msg) -> (new Model, effects). Never changes anything,
///            builds a new model. Randomness comes from a seed stored in the model.
///   View     draws a Model. Never changes it.
///   Effects  what Update asks the outside world to do (floating texts, shake, sounds
///            if we had some): the shell applies them to the view-only variables.
///
/// Since a model is a plain value, keeping an old one costs nothing: Z undoes the
/// last card played (same seed, so replaying it gives the same random draws).
///
/// The card and enemy classes are shared with the other implementations and mutable:
/// here, Card objects are only identities, and each Enemy object is a "body" used
/// to draw the enemy and to run its AI; Load() copies the model into it first.
/// </summary>
public static class GameplayElm
{
    // =====================================================================
    // MODEL
    // =====================================================================

    const int DeckSize = 12, HandSize = 5, MaxHand = 10, StartEnergy = 3, StartHp = 70;
    const float BannerDuration = 1.3f, FadeDuration = 0.5f;

    sealed record Model(
        Phase Phase,
        int Combat,
        int Turn,
        ImmutableList<Card> Deck,
        ImmutableList<Card> DrawPile,
        ImmutableList<Card> Hand,
        ImmutableList<Card> DiscardPile,
        Player Player,
        ImmutableList<Foe> Enemies,
        ImmutableQueue<GameAction> Actions,
        ImmutableStack<Model> History,   // models to go back to with Z
        int Seed);

    sealed record Player(int Hp, int MaxHp, int Block, int Energy, int MaxEnergy, int Strength, int Weak, int Vulnerable);

    sealed record Foe(Enemy Body, int Hp, int MaxHp, int Block, int Strength, int Weak, int Vulnerable, int Turn,
                      bool Dead, IntentKind Intent, int IntentValue, int IntentHits);

    /// <summary>Where we are in the combat. T = seconds spent in this phase.</summary>
    abstract record Phase { public float T { get; init; } }
    sealed record FadingIn : Phase;
    sealed record Intro : Phase;
    sealed record TurnStart : Phase;
    sealed record Drawing(int Left) : Phase;
    sealed record Choosing : Phase;
    sealed record Targeting(Card Card) : Phase;
    sealed record Playing(Card Card, Enemy? Target) : Phase;
    sealed record Resolving(Phase Then, float Wait) : Phase;
    sealed record Discarding : Phase;
    sealed record EnemyTurnStart : Phase;
    sealed record EnemyActing(int Index) : Phase;
    sealed record EnemyTurnEnd : Phase;
    sealed record Over(bool Win) : Phase;
    sealed record FadingOut(bool NewRun) : Phase;

    // =====================================================================
    // MESSAGES and EFFECTS
    // =====================================================================

    abstract record Msg;
    sealed record Tick(float Dt) : Msg;
    sealed record CardClicked(int Index) : Msg;
    sealed record EnemyClicked(int Index) : Msg;
    sealed record EndTurnPressed : Msg;
    sealed record Clicked : Msg;          // a click on nothing in particular
    sealed record CancelPressed : Msg;
    sealed record UndoPressed : Msg;

    abstract record Fx;
    sealed record TextFx(Vector2 Pos, string Text, Color Color, float Size) : Fx;
    sealed record BannerFx(string Text) : Fx;
    sealed record EnemyHitFx(Enemy Body, int HpLoss) : Fx;
    sealed record PlayerHitFx(int HpLoss) : Fx;
    sealed record PlayerHurtFx(int Amount) : Fx;
    sealed record LungeFx(Enemy Body) : Fx;
    sealed record IntentPopFx(Enemy Body, float Amount) : Fx;
    sealed record CardDrawnFx(Card Card) : Fx;
    sealed record CardDiscardedFx(Card Card) : Fx;
    sealed record CardRefusedFx(Card Card) : Fx;
    sealed record ShuffledFx : Fx;
    sealed record EnergyPulseFx : Fx;
    sealed record UndoneFx : Fx;

    // =====================================================================
    // UPDATE : pure, (Model, Msg) -> (Model, effects)
    // =====================================================================

    static (Model, List<Fx>) Update(Model m, Msg msg)
    {
        var fx = new List<Fx>();
        m = msg switch
        {
            Tick t => OnTick(m with { Phase = m.Phase with { T = m.Phase.T + t.Dt } }, t.Dt, fx),
            _ => OnInput(m, msg, fx),
        };
        return (m, fx);
    }

    /// <summary>Time passes: phases that wait for a delay move on.</summary>
    static Model OnTick(Model m, float dt, List<Fx> fx)
    {
        float t = m.Phase.T;
        switch (m.Phase)
        {
            case FadingIn when t >= FadeDuration:
                return Enter(m, new Intro(), fx);
            case Intro when t >= BannerDuration:
                return Enter(m, new TurnStart(), fx);
            case TurnStart when t >= 0.6f:
                return Enter(m, new Drawing(HandSize), fx);
            case Drawing d when t >= 0.12f:
                return Enter(m, d with { T = 0 }, fx);
            case Playing p when t >= 0.22f:
                m = m with
                {
                    Actions = Capture(m.Actions, () => p.Card.Play(p.Target)),
                    DiscardPile = m.DiscardPile.Add(p.Card),
                };
                fx.Add(new CardDiscardedFx(p.Card));
                return Enter(m, new Resolving(new Choosing(), 0), fx);
            case Resolving r:
                return Resolve(m, r with { Wait = r.Wait - dt }, fx);
            case Discarding when t >= 0.06f:
                return Enter(m, new Discarding(), fx);
            case EnemyTurnStart when t >= 0.9f:
                return Enter(m, new EnemyActing(0), fx);
            case EnemyActing a when t >= 0.2f:
                m = m with { Actions = Capture(m.Actions, () => Load(m.Enemies[a.Index]).ExecuteIntent()) };
                return Enter(m, new Resolving(new EnemyActing(a.Index + 1), 0), fx);
            case EnemyTurnEnd when t >= 0.4f:
                return Enter(m, new TurnStart(), fx);
            case FadingOut f when t >= FadeDuration:
                if (f.NewRun)
                    m = NewRun(m);
                return StartCombat(m, fx);
        }
        return m;
    }

    /// <summary>The player did something: what it means depends on the phase.</summary>
    static Model OnInput(Model m, Msg msg, List<Fx> fx)
    {
        switch (m.Phase, msg)
        {
            case (Choosing, CardClicked c):
                var card = m.Hand[c.Index];
                if (card.Cost > m.Player.Energy)
                {
                    fx.Add(new CardRefusedFx(card));
                    return m;
                }
                return card.Target == CardTarget.Enemy
                    ? Enter(m, new Targeting(card), fx)
                    : Play(m, card, null, fx);

            case (Choosing, EndTurnPressed):
                m = m with { Player = m.Player with
                {
                    Weak = Math.Max(0, m.Player.Weak - 1),
                    Vulnerable = Math.Max(0, m.Player.Vulnerable - 1),
                } };
                return Enter(m, new Discarding(), fx);

            case (Choosing, UndoPressed) when !m.History.IsEmpty:
                fx.Add(new UndoneFx());
                return m.History.Peek();

            case (Targeting tg, EnemyClicked e) when !m.Enemies[e.Index].Dead:
                return Play(m, tg.Card, m.Enemies[e.Index].Body, fx);

            case (Targeting, CancelPressed or Clicked):
                return m with { Phase = new Choosing() };

            case (Over o, Clicked) when o.T >= 1:
                return m with { Phase = new FadingOut(!o.Win) };
        }
        return m;
    }

    /// <summary>Starts playing a card. The model before it is kept for undo.</summary>
    static Model Play(Model m, Card card, Enemy? target, List<Fx> fx)
    {
        var before = m with { Phase = new Choosing() };
        m = m with
        {
            History = m.History.Push(before),
            Hand = m.Hand.Remove(card),
            Player = m.Player with { Energy = m.Player.Energy - card.Cost },
        };
        fx.Add(new EnergyPulseFx());
        return Enter(m, new Playing(card, target), fx);
    }

    /// <summary>Switches to a phase and runs what happens when it starts.</summary>
    static Model Enter(Model m, Phase phase, List<Fx> fx)
    {
        m = m with { Phase = phase };
        switch (phase)
        {
            case Intro:
                fx.Add(new BannerFx($"Combat {m.Combat}"));
                break;

            case TurnStart:
                m = m with
                {
                    Turn = m.Turn + 1,
                    Player = m.Player with { Block = 0, Energy = m.Player.MaxEnergy },
                };
                fx.Add(new BannerFx("Your Turn"));
                fx.Add(new EnergyPulseFx());
                break;

            case Drawing d:
                if (d.Left == 0)
                    return Enter(m, new Choosing(), fx);
                m = DrawOneCard(m, fx);
                m = m with { Phase = new Drawing(d.Left - 1) };
                break;

            case Discarding:
                m = m with { History = ImmutableStack<Model>.Empty };   // no undo across turns
                if (m.Hand.IsEmpty)
                    return Enter(m, new EnemyTurnStart(), fx);
                var last = m.Hand[^1];
                m = m with { Hand = m.Hand.RemoveAt(m.Hand.Count - 1), DiscardPile = m.DiscardPile.Add(last) };
                fx.Add(new CardDiscardedFx(last));
                break;

            case EnemyTurnStart:
                fx.Add(new BannerFx("Enemy Turn"));
                m = m with { Enemies = m.Enemies.Select(e => e with { Block = 0 }).ToImmutableList() };
                break;

            case EnemyActing a:
                if (a.Index >= m.Enemies.Count)
                    return Enter(m, new EnemyTurnEnd(), fx);
                if (m.Enemies[a.Index].Dead)
                    return Enter(m, new EnemyActing(a.Index + 1), fx);
                fx.Add(new LungeFx(m.Enemies[a.Index].Body));
                break;

            case EnemyTurnEnd:
                var rng = TakeRng(ref m);
                m = m with { Enemies = m.Enemies.Select(e =>
                {
                    if (e.Dead) return e;
                    e = e with
                    {
                        Weak = Math.Max(0, e.Weak - 1),
                        Vulnerable = Math.Max(0, e.Vulnerable - 1),
                        Turn = e.Turn + 1,
                    };
                    var body = Load(e);
                    body.ChooseIntent(rng);
                    fx.Add(new IntentPopFx(body, 1));
                    return e with { Intent = body.Intent, IntentValue = body.IntentValue, IntentHits = body.IntentHits };
                }).ToImmutableList() };
                break;

            case Over:
                m = m with { History = ImmutableStack<Model>.Empty, Actions = ImmutableQueue<GameAction>.Empty };
                break;
        }
        return m;
    }

    /// <summary>Resolves the queued actions one by one, then goes on to r.Then.</summary>
    static Model Resolve(Model m, Resolving r, List<Fx> fx)
    {
        m = m with { Phase = r };
        if (r.Wait > 0)
            return m;
        if (m.Actions.IsEmpty)
            return Enter(m, r.Then, fx);

        m = m with { Actions = m.Actions.Dequeue(out var action) };
        (m, float delay) = ExecuteAction(m, action, fx);

        if (m.Player.Hp <= 0)
            return Enter(m, new Over(false), fx);
        if (m.Enemies.All(e => e.Dead))
            return Enter(m, new Over(true), fx);
        return m with { Phase = r with { Wait = delay } };
    }

    // =====================================================================
    // RUN / COMBAT SETUP
    // =====================================================================

    static Model NewModel(int seed)
    {
        var m = new Model(
            new FadingIn(), 0, 0,
            ImmutableList<Card>.Empty, ImmutableList<Card>.Empty, ImmutableList<Card>.Empty, ImmutableList<Card>.Empty,
            new Player(StartHp, StartHp, 0, 0, StartEnergy, 0, 0, 0),
            ImmutableList<Foe>.Empty, ImmutableQueue<GameAction>.Empty, ImmutableStack<Model>.Empty, seed);
        return NewRun(m);
    }

    static Model NewRun(Model m)
    {
        var rng = TakeRng(ref m);
        var deck = Enumerable.Range(0, DeckSize).Select(_ => Card.All[rng.Next(Card.All.Length)]()).ToImmutableList();
        return m with
        {
            Combat = 0,
            Deck = deck,
            Player = m.Player with { Hp = StartHp, MaxHp = StartHp },
        };
    }

    static Model StartCombat(Model m, List<Fx> fx)
    {
        var rng = TakeRng(ref m);
        int count = rng.Next(2, 4);
        float[] xs = count == 2 ? new[] { 820f, 1060f } : new[] { 730f, 910f, 1090f };
        var foes = ImmutableList.CreateBuilder<Foe>();
        for (int i = 0; i < count; i++)
        {
            var body = Enemy.All[rng.Next(Enemy.All.Length)]();
            body.Init(rng, new Vector2(xs[i], 330), 0.15f + i * 0.2f);
            foes.Add(new Foe(body, body.Hp, body.MaxHp, 0, 0, 0, 0, 0, false, body.Intent, body.IntentValue, body.IntentHits));
        }
        m = m with
        {
            Combat = m.Combat + 1,
            Turn = 0,
            DrawPile = Shuffle(m.Deck, rng),
            Hand = ImmutableList<Card>.Empty,
            DiscardPile = ImmutableList<Card>.Empty,
            Player = m.Player with { Block = 0, Energy = 0, MaxEnergy = StartEnergy, Strength = 0, Weak = 0, Vulnerable = 0 },
            Enemies = foes.ToImmutable(),
            Actions = ImmutableQueue<GameAction>.Empty,
            History = ImmutableStack<Model>.Empty,
        };
        return Enter(m, new FadingIn(), fx);
    }

    static Model DrawOneCard(Model m, List<Fx> fx)
    {
        if (m.Hand.Count >= MaxHand)
        {
            fx.Add(new TextFx(new Vector2(640, 480), "Hand is full", Color.White, 26));
            return m;
        }
        if (m.DrawPile.IsEmpty)
        {
            if (m.DiscardPile.IsEmpty)
                return m;
            var rng = TakeRng(ref m);
            m = m with { DrawPile = Shuffle(m.DiscardPile, rng), DiscardPile = ImmutableList<Card>.Empty };
            fx.Add(new ShuffledFx());
        }
        var card = m.DrawPile[^1];
        fx.Add(new CardDrawnFx(card));
        return m with { DrawPile = m.DrawPile.RemoveAt(m.DrawPile.Count - 1), Hand = m.Hand.Add(card) };
    }

    static ImmutableList<Card> Shuffle(ImmutableList<Card> cards, Random rng)
    {
        var list = cards.ToList();
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
        return list.ToImmutableList();
    }

    /// <summary>A random generator for this step; the model keeps the seed of the next one.</summary>
    static Random TakeRng(ref Model m)
    {
        var rng = new Random(m.Seed);
        m = m with { Seed = rng.Next() };
        return rng;
    }

    /// <summary>Runs a card or enemy method and collects the actions it queued in Game.Actions.</summary>
    static ImmutableQueue<GameAction> Capture(ImmutableQueue<GameAction> queue, Action run)
    {
        Game.Actions.Clear();
        run();
        foreach (var a in Game.Actions)
            queue = queue.Enqueue(a);
        Game.Actions.Clear();
        return queue;
    }

    /// <summary>Copies the state of a foe into its body (before running its AI or drawing it).</summary>
    static Enemy Load(Foe f)
    {
        var b = f.Body;
        b.Hp = f.Hp;
        b.MaxHp = f.MaxHp;
        b.Block = f.Block;
        b.Strength = f.Strength;
        b.Weak = f.Weak;
        b.Vulnerable = f.Vulnerable;
        b.Turn = f.Turn;
        b.Dead = f.Dead;
        b.Intent = f.Intent;
        b.IntentValue = f.IntentValue;
        b.IntentHits = f.IntentHits;
        return b;
    }

    // =====================================================================
    // ACTIONS : resolution of the actions queued by cards and enemies
    // =====================================================================

    /// <summary>Executes one action: the new model and how long to wait before the next one.</summary>
    static (Model, float) ExecuteAction(Model m, GameAction a, List<Fx> fx)
    {
        Foe? FoeOf(Enemy? body) => body == null ? null : m.Enemies.FirstOrDefault(f => f.Body == body);
        var target = FoeOf(a.Target);
        var source = FoeOf(a.Source);

        switch (a.Type)
        {
            case ActionType.DamageEnemy:
                if (target == null || target.Dead) return (m, 0);
                return (HitEnemy(m, target, a.Amount, fx), 0.25f);

            case ActionType.DamageAllEnemies:
                foreach (var f in m.Enemies.Where(f => !f.Dead).ToList())
                    m = HitEnemy(m, f, a.Amount, fx);
                return (m, 0.3f);

            case ActionType.DamageRandomEnemy:
                var alive = m.Enemies.Where(f => !f.Dead).ToList();
                if (alive.Count == 0) return (m, 0);
                var rng = TakeRng(ref m);
                return (HitEnemy(m, alive[rng.Next(alive.Count)], a.Amount, fx), 0.2f);

            case ActionType.DamagePlayer:
                if (source == null || source.Dead) return (m, 0);
                return (HitPlayer(m, source, a.Amount, fx), 0.3f);

            case ActionType.PlayerBlock:
                fx.Add(new TextFx(PlayerHome + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30));
                return (m with { Player = m.Player with { Block = m.Player.Block + a.Amount } }, 0.15f);

            case ActionType.EnemyBlock:
                if (source == null || source.Dead) return (m, 0);
                fx.Add(new TextFx(source.Body.Home + new Vector2(0, -90), $"+{a.Amount} Block", new Color(120, 180, 255, 255), 30));
                return (SetFoe(m, source, source with { Block = source.Block + a.Amount }), 0.25f);

            case ActionType.DrawCard:
                return (DrawOneCard(m, fx), 0.12f);

            case ActionType.GainEnergy:
                fx.Add(new EnergyPulseFx());
                fx.Add(new TextFx(EnergyPos + new Vector2(0, -50), $"+{a.Amount} Energy", new Color(255, 200, 80, 255), 28));
                return (m with { Player = m.Player with { Energy = m.Player.Energy + a.Amount } }, 0.15f);

            case ActionType.LoseHp:
                fx.Add(new PlayerHurtFx(a.Amount));
                return (m with { Player = m.Player with { Hp = Math.Max(0, m.Player.Hp - a.Amount) } }, 0.2f);

            case ActionType.StatusEnemy:
                if (target == null || target.Dead) return (m, 0);
                return (SetFoe(m, target, AddStatus(target, a.Status, a.Amount, fx)), 0.15f);

            case ActionType.StatusAllEnemies:
                foreach (var f in m.Enemies.Where(f => !f.Dead).ToList())
                    m = SetFoe(m, f, AddStatus(f, a.Status, a.Amount, fx));
                return (m, 0.3f);

            case ActionType.StatusPlayer:
                var p = m.Player;
                p = a.Status switch
                {
                    StatusKind.Strength => p with { Strength = p.Strength + a.Amount },
                    StatusKind.Weak => p with { Weak = p.Weak + a.Amount },
                    _ => p with { Vulnerable = p.Vulnerable + a.Amount },
                };
                fx.Add(new TextFx(PlayerHome + new Vector2(0, -110), $"+{a.Amount} {a.Status}", StatusColor(a.Status), 28));
                return (m with { Player = p }, 0.2f);

            case ActionType.Say:
                if (source == null || source.Dead) return (m, 0);
                fx.Add(new TextFx(source.Body.Home + new Vector2(0, -100), a.Text ?? "", new Color(255, 120, 100, 255), 30));
                return (m, 0.4f);
        }
        return (m, 0);
    }

    static Model SetFoe(Model m, Foe old, Foe updated) =>
        m with { Enemies = m.Enemies.SetItem(m.Enemies.FindIndex(f => f.Body == old.Body), updated) };

    static Foe AddStatus(Foe f, StatusKind status, int amount, List<Fx> fx)
    {
        fx.Add(new IntentPopFx(f.Body, 0.6f));
        fx.Add(new TextFx(f.Body.Home + new Vector2(0, -110), $"+{amount} {status}", StatusColor(status), 28));
        return status switch
        {
            StatusKind.Strength => f with { Strength = f.Strength + amount },
            StatusKind.Weak => f with { Weak = f.Weak + amount },
            _ => f with { Vulnerable = f.Vulnerable + amount },
        };
    }

    static int PlayerDamage(Player p, int baseDamage, Foe target)
    {
        float d = baseDamage + p.Strength;
        if (p.Weak > 0) d *= 0.75f;
        if (target.Vulnerable > 0) d *= 1.5f;
        return Math.Max(0, (int)d);
    }

    static int EnemyDamage(Player p, Foe source, int baseDamage)
    {
        float d = baseDamage + source.Strength;
        if (source.Weak > 0) d *= 0.75f;
        if (p.Vulnerable > 0) d *= 1.5f;
        return Math.Max(0, (int)d);
    }

    static Model HitEnemy(Model m, Foe f, int baseDamage, List<Fx> fx)
    {
        f = m.Enemies.First(x => x.Body == f.Body);   // its latest state
        int damage = PlayerDamage(m.Player, baseDamage, f);
        int blocked = Math.Min(f.Block, damage);
        int hpLoss = damage - blocked;
        int hp = Math.Max(0, f.Hp - hpLoss);
        fx.Add(new EnemyHitFx(f.Body, hpLoss));
        return SetFoe(m, f, f with { Block = f.Block - blocked, Hp = hp, Dead = hp <= 0 });
    }

    static Model HitPlayer(Model m, Foe source, int baseDamage, List<Fx> fx)
    {
        int damage = EnemyDamage(m.Player, source, baseDamage);
        int blocked = Math.Min(m.Player.Block, damage);
        int hpLoss = damage - blocked;
        fx.Add(new PlayerHitFx(hpLoss));
        return m with { Player = m.Player with { Block = m.Player.Block - blocked, Hp = Math.Max(0, m.Player.Hp - hpLoss) } };
    }

    // =====================================================================
    // SHELL : the impure part. Holds the model, turns input into messages,
    // applies the effects to the view-only variables.
    // =====================================================================

    static Model model = null!;

    // ---- View-only state (animations) -------------------------------------
    static readonly List<Card> flyingCards = new();
    static readonly List<FloatingText> floatingTexts = new();
    static float playerDisplayHp, playerFlash, playerHitShake, playerLungeT;
    static float screenShake;
    static string bannerText = "";
    static float bannerTimer;
    static float energyPulse, drawPilePulse, discardPilePulse;
    static float clock;

    // ---- Input of this frame --------------------------------------------
    static Vector2 mouse;
    static int hoveredCard = -1;
    static int hoveredEnemy = -1;
    static bool endTurnHovered;

    public static void Init()
    {
        Game.Actions.Clear();
        flyingCards.Clear();
        floatingTexts.Clear();
        screenShake = 0;
        bannerTimer = 0;
        clock = 0;
        var fx = new List<Fx>();
        model = StartCombat(NewModel(Game.Rng.Next()), fx);
        playerDisplayHp = model.Player.Hp;
        Apply(fx);
    }

    public static void Update(float dt)
    {
        clock += dt;
        mouse = Raylib.GetMousePosition();
        bool choosing = model.Phase is Choosing;
        bool targeting = model.Phase is Targeting;
        hoveredCard = choosing ? HandCardAt(mouse, model.Hand.Count) : -1;
        SyncBodies();
        var hovered = targeting ? EnemyAt(mouse, model.Enemies.Select(f => f.Body).ToList()) : null;
        hoveredEnemy = hovered == null ? -1 : model.Enemies.FindIndex(f => f.Body == hovered);
        endTurnHovered = choosing && Raylib.CheckCollisionPointRec(mouse, EndTurnButton);

        // Input -> messages
        var messages = new List<Msg>();
        if (Raylib.IsMouseButtonPressed(MouseButton.Left))
        {
            if (hoveredCard >= 0) messages.Add(new CardClicked(hoveredCard));
            else if (hoveredEnemy >= 0) messages.Add(new EnemyClicked(hoveredEnemy));
            else if (endTurnHovered) messages.Add(new EndTurnPressed());
            else messages.Add(new Clicked());
        }
        if (Raylib.IsKeyPressed(KeyboardKey.E)) messages.Add(new EndTurnPressed());
        if (Raylib.IsMouseButtonPressed(MouseButton.Right) || Raylib.IsKeyPressed(KeyboardKey.Escape))
            messages.Add(new CancelPressed());
        if (Raylib.IsKeyPressed(KeyboardKey.Z)) messages.Add(new UndoPressed());
        messages.Add(new Tick(dt));

        // The whole game logic: fold the messages into the model.
        foreach (var msg in messages)
        {
            var (next, fx) = Update(model, msg);
            model = next;
            Apply(fx);
        }

        SyncBodies();
        UpdateVisuals(dt);
    }

    /// <summary>Applies the effects asked by Update to the view-only variables.</summary>
    static void Apply(List<Fx> effects)
    {
        foreach (var e in effects)
        {
            switch (e)
            {
                case TextFx t:
                    AddText(t.Pos, t.Text, t.Color, t.Size);
                    break;
                case BannerFx b:
                    bannerText = b.Text;
                    bannerTimer = BannerDuration;
                    break;
                case EnemyHitFx h:
                    h.Body.Flash = 1;
                    h.Body.HitShake = 1;
                    playerLungeT = 0.001f;
                    screenShake = Math.Max(screenShake, 4 + h.HpLoss * 0.4f);
                    var at = h.Body.Home + new Vector2(Game.Rng.Next(-30, 31), -70);
                    if (h.HpLoss > 0)
                        AddText(at, h.HpLoss.ToString(), new Color(255, 90, 70, 255), 44 + Math.Min(h.HpLoss, 20));
                    else
                        AddText(at, "Blocked", new Color(150, 190, 255, 255), 30);
                    break;
                case PlayerHitFx p:
                    playerFlash = 1;
                    playerHitShake = 1;
                    screenShake = Math.Max(screenShake, 6 + p.HpLoss * 0.6f);
                    var pat = PlayerHome + new Vector2(Game.Rng.Next(-30, 31), -70);
                    if (p.HpLoss > 0)
                        AddText(pat, p.HpLoss.ToString(), new Color(255, 70, 70, 255), 44 + Math.Min(p.HpLoss, 20));
                    else
                        AddText(pat, "Blocked", new Color(150, 190, 255, 255), 30);
                    break;
                case PlayerHurtFx hurt:
                    playerFlash = 1;
                    playerHitShake = 0.6f;
                    AddText(PlayerHome + new Vector2(0, -90), $"-{hurt.Amount}", new Color(255, 80, 80, 255), 40);
                    break;
                case LungeFx l:
                    l.Body.LungeT = 0.001f;
                    break;
                case IntentPopFx ip:
                    ip.Body.IntentPop = ip.Amount;
                    break;
                case CardDrawnFx cd:
                    flyingCards.Remove(cd.Card);
                    cd.Card.Pos = DrawPilePos;
                    cd.Card.Scale = 0.3f;
                    cd.Card.Rot = -30;
                    cd.Card.Shake = 0;
                    drawPilePulse = 1;
                    break;
                case CardDiscardedFx dc:
                    flyingCards.Add(dc.Card);
                    break;
                case CardRefusedFx r:
                    r.Card.Shake = 1;
                    AddText(r.Card.Pos - new Vector2(0, 150), "Not enough energy", new Color(255, 200, 80, 255), 26);
                    break;
                case ShuffledFx:
                    flyingCards.Clear();
                    drawPilePulse = 1;
                    AddText(DrawPilePos - new Vector2(-20, 80), "Shuffle!", new Color(180, 220, 255, 255), 26);
                    break;
                case EnergyPulseFx:
                    energyPulse = 1;
                    break;
                case UndoneFx:
                    flyingCards.RemoveAll(c => !model.DiscardPile.Contains(c));
                    AddText(new Vector2(640, 440), "Undo", new Color(200, 200, 255, 255), 34);
                    break;
            }
        }
    }

    /// <summary>The enemy bodies show the model: copy it into them.</summary>
    static void SyncBodies()
    {
        foreach (var f in model.Enemies)
        {
            Load(f);
            if (!f.Dead)
                f.Body.DeathT = 0;   // back from the dead after an undo
        }
    }

    // =====================================================================
    // VIEW : draws the model (plus the view-only animation variables)
    // =====================================================================

    public static void Draw()
    {
        var m = model;
        var p = m.Player;
        var targeting = m.Phase as Targeting;
        var playing = m.Phase as Playing;
        bool choosing = m.Phase is Choosing;

        BeginWorld(screenShake);
        DrawBackground();
        DrawPlayer(p.Hp, p.MaxHp, playerDisplayHp, p.Block, p.Strength, p.Weak, p.Vulnerable,
                   playerFlash, playerHitShake, playerLungeT);
        for (int i = 0; i < m.Enemies.Count; i++)
        {
            var f = m.Enemies[i];
            DrawEnemy(f.Body, i, targeting != null && hoveredEnemy == i, EnemyDamage(p, f, f.IntentValue));
        }
        DrawPiles(m.DrawPile.Count, m.DiscardPile.Count - flyingCards.Count, drawPilePulse, discardPilePulse);
        DrawEnergy(p.Energy, p.MaxEnergy, energyPulse);
        DrawEndTurnButton(choosing, endTurnHovered, choosing && m.Hand.All(c => c.Cost > p.Energy));
        DrawHand(m.Hand.ToList(), RaisedCard(), flyingCards, c => choosing && c.Cost <= p.Energy, p.Energy);
        if (playing != null)
            DrawCard(playing.Card, 1, true, p.Energy);
        if (targeting != null)
            DrawTargetingArrow(targeting.Card.Pos - new Vector2(0, CardH * HoverScale / 2), mouse, hoveredEnemy >= 0);
        foreach (var t in floatingTexts)
            DrawFloatingText(t);
        DrawTopInfo(m.Combat, m.Turn, m.Deck.Count, targeting != null);
        string phase = m.Phase is Resolving r ? $"Resolving > {r.Then.GetType().Name}" : m.Phase.GetType().Name;
        string undo = choosing && !m.History.IsEmpty ? $"   (Z: undo, {Count(m.History)})" : "";
        DrawTextLeft($"Model: {phase}, seed {m.Seed & 0xFFFF:X4}{undo}", new Vector2(16, 38), 16, new Color(170, 160, 190, 255));
        EndWorld();

        BeginScreen();
        DrawBanner(bannerText, bannerTimer > 0 ? 1 - bannerTimer / BannerDuration : 0);
        if (m.Phase is Over o)
            DrawEndScreen(o.Win, o.T);
        DrawFade(m.Phase switch
        {
            FadingIn f => 1 - Math.Clamp(f.T / FadeDuration, 0, 1),
            FadingOut f => Math.Clamp(f.T / FadeDuration, 0, 1),
            _ => 0,
        });
        EndScreen();
    }

    static int Count(ImmutableStack<Model> stack)
    {
        int n = 0;
        foreach (var _ in stack) n++;
        return n;
    }

    static int RaisedCard() => model.Phase switch
    {
        Choosing => hoveredCard,
        Targeting t => model.Hand.IndexOf(t.Card),
        _ => -1,
    };

    static void UpdateVisuals(float dt)
    {
        AnimateHand(model.Hand.ToList(), RaisedCard(), dt);

        if (model.Phase is Playing playing)
        {
            var c = playing.Card;
            c.Pos = Damp(c.Pos, PlayPos, 18, dt);
            c.Rot = Damp(c.Rot, 0, 18, dt);
            c.Scale = Damp(c.Scale, 1.35f, 18, dt);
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

        foreach (var f in model.Enemies)
        {
            var e = f.Body;
            e.DisplayHp = Damp(e.DisplayHp, e.Hp, 6, dt);
            e.Flash = Math.Max(0, e.Flash - dt * 5);
            e.HitShake = Math.Max(0, e.HitShake - dt * 3);
            e.IntentPop = Math.Max(0, e.IntentPop - dt * 3);
            if (e.SpawnDelay > 0) e.SpawnDelay -= dt;
            else e.SpawnT = Math.Min(1, e.SpawnT + dt * 2.5f);
            if (e.LungeT > 0) { e.LungeT += dt * 2.2f; if (e.LungeT >= 1) e.LungeT = 0; }
            if (e.Dead) e.DeathT = Math.Min(1, e.DeathT + dt * 1.5f);
        }

        playerDisplayHp = Damp(playerDisplayHp, model.Player.Hp, 6, dt);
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
}
