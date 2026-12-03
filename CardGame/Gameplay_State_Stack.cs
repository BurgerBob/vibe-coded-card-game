using System.Numerics;
using Raylib_cs;

namespace CardGame
{
    /// <summary>
    /// StateStack implementation of SPEC.md: a pushdown automaton.
    ///
    /// Every step of the combat is a state object with its own data and
    /// Enter / Resume / Update / Exit. The states live on a stack and only
    /// the top one runs. A state that needs something done first pushes it
    /// on top of itself and gets Resume() when it is popped again: the
    /// combat pushes a player turn, the turn pushes "choose a card", the
    /// choice pushes "targeting" or "play card", the card pushes its effect
    /// states, each effect pops itself after its pause.
    /// The stack reads like a call stack of the combat, shown on the debug line.
    /// </summary>
    public static class GameplayStateStack
    {
        public static void Init()
        {
            StateStack.World.Reset();
            StateStack.Machine.Start(new StateStack.RunState());
        }

        public static void Update(float dt)
        {
            StateStack.World.BeginFrame();
            StateStack.Machine.Update(dt);
            StateStack.World.Animate(dt);
        }

        public static void Draw() => StateStack.Screen.Draw();
    }
}

namespace CardGame.StateStack
{
    // =====================================================================
    // The pushdown automaton
    // =====================================================================

    /// <summary>
    /// One state of the stack. Enter runs when the state first reaches the
    /// top (states pushed as a sequence wait below, not entered yet). Resume
    /// runs when it is the top again after the states pushed over it popped.
    /// Update runs every frame while it is the top. Exit runs when it pops.
    /// </summary>
    public abstract class State
    {
        internal bool Entered, Covered;

        /// <summary>For the debug line.</summary>
        public virtual string Name => GetType().Name;

        public virtual void Enter() { }
        public virtual void Resume() { }
        public virtual void Update(float dt) { }
        public virtual void Exit() { }

        /// <summary>Drawn after the hand and played card (every state on the stack, bottom to top).</summary>
        public virtual void DrawOverHud() { }
        /// <summary>Drawn on top of everything, banner included.</summary>
        public virtual void DrawOverScreen() { }
    }

    /// <summary>The stack. Push / Pop / Replace change it at once; Settle then
    /// enters or resumes whatever ended up on top, until nothing changes.</summary>
    public static class Machine
    {
        static readonly List<State> stack = new();

        public static State Top => stack[^1];
        public static IReadOnlyList<State> States => stack;

        public static void Start(State root)
        {
            stack.Clear();
            Push(root);
            Settle();
        }

        public static void Push(State s)
        {
            if (stack.Count > 0) Top.Covered = true;
            stack.Add(s);
        }

        /// <summary>Pushes steps so that they run in the given order (the first ends up on top).</summary>
        public static void PushSequence(IEnumerable<State> steps)
        {
            foreach (var s in steps.Reverse())
                Push(s);
        }

        public static void Pop()
        {
            var s = Top;
            stack.RemoveAt(stack.Count - 1);
            if (s.Entered) s.Exit();
        }

        public static void Replace(State s)
        {
            Pop();
            Push(s);
        }

        /// <summary>Pops everything above the first state of type T (the combat ends: drop the rest).</summary>
        public static void PopUntil<T>() where T : State
        {
            while (Top is not T) Pop();
        }

        public static void Update(float dt)
        {
            Settle();
            Top.Update(dt);
            Settle();
        }

        static void Settle()
        {
            for (int guard = 0; guard < 10000; guard++)
            {
                var top = Top;
                if (!top.Entered) { top.Entered = true; top.Covered = false; top.Enter(); }
                else if (top.Covered) { top.Covered = false; top.Resume(); }
                else return;
            }
            throw new InvalidOperationException("The state stack never settles.");
        }

        public static string Describe()
        {
            var active = stack.Where(s => s.Entered).Select(s => s.Name);
            int queued = stack.Count(s => !s.Entered);
            return "Stack: " + string.Join(" > ", active) + (queued > 0 ? $"   [{queued} queued]" : "");
        }
    }

    // =====================================================================
    // Run, combat and turns
    // =====================================================================

    /// <summary>Bottom of the stack: a run. Pushes combats while the player wins.</summary>
    public sealed class RunState : State
    {
        public override string Name => "Run";

        public override void Enter()
        {
            World.NewRun();
            Machine.Push(new CombatState());
        }

        // A combat popped: next combat after a victory, new run after a defeat.
        public override void Resume()
        {
            if (World.Player.Hp <= 0) Machine.Replace(new RunState());
            else Machine.Push(new CombatState());
        }
    }

    /// <summary>One combat: intro, then player and enemy turns pushed in turn, then the end screen.</summary>
    public sealed class CombatState : State
    {
        bool playerNext = true, endShown;

        public override string Name => $"Combat {World.CombatNumber}";

        public override void Enter()
        {
            World.NewCombat();
            Machine.Push(new CombatIntro());
        }

        // Back on top: an intro, a turn or the end screen just popped, or the
        // stack was unwound down to here because the combat ended.
        public override void Resume()
        {
            if (endShown) { Machine.Pop(); return; }
            if (World.Outcome != Outcome.None)
            {
                endShown = true;
                Machine.Push(new EndScreen(World.Outcome == Outcome.Victory));
                return;
            }
            Machine.Push(playerNext ? new PlayerTurn() : new EnemyTurn());
            playerNext = !playerNext;
        }
    }

    /// <summary>Fade in, "Combat N" banner, enemies drop in one after the other.</summary>
    public sealed class CombatIntro : State
    {
        const float FadeTime = 0.5f, BannerTime = 1.3f;
        float t;
        bool bannerShown;

        public override void Update(float dt)
        {
            t += dt;
            for (int i = 0; i < World.Foes.Count; i++)
                World.Foes[i].SpawnT = Math.Clamp((t - 0.15f - 0.2f * i) / 0.35f, 0, 1);
            if (!bannerShown && t >= FadeTime)
            {
                bannerShown = true;
                World.ShowBanner($"Combat {World.CombatNumber}", BannerTime);
            }
            if (t >= FadeTime + BannerTime) Machine.Pop();
        }

        public override void Exit()
        {
            foreach (var f in World.Foes) f.SpawnT = 1;
        }

        public override void DrawOverScreen() => Visuals.DrawFade(1 - t / FadeTime);
    }

    /// <summary>A player turn: pushes its steps as a sequence, pops when they are all done.</summary>
    public sealed class PlayerTurn : State
    {
        public override string Name => $"PlayerTurn {World.TurnNumber}";

        public override void Enter()
        {
            World.TurnNumber++;
            World.Player.Block = 0;
            World.Player.Energy = World.Player.MaxEnergy;
            World.EnergyPulse = 1;
            World.ShowBanner("Your Turn", 1.1f);

            var steps = new List<State> { new Wait(0.6f, "Wait(banner)") };
            for (int i = 0; i < Rules.HandSize; i++) steps.Add(new DrawCard());
            steps.Add(new ChooseCard());
            steps.Add(new DiscardHand());
            Machine.PushSequence(steps);
        }

        public override void Resume() => Machine.Pop();
    }

    /// <summary>
    /// Awaits the player's choice. Pushes Targeting or PlayCard over itself
    /// and resumes the choice when they pop; pops itself on End Turn.
    /// Owns the undo snapshots of the turn (bonus): they die with it.
    /// </summary>
    public sealed class ChooseCard : State
    {
        readonly Stack<Snapshot> undo = new();

        public override void Update(float dt)
        {
            World.ChoiceOpen = true;
            int hovered = Visuals.HandCardAt(Input.Mouse, World.Hand.Count);
            World.Hovered = hovered;

            if (Input.KeyPressed(KeyboardKey.Z) && undo.Count > 0)
            {
                undo.Pop().Restore();
                return;
            }
            if (Input.KeyPressed(KeyboardKey.E) || (Input.LeftPressed && World.MouseOnEndTurn))
            {
                Machine.Pop();
                return;
            }
            if (!Input.LeftPressed || hovered < 0) return;

            var card = World.Hand[hovered];
            if (card.Card.Cost > World.Player.Energy)
            {
                card.Shake = 1;
                var (pos, _, _) = Visuals.RaisedLayout(hovered, World.Hand.Count);
                World.Float(pos - new Vector2(0, Visuals.CardH * Visuals.HoverScale / 2 + 24), "Not enough energy", new Color(255, 120, 110, 255), 26);
            }
            else if (card.Card.Target == CardTarget.Enemy)
                Machine.Push(new Targeting(this, card));
            else
                Play(card, null);
        }

        /// <summary>Plays a card over this state (called by Targeting once it popped itself).</summary>
        public void Play(HandCard card, Foe? target)
        {
            undo.Push(Snapshot.Take());
            Machine.Push(new PlayCard(card, target));
        }
    }

    /// <summary>Pushed over ChooseCard: aims a card at an enemy. Popping it cancels.</summary>
    public sealed class Targeting : State
    {
        readonly ChooseCard owner;
        readonly HandCard card;

        public Targeting(ChooseCard owner, HandCard card) { this.owner = owner; this.card = card; }

        public override string Name => $"Targeting({card.Card.Name})";

        public override void Update(float dt)
        {
            World.Raised = World.Hand.IndexOf(card);
            World.Targeting = true;
            var foe = World.FoeAt(Input.Mouse);
            World.Aimed = foe;

            if (Input.RightPressed || Input.KeyPressed(KeyboardKey.Escape))
            {
                Machine.Pop();
                return;
            }
            if (Input.LeftPressed)
            {
                Machine.Pop();
                if (foe != null) owner.Play(card, foe);
            }
        }

        public override void DrawOverHud()
        {
            int i = World.Hand.IndexOf(card);
            if (i < 0) return;
            var (pos, _, scale) = Visuals.RaisedLayout(i, World.Hand.Count);
            var start = pos - new Vector2(0, Visuals.CardH * scale / 2);
            Visuals.DrawTargetingArrow(start, Input.Mouse, World.FoeAt(Input.Mouse) != null);
        }
    }

    /// <summary>Pays, shows the card in the middle, pushes its effect states,
    /// then sends it to the discard pile (in Exit, so also when the combat ends mid-card).</summary>
    public sealed class PlayCard : State
    {
        readonly HandCard card;
        readonly Foe? target;

        public PlayCard(HandCard card, Foe? target) { this.card = card; this.target = target; }

        public override string Name => target == null ? $"PlayCard({card.Card.Name})" : $"PlayCard({card.Card.Name} -> {target.Kind.Name})";

        public override void Enter()
        {
            World.Player.Energy -= card.Card.Cost;
            World.EnergyPulse = 1;
            World.Hand.Remove(card);
            World.Playing = card;
            var steps = new List<State> { new Wait(0.22f, "Wait(show card)") };
            steps.AddRange(card.Card.StackEffects(target));
            Machine.PushSequence(steps);
        }

        public override void Resume() => Machine.Pop();

        public override void Exit()
        {
            if (World.Playing != card) return;
            World.Playing = null;
            World.SendToDiscard(card);
        }
    }

    /// <summary>End of the player turn: statuses tick, the hand is discarded rightmost first.</summary>
    public sealed class DiscardHand : State
    {
        float t;

        public override void Enter()
        {
            World.Player.Weak = Math.Max(0, World.Player.Weak - 1);
            World.Player.Vulnerable = Math.Max(0, World.Player.Vulnerable - 1);
        }

        public override void Update(float dt)
        {
            t -= dt;
            if (t > 0) return;
            if (World.Hand.Count == 0) { Machine.Pop(); return; }
            var last = World.Hand[^1];
            World.Hand.RemoveAt(World.Hand.Count - 1);
            World.SendToDiscard(last);
            t = 0.06f;
        }
    }

    /// <summary>The enemy turn: a sequence of each enemy acting, then the end-of-turn bookkeeping.</summary>
    public sealed class EnemyTurn : State
    {
        public override void Enter()
        {
            World.ShowBanner("Enemy Turn", 1.1f);
            foreach (var f in World.Foes) f.Block = 0;

            var steps = new List<State> { new Wait(0.9f, "Wait(banner)") };
            steps.AddRange(World.Foes.Select(f => new EnemyActs(f)));
            steps.Add(new EnemyTurnEnd());
            steps.Add(new Wait(0.4f, "Wait(next turn)"));
            Machine.PushSequence(steps);
        }

        public override void Resume() => Machine.Pop();
    }

    /// <summary>One enemy lunges, then pushes the effect states of its intent.</summary>
    public sealed class EnemyActs : State
    {
        readonly Foe foe;

        public EnemyActs(Foe foe) { this.foe = foe; }

        public override string Name => $"EnemyActs({foe.Kind.Name} {foe.Intent.Kind})";

        public override void Enter()
        {
            if (foe.Dead) { Machine.Pop(); return; }
            foe.StartLunge();
            var steps = new List<State> { new Wait(0.2f, "Wait(lunge)") };
            steps.AddRange(foe.Kind.StackIntent(foe, foe.Intent));
            Machine.PushSequence(steps);
        }

        public override void Resume() => Machine.Pop();
    }

    /// <summary>Statuses tick, turn counters go up, next intents are picked.</summary>
    public sealed class EnemyTurnEnd : State
    {
        public override void Enter()
        {
            foreach (var f in World.Foes.Where(f => !f.Dead))
            {
                f.Weak = Math.Max(0, f.Weak - 1);
                f.Vulnerable = Math.Max(0, f.Vulnerable - 1);
                f.Turn++;
                f.Intent = f.Kind.NextIntent(f.Turn, World.Rng);
                f.IntentPop = 1;
            }
            Machine.Pop();
        }
    }

    /// <summary>VICTORY / DEFEAT, then a click fades out and pops back to the combat.</summary>
    public sealed class EndScreen : State
    {
        readonly bool win;
        float t, fade = -1;

        public EndScreen(bool win) { this.win = win; }

        public override string Name => win ? "EndScreen(victory)" : "EndScreen(defeat)";

        public override void Update(float dt)
        {
            t += dt;
            if (fade >= 0)
            {
                fade += dt / 0.5f;
                if (fade >= 1) Machine.Pop();
            }
            else if (t >= 1 && Input.LeftPressed)
                fade = 0;
        }

        public override void DrawOverScreen()
        {
            Visuals.DrawEndScreen(win, t);
            Visuals.DrawFade(fade);
        }
    }

    /// <summary>Waits a while, then pops.</summary>
    public sealed class Wait : State
    {
        readonly float duration;
        readonly string name;
        float t;

        public Wait(float duration, string name = "Wait") { this.duration = duration; this.name = name; }

        public override string Name => name;

        public override void Update(float dt)
        {
            t += dt;
            if (t >= duration) Machine.Pop();
        }
    }

    // =====================================================================
    // Effect states: what cards and intents push (SPEC.md section 4)
    // =====================================================================

    /// <summary>
    /// An effect applies itself on Enter, then stays on top for its pause and
    /// pops. A skipped effect pops at once. If the combat is over after it,
    /// the stack is unwound down to the combat, dropping every pending step.
    /// </summary>
    public abstract class Effect : State
    {
        readonly float pause;
        float t;

        /// <summary>States the effect triggered (thorns...): they replace it once its pause is over.</summary>
        readonly List<State> reactions = new();

        protected Effect(float pause) { this.pause = pause; }

        /// <summary>Does the effect. False: skipped (dead target or source), no pause.</summary>
        protected abstract bool Apply();

        /// <summary>A player hit on an enemy, queuing the enemy's reaction states (Bramble's thorns).</summary>
        protected void PlayerHits(Foe foe, int damage)
        {
            World.Strike(World.Player, foe, damage);
            reactions.AddRange(foe.Kind.StackOnHit(foe));
        }

        public override void Enter()
        {
            bool done = Apply();
            if (World.Outcome != Outcome.None) Machine.PopUntil<CombatState>();
            else if (!done) Machine.Pop();
        }

        public override void Update(float dt)
        {
            t += dt;
            if (t < pause) return;
            Machine.Pop();
            Machine.PushSequence(reactions); // they run before the next effect of the card
        }
    }

    // ---- Player effects (cards) ----

    public sealed class HitEnemy : Effect
    {
        readonly Foe target;
        readonly int damage;
        public HitEnemy(Foe target, int damage) : base(0.25f) { this.target = target; this.damage = damage; }
        public override string Name => $"HitEnemy({damage} -> {target.Kind.Name})";

        protected override bool Apply()
        {
            if (target.Dead) return false;
            PlayerHits(target, damage);
            return true;
        }
    }

    public sealed class HitAllEnemies : Effect
    {
        readonly int damage;
        public HitAllEnemies(int damage) : base(0.3f) { this.damage = damage; }
        public override string Name => $"HitAllEnemies({damage})";

        protected override bool Apply()
        {
            var living = World.Foes.Where(f => !f.Dead).ToList();
            foreach (var f in living) PlayerHits(f, damage);
            return living.Count > 0;
        }
    }

    public sealed class HitRandomEnemy : Effect
    {
        readonly int damage;
        public HitRandomEnemy(int damage) : base(0.2f) { this.damage = damage; }
        public override string Name => $"HitRandomEnemy({damage})";

        protected override bool Apply()
        {
            var living = World.Foes.Where(f => !f.Dead).ToList();
            if (living.Count == 0) return false;
            PlayerHits(living[World.Rng.Next(living.Count)], damage);
            return true;
        }
    }

    public sealed class GainBlock : Effect
    {
        readonly int amount;
        public GainBlock(int amount) : base(0.15f) { this.amount = amount; }
        public override string Name => $"GainBlock({amount})";

        protected override bool Apply()
        {
            World.AddBlock(World.Player, amount);
            return true;
        }
    }

    public sealed class DrawCard : Effect
    {
        public DrawCard() : base(0.12f) { }

        protected override bool Apply()
        {
            World.DrawOne();
            return true;
        }
    }

    public sealed class GainEnergy : Effect
    {
        readonly int amount;
        public GainEnergy(int amount) : base(0.15f) { this.amount = amount; }
        public override string Name => $"GainEnergy({amount})";

        protected override bool Apply()
        {
            World.Player.Energy += amount;
            World.EnergyPulse = 1;
            World.Float(Visuals.EnergyPos - new Vector2(0, 60), $"+{amount} Energy", new Color(255, 190, 80, 255));
            return true;
        }
    }

    public sealed class LoseHp : Effect
    {
        readonly int amount;
        public LoseHp(int amount) : base(0.2f) { this.amount = amount; }
        public override string Name => $"LoseHp({amount})";

        protected override bool Apply()
        {
            var p = World.Player;
            int lost = Math.Min(p.Hp, amount);
            p.Hp -= lost;
            p.Flash = 1;
            World.Float(p.TextPos, $"-{lost}", new Color(255, 80, 80, 255), 34);
            return true;
        }
    }

    /// <summary>The player gains a status (Warm Up: Strength).</summary>
    public sealed class GainStatus : Effect
    {
        readonly StatusKind kind;
        readonly int amount;
        public GainStatus(StatusKind kind, int amount) : base(0.15f) { this.kind = kind; this.amount = amount; }
        public override string Name => $"GainStatus({amount} {kind})";

        protected override bool Apply()
        {
            World.AddStatus(World.Player, kind, amount);
            return true;
        }
    }

    /// <summary>A card applies a status to its target.</summary>
    public sealed class DebuffEnemy : Effect
    {
        readonly Foe target;
        readonly StatusKind kind;
        readonly int amount;
        public DebuffEnemy(Foe target, StatusKind kind, int amount) : base(0.15f) { this.target = target; this.kind = kind; this.amount = amount; }
        public override string Name => $"DebuffEnemy({amount} {kind} -> {target.Kind.Name})";

        protected override bool Apply()
        {
            if (target.Dead) return false;
            World.AddStatus(target, kind, amount);
            return true;
        }
    }

    // ---- Enemy effects (intents) ----

    public sealed class HitPlayer : Effect
    {
        readonly Foe source;
        readonly int damage;
        public HitPlayer(Foe source, int damage) : base(0.3f) { this.source = source; this.damage = damage; }
        public override string Name => $"HitPlayer({source.Kind.Name}, {damage})";

        protected override bool Apply()
        {
            if (source.Dead) return false;
            World.Strike(source, World.Player, damage);
            return true;
        }
    }

    public sealed class DebuffPlayer : Effect
    {
        readonly Foe source;
        readonly StatusKind kind;
        readonly int amount;
        public DebuffPlayer(Foe source, StatusKind kind, int amount) : base(0.15f) { this.source = source; this.kind = kind; this.amount = amount; }
        public override string Name => $"DebuffPlayer({source.Kind.Name}, {amount} {kind})";

        protected override bool Apply()
        {
            if (source.Dead) return false;
            World.AddStatus(World.Player, kind, amount);
            return true;
        }
    }

    public sealed class EnemyBlock : Effect
    {
        readonly Foe source;
        readonly int amount;
        public EnemyBlock(Foe source, int amount) : base(0.25f) { this.source = source; this.amount = amount; }
        public override string Name => $"EnemyBlock({source.Kind.Name}, {amount})";

        protected override bool Apply()
        {
            if (source.Dead) return false;
            World.AddBlock(source, amount);
            return true;
        }
    }

    /// <summary>Every living enemy gains Strength.</summary>
    public sealed class BuffEnemies : Effect
    {
        readonly Foe source;
        readonly int amount;
        public BuffEnemies(Foe source, int amount) : base(0.3f) { this.source = source; this.amount = amount; }
        public override string Name => $"BuffEnemies({source.Kind.Name}, {amount})";

        protected override bool Apply()
        {
            if (source.Dead) return false;
            foreach (var f in World.Foes.Where(f => !f.Dead)) World.AddStatus(f, StatusKind.Strength, amount);
            return true;
        }
    }

    public sealed class Shout : Effect
    {
        readonly Foe source;
        readonly string text;
        public Shout(Foe source, string text) : base(0.4f) { this.source = source; this.text = text; }
        public override string Name => $"Shout({source.Kind.Name})";

        protected override bool Apply()
        {
            if (source.Dead) return false;
            World.Float(source.TextPos, text, new Color(255, 210, 90, 255), 30);
            return true;
        }
    }

    /// <summary>A reaction (Bramble): the player takes a fixed hit, Block absorbs it, no status changes it.
    /// Not skipped when the source is dead: the hit that kills a Bramble still pricks.</summary>
    public sealed class ThornsHit : Effect
    {
        readonly Foe source;
        readonly int damage;
        public ThornsHit(Foe source, int damage) : base(0.2f) { this.source = source; this.damage = damage; }
        public override string Name => $"ThornsHit({source.Kind.Name}, {damage})";

        protected override bool Apply()
        {
            World.Land(World.Player, damage);
            World.Float(World.Player.TextPos - new Vector2(0, 40), "Thorns", new Color(150, 220, 110, 255));
            return true;
        }
    }

    // ---- A choice inside a card ----

    /// <summary>
    /// Pushed by a card among its effects (Fling): waits on top of PlayCard
    /// for a click on a hand card, with no cancel. Then it replaces itself
    /// with the states the card builds from the chosen card, so the rest of
    /// the card's effects depend on the choice.
    /// </summary>
    public sealed class ChooseDiscard : State
    {
        readonly Func<Card?, IEnumerable<State>> then;

        public ChooseDiscard(Func<Card?, IEnumerable<State>> then) { this.then = then; }

        public override void Enter()
        {
            if (World.Hand.Count > 0) return;
            Machine.Pop(); // nothing to choose
            Machine.PushSequence(then(null));
        }

        public override void Update(float dt)
        {
            World.Discarding = true;
            int i = Visuals.HandCardAt(Input.Mouse, World.Hand.Count);
            World.Hovered = i;
            if (!Input.LeftPressed || i < 0) return;

            var chosen = World.Hand[i];
            World.Hand.RemoveAt(i);
            World.SendToDiscard(chosen);
            Machine.Pop();
            Machine.PushSequence(then(chosen.Card).Prepend(new Wait(0.15f, "Wait(discard)")));
        }

        public override void DrawOverHud() =>
            Visuals.DrawText("Choose a card to discard", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
    }

    // =====================================================================
    // The world: combat data shared by the states, and its animations
    // =====================================================================

    public enum Outcome { None, Victory, Defeat }

    /// <summary>Someone who fights: the player or an enemy.</summary>
    public abstract class Fighter
    {
        public int Hp, MaxHp, Block, Strength, Weak, Vulnerable;
        public float DisplayHp, Flash, HitShake, LungeT;
        public abstract Vector2 TextPos { get; }
        public void StartLunge() => LungeT = 0.001f;
    }

    public sealed class Player : Fighter
    {
        public int Energy, MaxEnergy = Rules.MaxEnergy;
        public override Vector2 TextPos => Visuals.PlayerHome - new Vector2(0, 110);
    }

    public sealed class Foe : Fighter
    {
        public readonly Enemy Kind;
        public readonly int Index;
        public readonly Vector2 Home;
        public int Turn;
        public Intent Intent;
        public float IntentPop, SpawnT, DeathT;

        public Foe(Enemy kind, int index, Vector2 home) { Kind = kind; Index = index; Home = home; }

        public bool Dead => Hp <= 0;
        public override Vector2 TextPos => Home - new Vector2(0, 70);
    }

    /// <summary>A card in the hand, or being played, with where it is drawn.</summary>
    public sealed class HandCard
    {
        public readonly Card Card;
        public Vector2 Pos;
        public float Rot, Scale, Shake;
        public HandCard(Card card, Vector2 pos, float scale) { Card = card; Pos = pos; Scale = scale; }
    }

    sealed class Flyer
    {
        public required Card Card;
        public Vector2 From;
        public float FromRot, FromScale, T;
    }

    sealed class FloatingText
    {
        public Vector2 Pos;
        public required string Text;
        public Color Color;
        public float Size, Age;
    }

    public static class World
    {
        public static Random Rng = new();
        public static Player Player = new();
        public static readonly List<Foe> Foes = new();
        public static readonly List<Card> Deck = new(), DrawPile = new(), DiscardPile = new();
        public static readonly List<HandCard> Hand = new();
        public static HandCard? Playing;
        public static int CombatNumber, TurnNumber;

        static readonly List<Flyer> flyers = new();
        static readonly List<FloatingText> texts = new();
        public static float ScreenShake, EnergyPulse, DrawPulse, DiscardPulse;
        static string banner = "";
        static float bannerT = -1, bannerLength = 1;

        // Hints the top state sets each frame for the drawing.
        public static bool ChoiceOpen, Targeting, Discarding;
        public static int Hovered = -1, Raised = -1;
        public static Foe? Aimed;

        public static Outcome Outcome =>
            Player.Hp <= 0 ? Outcome.Defeat : Foes.Count > 0 && Foes.All(f => f.Dead) ? Outcome.Victory : Outcome.None;

        public static int DiscardShown => Math.Max(0, DiscardPile.Count - flyers.Count);

        public static bool MouseOnEndTurn
        {
            get
            {
                var r = Visuals.EndTurnButton;
                var m = Input.Mouse;
                return m.X >= r.X && m.X <= r.X + r.Width && m.Y >= r.Y && m.Y <= r.Y + r.Height;
            }
        }

        public static void Reset()
        {
            Rng = new Random();
            Player = new Player();
            Foes.Clear();
            Deck.Clear();
            ClearCombat();
            banner = "";
            bannerT = -1;
        }

        static void ClearCombat()
        {
            DrawPile.Clear();
            DiscardPile.Clear();
            Hand.Clear();
            Playing = null;
            flyers.Clear();
            texts.Clear();
        }

        public static void BeginFrame()
        {
            ChoiceOpen = Targeting = Discarding = false;
            Hovered = Raised = -1;
            Aimed = null;
        }

        // ---- Rules -------------------------------------------------------

        public static void NewRun()
        {
            Player = new Player { Hp = Rules.StartHp, MaxHp = Rules.StartHp, DisplayHp = Rules.StartHp };
            Deck.Clear();
            for (int i = 0; i < Rules.DeckSize; i++)
                Deck.Add(Card.All[Rng.Next(Card.All.Length)]());
            CombatNumber = 0;
        }

        public static void NewCombat()
        {
            CombatNumber++;
            TurnNumber = 0;
            Player.Block = Player.Strength = Player.Weak = Player.Vulnerable = 0;
            Player.MaxEnergy = Rules.MaxEnergy;
            Player.Energy = Player.MaxEnergy;
            ClearCombat();
            DrawPile.AddRange(Deck);
            Shuffle(DrawPile);

            Foes.Clear();
            int count = Rng.Next(2, 4);
            var homes = Visuals.EnemyHomes(count);
            for (int i = 0; i < count; i++)
            {
                var kind = Enemy.All[Rng.Next(Enemy.All.Length)]();
                var f = new Foe(kind, i, homes[i]);
                f.MaxHp = f.Hp = Rng.Next(kind.MinHp, kind.MaxHpRoll + 1);                f.DisplayHp = f.Hp;
                f.Intent = kind.NextIntent(0, Rng);
                Foes.Add(f);
            }
        }

        static void Shuffle(List<Card> cards)
        {
            for (int i = cards.Count - 1; i > 0; i--)
            {
                int j = Rng.Next(i + 1);
                (cards[i], cards[j]) = (cards[j], cards[i]);
            }
        }

        public static void DrawOne()
        {
            if (Hand.Count >= Rules.MaxHand)
            {
                Float(new Vector2(640, 470), "Hand is full", new Color(255, 120, 110, 255));
                return;
            }
            if (DrawPile.Count == 0)
            {
                if (DiscardPile.Count == 0) return;
                DrawPile.AddRange(DiscardPile);
                DiscardPile.Clear();
                Shuffle(DrawPile);
                Float(Visuals.DrawPilePos - new Vector2(0, 80), "Shuffle!", new Color(170, 200, 255, 255));
            }
            var card = DrawPile[^1];
            DrawPile.RemoveAt(DrawPile.Count - 1);
            Hand.Add(new HandCard(card, Visuals.DrawPilePos, 0.4f));
            DrawPulse = 1;
        }

        public static void CancelFlyers() => flyers.Clear();

        public static void SendToDiscard(HandCard c)
        {
            DiscardPile.Add(c.Card);
            flyers.Add(new Flyer { Card = c.Card, From = c.Pos, FromRot = c.Rot, FromScale = c.Scale });
        }

        /// <summary>One hit: damage with Rules.Damage, Block first, then HP, with its feedback.</summary>
        public static void Strike(Fighter attacker, Fighter defender, int baseDamage)
        {
            if (attacker is Player) attacker.StartLunge();
            Land(defender, Rules.Damage(baseDamage, attacker.Strength, attacker.Weak > 0, defender.Vulnerable > 0));
        }

        /// <summary>A hit of exactly this damage (no Strength / Weak / Vulnerable): Block first, then HP, with its feedback.</summary>
        public static void Land(Fighter defender, int damage)
        {
            int absorbed = Math.Min(defender.Block, damage);
            defender.Block -= absorbed;
            int lost = Math.Min(defender.Hp, damage - absorbed);
            defender.Hp -= lost;

            defender.Flash = 1;
            defender.HitShake = 1;
            Float(defender.TextPos, lost > 0 ? lost.ToString() : "Blocked", lost > 0 ? new Color(255, 230, 120, 255) : new Color(150, 190, 255, 255), lost > 0 ? 40 : 30);
            ScreenShake = Math.Max(ScreenShake, lost >= 10 ? 12 : lost > 0 ? 6 : 3);
        }

        public static void AddBlock(Fighter f, int amount)
        {
            f.Block += amount;
            Float(f.TextPos, $"+{amount} Block", new Color(130, 180, 255, 255));
        }

        public static void AddStatus(Fighter f, StatusKind kind, int amount)
        {
            switch (kind)
            {
                case StatusKind.Strength: f.Strength += amount; break;
                case StatusKind.Weak: f.Weak += amount; break;
                case StatusKind.Vulnerable: f.Vulnerable += amount; break;
            }
            Float(f.TextPos, $"+{amount} {kind}", Visuals.StatusColor(kind));
            if (f is Foe foe) foe.IntentPop = Math.Max(foe.IntentPop, 0.5f);
        }

        public static Foe? FoeAt(Vector2 mouse) =>
            Foes.FirstOrDefault(f => !f.Dead && Visuals.EnemyHitTest(mouse, f.Home));

        public static void Float(Vector2 pos, string text, Color color, float size = 28) =>
            texts.Add(new FloatingText { Pos = pos, Text = text, Color = color, Size = size });

        public static void ShowBanner(string text, float length)
        {
            banner = text;
            bannerLength = length;
            bannerT = 0.0001f;
        }

        // ---- Animation (runs every frame, whatever state is on top) ---------

        public static void Animate(float dt)
        {
            ScreenShake = Math.Max(0, ScreenShake - dt * 40);
            EnergyPulse = Math.Max(0, EnergyPulse - dt * 3);
            DrawPulse = Math.Max(0, DrawPulse - dt * 3);
            DiscardPulse = Math.Max(0, DiscardPulse - dt * 3);
            if (bannerT >= 0) { bannerT += dt; if (bannerT >= bannerLength) bannerT = -1; }

            AnimateFighter(Player, dt);
            foreach (var f in Foes)
            {
                AnimateFighter(f, dt);
                f.IntentPop = Math.Max(0, f.IntentPop - dt * 3);
                f.DeathT = f.Dead ? Math.Min(1, f.DeathT + dt / 0.7f) : 0;
            }

            for (int i = 0; i < Hand.Count; i++)
            {
                var c = Hand[i];
                bool up = i == Hovered || i == Raised;
                var (pos, rot) = Visuals.HandLayout(i, Hand.Count);
                float scale = 1;
                if (up) (pos, rot, scale) = Visuals.RaisedLayout(i, Hand.Count);
                MoveCard(c, pos, rot, scale, dt);
            }
            if (Playing != null) MoveCard(Playing, Visuals.PlayPos, 0, 1.3f, dt);

            foreach (var f in flyers) f.T += dt / 0.3f;
            if (flyers.RemoveAll(f => f.T >= 1) > 0) DiscardPulse = 1;

            foreach (var t in texts) t.Age += dt;
            texts.RemoveAll(t => t.Age >= 1.1f);
        }

        static void AnimateFighter(Fighter f, float dt)
        {
            f.DisplayHp = Visuals.Damp(f.DisplayHp, f.Hp, 3, dt);
            f.Flash = Math.Max(0, f.Flash - dt * 5);
            f.HitShake = Math.Max(0, f.HitShake - dt * 4);
            if (f.LungeT > 0) { f.LungeT += dt / 0.35f; if (f.LungeT >= 1) f.LungeT = 0; }
        }

        static void MoveCard(HandCard c, Vector2 pos, float rot, float scale, float dt)
        {
            c.Pos = Visuals.Damp(c.Pos, pos, 16, dt);
            c.Rot = Visuals.Damp(c.Rot, rot, 16, dt);
            c.Scale = Visuals.Damp(c.Scale, scale, 16, dt);
            c.Shake = Math.Max(0, c.Shake - dt * 2.5f);
        }

        // ---- Drawing ------------------------------------------------------

        public static void DrawFlyers()
        {
            foreach (var f in flyers)
            {
                float k = Visuals.EaseIn(f.T);
                var pos = Vector2.Lerp(f.From, Visuals.DiscardPilePos, k);
                Visuals.DrawCard(f.Card, pos, Visuals.Lerp(f.FromRot, 0, k), Visuals.Lerp(f.FromScale, 0.35f, k), 0, 1, false, Player.Energy);
            }
        }

        public static void DrawTexts()
        {
            foreach (var t in texts)
                Visuals.DrawFloatingText(t.Pos - new Vector2(0, t.Age * 45), t.Text, t.Color, t.Size, t.Age);
        }

        public static void DrawBanner()
        {
            if (bannerT >= 0) Visuals.DrawBanner(banner, bannerT / bannerLength);
        }
    }

    // =====================================================================
    // Undo (bonus): a snapshot of the combat, taken before each card
    // =====================================================================

    public sealed class Snapshot
    {
        record FoeData(int Hp, int Block, int Strength, int Weak, int Vulnerable, int Turn, Intent Intent);

        int hp, block, strength, weak, vulnerable, energy, seed;
        List<Card> hand = new(), draw = new(), discard = new();
        List<FoeData> foes = new();

        /// <summary>Also reseeds the game's random generator from a stored seed, so
        /// replaying the card after an undo gives the same random draws.</summary>
        public static Snapshot Take()
        {
            var p = World.Player;
            var s = new Snapshot
            {
                hp = p.Hp, block = p.Block, strength = p.Strength, weak = p.Weak, vulnerable = p.Vulnerable, energy = p.Energy,
                seed = World.Rng.Next(),
                hand = World.Hand.Select(c => c.Card).ToList(),
                draw = World.DrawPile.ToList(),
                discard = World.DiscardPile.ToList(),
                foes = World.Foes.Select(f => new FoeData(f.Hp, f.Block, f.Strength, f.Weak, f.Vulnerable, f.Turn, f.Intent)).ToList(),
            };
            World.Rng = new Random(s.seed);
            return s;
        }

        public void Restore()
        {
            var p = World.Player;
            (p.Hp, p.Block, p.Strength, p.Weak, p.Vulnerable, p.Energy) = (hp, block, strength, weak, vulnerable, energy);
            World.Rng = new Random(seed);
            World.DrawPile.Clear(); World.DrawPile.AddRange(draw);
            World.DiscardPile.Clear(); World.DiscardPile.AddRange(discard);
            // Cards still in hand keep their place; the others fly back from the discard pile.
            var old = World.Hand.ToList();
            World.Hand.Clear();
            foreach (var card in hand)
                World.Hand.Add(old.FirstOrDefault(h => h.Card == card) ?? new HandCard(card, Visuals.DiscardPilePos, 0.4f));
            for (int i = 0; i < foes.Count; i++)
            {
                var f = World.Foes[i];
                var d = foes[i];
                (f.Hp, f.Block, f.Strength, f.Weak, f.Vulnerable, f.Turn, f.Intent) = (d.Hp, d.Block, d.Strength, d.Weak, d.Vulnerable, d.Turn, d.Intent);
            }
            World.CancelFlyers();
            World.Float(p.TextPos, "Undo", new Color(200, 200, 255, 255));
        }
    }

    // =====================================================================
    // Drawing a frame (SPEC.md section 8)
    // =====================================================================

    public static class Screen
    {
        public static void Draw()
        {
            var p = World.Player;
            Visuals.BeginWorld(World.ScreenShake);
            Visuals.DrawBackground();
            Visuals.DrawPlayer(p.Hp, p.MaxHp, p.DisplayHp, p.Block, p.Strength, p.Weak, p.Vulnerable, p.Flash, p.HitShake, p.LungeT);
            foreach (var f in World.Foes)
                Visuals.DrawEnemy(f.Kind, Look(f));
            Visuals.EndWorld();

            Visuals.BeginScreen();
            Visuals.DrawPiles(World.DrawPile.Count, World.DiscardShown, World.DrawPulse, World.DiscardPulse);
            Visuals.DrawEnergy(p.Energy, p.MaxEnergy, World.EnergyPulse);
            bool anyPlayable = World.Hand.Any(c => c.Card.Cost <= p.Energy);
            Visuals.DrawEndTurnButton(World.ChoiceOpen, World.ChoiceOpen && World.MouseOnEndTurn, World.ChoiceOpen && !anyPlayable);
            DrawHand();
            World.DrawFlyers();
            if (World.Playing is { } playing)
                Visuals.DrawCard(playing.Card, playing.Pos, playing.Rot, playing.Scale, 0, 1, true, p.Energy);
            foreach (var s in Machine.States.Where(s => s.Entered)) s.DrawOverHud();
            World.DrawTexts();
            Visuals.DrawTopInfo(World.CombatNumber, World.TurnNumber, World.Deck.Count, World.Targeting);
            Visuals.DrawDebugLine(Machine.Describe());
            World.DrawBanner();
            foreach (var s in Machine.States.Where(s => s.Entered)) s.DrawOverScreen();
            Visuals.EndScreen();
        }

        static void DrawHand()
        {
            int up = World.Raised >= 0 ? World.Raised : World.Hovered;
            for (int i = 0; i < World.Hand.Count; i++)
                if (i != up) DrawHandCard(i);
            if (up >= 0 && up < World.Hand.Count) DrawHandCard(up);
        }

        static void DrawHandCard(int i)
        {
            var c = World.Hand[i];
            bool glow = (World.ChoiceOpen && c.Card.Cost <= World.Player.Energy) || i == World.Raised || World.Discarding;
            Visuals.DrawCard(c.Card, c.Pos, c.Rot, c.Scale, c.Shake, 1, glow, World.Player.Energy);
        }

        static EnemyLook Look(Foe f) => new()
        {
            Home = f.Home,
            Index = f.Index,
            Hp = f.Hp,
            MaxHp = f.MaxHp,
            Block = f.Block,
            Strength = f.Strength,
            Weak = f.Weak,
            Vulnerable = f.Vulnerable,
            DisplayHp = f.DisplayHp,
            Intent = f.Intent,
            IntentDamage = f.Intent.IsAttack ? Rules.Damage(f.Intent.Value, f.Strength, f.Weak > 0, World.Player.Vulnerable > 0) : 0,
            IntentPop = f.IntentPop,
            Flash = f.Flash,
            HitShake = f.HitShake,
            LungeT = f.LungeT,
            SpawnT = f.SpawnT,
            DeathT = f.DeathT,
            Dead = f.Dead,
            Targeted = f == World.Aimed,
        };
    }
}
