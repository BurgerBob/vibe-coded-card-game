using System.Numerics;
using Raylib_cs;
using static CardGame.BT;
using G = CardGame.GameplayTree;

namespace CardGame;

// =============================================================================
// BehaviorTree implementation of SPEC.md.
//
// The whole combat loop is DATA: one tree of small reusable nodes, built once
// at Init() and ticked once per frame from the root. Each tick a node answers
// Running (not finished, tick me again next frame), Success or Failure, and
// its parent decides what to do with that answer:
//
//   Sequence  runs its children in order, fails as soon as one fails
//   Selector  tries its children in order, succeeds as soon as one succeeds
//   Parallel  ticks all its children every frame, succeeds when all have
//   Race      ticks all its children, the first one to finish wins
//   Repeat... decorators that loop a child (forever, n times, until...)
//   AbortWhen decorator: a guard checked every frame around its child
//   Wait / Tween / WaitUntil   leaves that stay Running for a while
//   Do / If                    leaves that act or test at once
//
// The state the nodes read and write is a flat "blackboard" of static fields
// in GameplayTree (player, piles, enemies, target, actor...). Card effects and
// enemy intents are subtrees too, written in each card / enemy file with the
// BT vocabulary (BT.Deal, BT.Draw, BT.HitPlayer...): the gameplay tree plugs
// them in with a Subtree node.
//
// Animation is split in two: timing is in the tree (Wait / Tween nodes pace
// everything), while cosmetic motion (cards sliding to their layout, flashes,
// shakes, floating texts) is eased every frame by GameplayTree.Animate().
// =============================================================================

/// <summary>A tiny behavior tree library, plus the vocabulary of card effects and
/// enemy intents (the leaves that touch the game, through GameplayTree's blackboard).</summary>
public static class BT
{
    public enum Status { Running, Success, Failure }

    /// <summary>A node of the tree. Convention: a node that returns Success or Failure
    /// is back in its initial state, ready to run again. Abort() stops a Running node
    /// early (a parent cancelled it) and also puts it back in its initial state.</summary>
    public abstract class Node
    {
        public string? Name;
        public abstract Status Tick();
        public virtual void Abort() { }
        /// <summary>The child being run now, to show the running path (debug line).</summary>
        public virtual Node? Current => null;
    }

    public static T Named<T>(this T node, string name) where T : Node { node.Name = name; return node; }

    /// <summary>Names of the running nodes, root first: "Game > Run > Turns > PlayerTurn > Choose".</summary>
    public static string RunningPath(Node root)
    {
        var names = new List<string>();
        for (Node? n = root; n != null; n = n.Current)
            if (n.Name != null)
                names.Add(n.Name);
        return string.Join(" > ", names);
    }

    // ---- Leaves -----------------------------------------------------------

    sealed class DoNode(Action action) : Node
    {
        public override Status Tick() { action(); return Status.Success; }
    }

    sealed class IfNode(Func<bool> test) : Node
    {
        public override Status Tick() => test() ? Status.Success : Status.Failure;
    }

    sealed class WaitUntilNode(Func<bool> test) : Node
    {
        public override Status Tick() => test() ? Status.Success : Status.Running;
    }

    sealed class FailNode : Node
    {
        public override Status Tick() => Status.Failure;
    }

    /// <summary>Running for one frame, then Success: lets the input of this frame go by.</summary>
    sealed class NextFrameNode : Node
    {
        bool waited;
        public override Status Tick()
        {
            if (!waited) { waited = true; return Status.Running; }
            waited = false;
            return Status.Success;
        }
        public override void Abort() => waited = false;
    }

    /// <summary>Running for a duration (game time), then Success. With apply: a tween,
    /// called every frame with t from 0 to 1.</summary>
    sealed class WaitNode(float seconds, Action<float>? apply = null) : Node
    {
        float elapsed;
        public override Status Tick()
        {
            elapsed += G.Dt;
            float t = seconds <= 0 ? 1 : Math.Min(1, elapsed / seconds);
            apply?.Invoke(t);
            if (t < 1) return Status.Running;
            elapsed = 0;
            return Status.Success;
        }
        public override void Abort() => elapsed = 0;
    }

    // ---- Composites -----------------------------------------------------------

    sealed class SequenceNode(Node[] children) : Node
    {
        int index;
        public override Node? Current => index < children.Length ? children[index] : null;
        public override Status Tick()
        {
            while (index < children.Length)
            {
                var s = children[index].Tick();
                if (s == Status.Running) return Status.Running;
                if (s == Status.Failure) { index = 0; return Status.Failure; }
                index++;
            }
            index = 0;
            return Status.Success;
        }
        public override void Abort()
        {
            if (index < children.Length) children[index].Abort();
            index = 0;
        }
    }

    sealed class SelectorNode(Node[] children) : Node
    {
        int index;
        public override Node? Current => index < children.Length ? children[index] : null;
        public override Status Tick()
        {
            while (index < children.Length)
            {
                var s = children[index].Tick();
                if (s == Status.Running) return Status.Running;
                if (s == Status.Success) { index = 0; return Status.Success; }
                index++;
            }
            index = 0;
            return Status.Failure;
        }
        public override void Abort()
        {
            if (index < children.Length) children[index].Abort();
            index = 0;
        }
    }

    /// <summary>Ticks every unfinished child each frame. Success when all succeeded,
    /// Failure (aborting the others) as soon as one fails.</summary>
    sealed class ParallelNode(Node[] children) : Node
    {
        readonly Status[] results = new Status[children.Length]; // Running = not finished yet
        public override Node? Current => children.Where((_, i) => results[i] == Status.Running).FirstOrDefault();
        public override Status Tick()
        {
            bool running = false;
            for (int i = 0; i < children.Length; i++)
            {
                if (results[i] != Status.Running) continue;
                results[i] = children[i].Tick();
                if (results[i] == Status.Failure) { Abort(); return Status.Failure; }
                running |= results[i] == Status.Running;
            }
            if (running) return Status.Running;
            Array.Fill(results, Status.Running);
            return Status.Success;
        }
        public override void Abort()
        {
            for (int i = 0; i < children.Length; i++)
                if (results[i] == Status.Running) children[i].Abort();
            Array.Fill(results, Status.Running);
        }
    }

    /// <summary>Ticks its children in order; the first one to finish wins (the others
    /// are aborted) and the race returns its result.</summary>
    sealed class RaceNode(Node[] children) : Node
    {
        public override Node? Current => children.FirstOrDefault();
        public override Status Tick()
        {
            for (int i = 0; i < children.Length; i++)
            {
                var s = children[i].Tick();
                if (s == Status.Running) continue;
                for (int j = 0; j < children.Length; j++)
                    if (j != i) children[j].Abort();
                return s;
            }
            return Status.Running;
        }
        public override void Abort() { foreach (var c in children) c.Abort(); }
    }

    // ---- Decorators -----------------------------------------------------------

    /// <summary>Loops its child. Ends (Success) when the child returns `until`; never
    /// ends when until is null. A new round starts on the next frame.</summary>
    sealed class LoopNode(Node child, Status? until) : Node
    {
        public override Node? Current => child;
        public override Status Tick()
        {
            var s = child.Tick();
            return s != Status.Running && s == until ? Status.Success : Status.Running;
        }
        public override void Abort() => child.Abort();
    }

    /// <summary>Runs its child n times in a row (n read when the loop starts).
    /// Instant rounds chain in the same frame.</summary>
    sealed class RepeatNode(Func<int> times, Node child) : Node
    {
        int done, count = -1;
        public override Node? Current => child;
        public override Status Tick()
        {
            if (count < 0) count = times();
            while (done < count)
            {
                var s = child.Tick();
                if (s == Status.Running) return Status.Running;
                if (s == Status.Failure) { Abort(); return Status.Failure; }
                done++;
            }
            done = 0; count = -1;
            return Status.Success;
        }
        public override void Abort() { child.Abort(); done = 0; count = -1; }
    }

    /// <summary>Failure becomes Success: an optional step never stops its sequence.</summary>
    sealed class OptionalNode(Node child) : Node
    {
        public override Node? Current => child;
        public override Status Tick() => child.Tick() == Status.Running ? Status.Running : Status.Success;
        public override void Abort() => child.Abort();
    }

    /// <summary>A guard around its child, checked before and after the child's tick:
    /// as soon as the condition holds, the child is aborted wherever it is (in the
    /// middle of a card, of an enemy turn...), onAbort cleans up, and the guard succeeds.</summary>
    sealed class AbortWhenNode(Func<bool> condition, Node child, Action onAbort) : Node
    {
        public override Node? Current => child;
        public override Status Tick()
        {
            if (condition()) return Interrupt();
            var s = child.Tick();
            if (s != Status.Running) return s;
            return condition() ? Interrupt() : Status.Running;
        }
        Status Interrupt() { child.Abort(); onAbort(); return Status.Success; }
        public override void Abort() => child.Abort();
    }

    /// <summary>A subtree picked when it starts (the card being played, the acting
    /// enemy's intent tree...), then ticked until it finishes.</summary>
    sealed class SubtreeNode(Func<Node> pick, Func<string>? label) : Node
    {
        Node? active;
        public override Node? Current => active;
        public override Status Tick()
        {
            if (active == null)
            {
                active = pick();
                if (label != null) Name = label();
            }
            var s = active.Tick();
            if (s != Status.Running) active = null;
            return s;
        }
        public override void Abort() { active?.Abort(); active = null; }
    }

    /// <summary>Runs body once per item (list taken when the loop starts); bind puts
    /// the item on the blackboard before each tick of the body.</summary>
    sealed class ForEachNode<T>(Func<IEnumerable<T>> items, Action<T> bind, Node body) : Node
    {
        List<T>? list;
        int index;
        public override Node? Current => body;
        public override Status Tick()
        {
            list ??= items().ToList();
            while (index < list.Count)
            {
                bind(list[index]);
                var s = body.Tick();
                if (s == Status.Running) return Status.Running;
                if (s == Status.Failure) { Abort(); return Status.Failure; }
                index++;
            }
            list = null; index = 0;
            return Status.Success;
        }
        public override void Abort() { body.Abort(); list = null; index = 0; }
    }

    // ---- Factories (the tree is written with these) ------------------------

    public static Node Sequence(params Node[] children) => new SequenceNode(children);
    public static Node Selector(params Node[] children) => new SelectorNode(children);
    public static Node Parallel(params Node[] children) => new ParallelNode(children);
    public static Node Race(params Node[] children) => new RaceNode(children);
    public static Node Do(Action action) => new DoNode(action);
    public static Node If(Func<bool> test) => new IfNode(test);
    public static Node WaitUntil(Func<bool> test) => new WaitUntilNode(test);
    public static Node Wait(float seconds) => new WaitNode(seconds);
    public static Node Tween(float seconds, Action<float> apply) => new WaitNode(seconds, apply);
    public static Node NextFrame() => new NextFrameNode();
    public static Node Fail() => new FailNode();
    public static Node Optional(Node child) => new OptionalNode(child);
    public static Node Forever(Node child) => new LoopNode(child, null);
    public static Node UntilFailure(Node child) => new LoopNode(child, Status.Failure);
    public static Node UntilSuccess(Node child) => new LoopNode(child, Status.Success);
    public static Node Repeat(int times, Node child) => new RepeatNode(() => times, child);
    public static Node Repeat(Func<int> times, Node child) => new RepeatNode(times, child);
    public static Node AbortWhen(Func<bool> condition, Node child, Action onAbort) => new AbortWhenNode(condition, child, onAbort);
    public static Node Subtree(Func<Node> pick, Func<string>? label = null) => new SubtreeNode(pick, label);
    public static Node ForEach<T>(Func<IEnumerable<T>> items, Action<T> bind, Node body) => new ForEachNode<T>(items, bind, body);

    // ---- Effect vocabulary ------------------------------------------------------
    // One effect = an optional sequence: [is it still valid?] -> apply -> pause.
    // An effect aimed at / coming from a dead enemy fails its test and is skipped
    // without pause (SPEC 4).

    static Node Effect(Func<bool> valid, Action apply, float pause) =>
        Optional(Sequence(If(valid), Do(apply), Wait(pause)));

    static bool TargetAlive() => G.Target is { Dead: false };
    static bool ActorAlive() => G.Actor is { Dead: false };

    /// <summary>A player hit: like an effect, followed by the hit reactions of the
    /// enemies it landed on (SPEC 11, Thorns), one after the other.</summary>
    static Node PlayerHit(Func<bool> valid, Action hit, float pause) =>
        Optional(Sequence(If(valid), Do(G.ClearHits), Do(hit), Wait(pause), HitReactions()));

    /// <summary>Runs the reaction subtree (Enemy.BuildHitReactionTree) of each enemy
    /// the last hit landed on, with that enemy on the blackboard as G.Reactor.</summary>
    static Node HitReactions() =>
        ForEach(() => G.LastHits.Where(f => f.ReactionTree != null), f => G.Reactor = f,
                Subtree(() => G.Reactor!.ReactionTree!, () => $"{G.Reactor!.Kind.Name} reacts"));

    // Cards (the target is G.Target, null for untargeted cards)
    public static Node Deal(int damage) => PlayerHit(TargetAlive, () => G.PlayerHits(G.Target!, damage), 0.25f);
    public static Node DealToAll(int damage) => PlayerHit(G.AnyFoeAlive, () => G.PlayerHitsAll(damage), 0.3f);
    public static Node DealToRandom(int damage) => PlayerHit(G.AnyFoeAlive, () => G.PlayerHits(G.RandomLivingFoe(), damage), 0.2f);

    /// <summary>Fling: deal perCost x the cost of the card discarded by ChooseCardToDiscard (G.Flung).</summary>
    public static Node DealPerFlungCost(int perCost) =>
        PlayerHit(TargetAlive, () => G.PlayerHits(G.Target!, perCost * (G.Flung?.Cost ?? 0)), 0.25f);

    /// <summary>A choice in the middle of a card: waits (no cancel) for a click on a
    /// hand card, which is discarded and put on the blackboard (G.Flung). Empty hand:
    /// nothing to choose, G.Flung stays null.</summary>
    public static Node ChooseCardToDiscard() => Sequence(
        Do(() => G.Flung = null),
        Optional(Sequence(
            If(() => G.HandCount > 0),
            Do(() => G.ChoosingDiscard = true),
            WaitUntil(G.ClickedCardToDiscard),
            Do(G.DiscardChosen),
            Wait(0.15f)))).Named("ChooseCardToDiscard");
    public static Node Apply(StatusKind status, int amount) => Effect(TargetAlive, () => G.FoeGains(G.Target!, status, amount), 0.15f);
    public static Node Block(int amount) => Effect(() => true, () => G.PlayerBlocks(amount), 0.15f);
    public static Node Gain(StatusKind status, int amount) => Effect(() => true, () => G.PlayerGains(status, amount), 0.15f);
    public static Node GainEnergy(int amount) => Effect(() => true, () => G.PlayerGainsEnergy(amount), 0.15f);
    public static Node LoseHp(int amount) => Effect(() => true, () => G.PlayerLosesHp(amount), 0.2f);

    /// <summary>Draws one card (SPEC 2, "Drawing a card").</summary>
    public static Node Draw() => Selector(
        Sequence(If(() => G.HandIsFull), Do(G.SayHandIsFull), Wait(0.12f)),
        If(G.NothingToDraw),
        Sequence(
            Optional(Sequence(If(G.DrawPileEmpty), Do(G.ShuffleDiscardIntoDraw), Wait(0.3f))),
            Do(G.DrawTopCard),
            Wait(0.12f)));

    // Enemies (the acting enemy is G.Actor; values come from its current intent)
    public static readonly Func<int> IntentHits = () => G.Actor!.Intent.Hits;
    public static Node IntentIs(IntentKind kind) => If(() => G.Actor!.Intent.Kind == kind);
    public static Node HitPlayer() => Effect(ActorAlive, () => G.FoeHitsPlayer(G.Actor!, G.Actor!.Intent.Value), 0.3f);
    public static Node ApplyToPlayer(StatusKind status, int amount) => Effect(ActorAlive, () => G.PlayerGains(status, amount), 0.15f);
    public static Node DefendSelf() => Effect(ActorAlive, () => G.FoeBlocks(G.Actor!, G.Actor!.Intent.Value), 0.25f);
    public static Node BuffAllEnemies() => Effect(ActorAlive, () => G.AllFoesGain(StatusKind.Strength, G.Actor!.Intent.Value), 0.3f);
    public static Node Shout(string text) => Effect(ActorAlive, () => G.FoeShouts(G.Actor!, text), 0.4f);

    // Hit reactions (the reacting enemy is G.Reactor; it may have just died of the hit)
    public static Node ThornsOnPlayer(int damage) => Effect(() => true, () => G.ThornsHitPlayer(G.Reactor!, damage), 0.2f);
}

/// <summary>BehaviorTree implementation of SPEC.md: the blackboard, the combat tree and the drawing.</summary>
public static class GameplayTree
{
    // ======================================================================
    // Blackboard (flat state read and written by the nodes)
    // ======================================================================

    /// <summary>An enemy in combat: its type (shared code) plus its state.</summary>
    public sealed class Foe
    {
        public required Enemy Kind;
        public required BT.Node IntentTree;   // built once per enemy, see Enemy.BuildIntentTree
        public BT.Node? ReactionTree;         // reaction to each player hit (Thorns), or null
        public Vector2 Home;
        public int Index, Hp, MaxHp, Block, Strength, Weak, Vulnerable, Turn;
        public Intent Intent;
        public float DisplayHp, IntentPop, Flash, HitShake, LungeT, SpawnT, DeathT;
        public bool Dead => Hp <= 0;
    }

    /// <summary>A card on screen (in hand, being played or flying to the discard pile).</summary>
    sealed class CardView
    {
        public required Card Card;
        public Vector2 Pos;
        public float Rot, Scale = 1, Shake;
    }

    sealed class Floater
    {
        public Vector2 Pos;
        public string Text = "";
        public Color Color;
        public float Size, Age;
    }

    /// <summary>Everything a card play can change, to undo it (SPEC 10).</summary>
    sealed record Snapshot(List<Card> Hand, List<Card> DrawPile, List<Card> Discard, int Energy,
                           int Hp, int Block, int Strength, int Weak, int Vulnerable, int Seed,
                           (int Hp, int Block, int Strength, int Weak, int Vulnerable)[] Foes);

    internal static float Dt;

    // Run and combat
    static readonly List<Card> deck = new();
    static readonly List<Card> drawPile = new(), discardPile = new();
    static readonly List<CardView> hand = new(), flying = new();
    static readonly List<Foe> foes = new();
    static readonly Dictionary<Card, BT.Node> cardTrees = new();
    static int combat, turn;
    static bool won;

    // Player
    static int hp, block, strength, weak, vulnerable, energy, maxEnergy = Rules.MaxEnergy;
    static float displayHp, playerFlash, playerShake, playerLunge;

    // Choices and the card being played
    internal static Foe? Target;          // target of the card being played
    internal static Foe? Actor;           // enemy acting now
    internal static Foe? Reactor;         // enemy reacting to a hit now (Thorns)
    internal static readonly List<Foe> LastHits = new(); // enemies the last player hit landed on
    internal static Card? Flung;          // card discarded by Fling's choice
    internal static bool ChoosingDiscard; // Fling waits for a hand card
    static CardView? picked;              // card clicked this choice
    static CardView? aiming;              // card waiting for a target
    static CardView? playing;             // card in the middle of the screen
    static bool awaitingChoice, endTurnChosen;
    static readonly Stack<Snapshot> undo = new();
    static int rngSeed;                   // seeds the randomness of the next card play (undo replays it)
    static Random rng = new();

    // Cosmetics
    static float screenShake, energyPulse, drawPulse, discardPulse, fade, bannerT, bannerLength = 1, endT;
    static string banner = "";
    static bool endScreen;
    static int hovered = -1;
    static readonly List<Floater> floaters = new();

    static BT.Node root = Fail();

    // ======================================================================
    // The tree
    // ======================================================================

    public static void Init()
    {
        foes.Clear(); hand.Clear(); flying.Clear(); floaters.Clear(); undo.Clear();
        playing = aiming = picked = null;
        endScreen = false;
        fade = 1;
        root = BuildTree();
    }

    static BT.Node BuildTree() =>
        Forever(Sequence(
            Do(NewRun),
            UntilFailure(Sequence(                   // one combat per round, fails on a defeat
                Do(StartCombat),
                TransitionIn(),
                AbortWhen(CombatOver,
                    Forever(Sequence(PlayerTurn(), EnemyTurn())).Named("Turns"),
                    DropCombatLeftovers),
                EndScreen(),
                If(() => won))).Named("Run"))).Named("Game");

    static BT.Node TransitionIn() => Sequence(
        Tween(0.5f, t => fade = 1 - t),
        Do(() => ShowBanner($"Combat {combat}", 1.3f)),
        Parallel(
            Wait(1.3f),
            Subtree(() => Parallel(foes.Select((f, i) =>
                Sequence(Wait(0.2f * i), Tween(0.15f, t => f.SpawnT = t))).ToArray())))
    ).Named("TransitionIn");

    static BT.Node PlayerTurn() => Sequence(
        Do(StartPlayerTurn),
        Wait(0.6f),
        Repeat(Rules.HandSize, BT.Draw()).Named("Draw"),
        UntilFailure(Sequence(                       // one choice per round, fails on End Turn
            Do(() => { awaitingChoice = true; endTurnChosen = false; }),
            UntilSuccess(Choose()).Named("Choose"),
            Do(() => awaitingChoice = false),
            If(() => !endTurnChosen),
            PlayPickedCard())).Named("Choices"),
        Do(EndPlayerTurn),
        UntilFailure(Sequence(If(() => hand.Count > 0), Do(DiscardRightmost), Wait(0.06f))).Named("DiscardHand")
    ).Named("PlayerTurn");

    /// <summary>Polled every frame until it succeeds: a card to play is picked (with its
    /// target), or End Turn is chosen. Fails when nothing (or nothing final) happened.</summary>
    static BT.Node Choose() => Selector(
        Sequence(If(EndTurnRequested), Do(() => endTurnChosen = true)),
        Sequence(If(() => Input.KeyPressed(KeyboardKey.Z) && undo.Count > 0), Do(UndoLastCard), Fail()),
        Sequence(If(ClickedHandCard), Selector(
            Sequence(If(() => picked!.Card.Cost > energy), Do(DenyPicked), Fail()),
            If(() => picked!.Card.Target == CardTarget.None),
            Targeting())));

    static BT.Node Targeting() => Sequence(
        Do(() => { aiming = picked; Target = null; }),
        NextFrame(),                                 // the click that picked the card is not a target click
        Race(
            Sequence(WaitUntil(() => Input.LeftPressed && FoeUnderMouse() != null),
                     Do(() => { Target = FoeUnderMouse(); aiming = null; })),
            Sequence(WaitUntil(() => Input.LeftPressed || Input.RightPressed || Input.KeyPressed(KeyboardKey.Escape)),
                     Do(() => aiming = null),
                     Fail()))
    ).Named("Targeting");

    static BT.Node PlayPickedCard() => Sequence(
        Do(BeginPlay),
        Wait(0.22f),
        Subtree(() => EffectTree(playing!.Card), () => playing!.Card.Name),
        Do(FinishPlay)
    ).Named("PlayCard");

    static BT.Node EnemyTurn() => Sequence(
        Do(StartEnemyTurn),
        Wait(0.9f),
        ForEach(() => foes.Where(f => !f.Dead), f => Actor = f, Optional(Sequence(
            If(() => !Actor!.Dead),
            Do(() => Actor!.LungeT = 0.001f),
            Wait(0.2f),
            Subtree(() => Actor!.IntentTree, () => $"{Actor!.Kind.Name} {Actor.Intent.Kind}")))).Named("EnemiesAct"),
        Do(EndEnemyTurn),
        Wait(0.4f)
    ).Named("EnemyTurn");

    static BT.Node EndScreen() => Sequence(
        Do(() => { endScreen = true; endT = 0; }),
        Wait(1f),
        WaitUntil(() => Input.LeftPressed),
        Tween(0.5f, t => fade = t),
        Do(() => endScreen = false)
    ).Named("EndScreen");

    static BT.Node EffectTree(Card card)
    {
        if (!cardTrees.TryGetValue(card, out var tree))
            cardTrees[card] = tree = card.BuildEffectTree();
        return tree;
    }

    // ======================================================================
    // Actions of the tree (Do nodes) and conditions (If nodes)
    // ======================================================================

    static void NewRun()
    {
        hp = Rules.StartHp; displayHp = hp;
        combat = 0;
        deck.Clear(); cardTrees.Clear();
        for (int i = 0; i < Rules.DeckSize; i++)
            deck.Add(Card.All[Game.Rng.Next(Card.All.Length)]());
    }

    static void StartCombat()
    {
        combat++;
        turn = 0;
        block = strength = weak = vulnerable = 0;
        maxEnergy = Rules.MaxEnergy; energy = 0;
        drawPile.Clear(); drawPile.AddRange(deck); Shuffle(drawPile, Game.Rng);
        discardPile.Clear(); hand.Clear(); flying.Clear(); floaters.Clear(); undo.Clear();
        playing = aiming = picked = null;
        Target = Actor = null;
        foes.Clear();
        int count = Game.Rng.Next(2, 4);
        var homes = Visuals.EnemyHomes(count);
        for (int i = 0; i < count; i++)
        {
            var kind = Enemy.All[Game.Rng.Next(Enemy.All.Length)]();
            int max = Game.Rng.Next(kind.MinHp, kind.MaxHpRoll + 1);
            foes.Add(new Foe
            {
                Kind = kind, IntentTree = kind.BuildIntentTree(), ReactionTree = kind.BuildHitReactionTree(), Home = homes[i], Index = i,
                Hp = max, MaxHp = max, DisplayHp = max, Intent = kind.NextIntent(0, Game.Rng),
            });
        }
        won = false;
        fade = 1;
    }

    static bool CombatOver() => hp <= 0 || foes.All(f => f.Dead);

    /// <summary>The combat ended in the middle of something: the rest is dropped.</summary>
    static void DropCombatLeftovers()
    {
        won = hp > 0;
        awaitingChoice = false;
        aiming = picked = null;
        ChoosingDiscard = false;
        if (playing != null) flying.Add(playing);
        playing = null;
        undo.Clear();
    }

    static void StartPlayerTurn()
    {
        turn++;
        block = 0;
        energy = maxEnergy; energyPulse = 1;
        undo.Clear();
        rngSeed = Game.Rng.Next();
        rng = new Random(rngSeed);
        ShowBanner("Your Turn", 1.1f);
    }

    static void EndPlayerTurn()
    {
        weak = Math.Max(0, weak - 1);
        vulnerable = Math.Max(0, vulnerable - 1);
        undo.Clear();
    }

    static void DiscardRightmost()
    {
        var v = hand[^1];
        hand.RemoveAt(hand.Count - 1);
        discardPile.Add(v.Card);
        flying.Add(v);
    }

    static void StartEnemyTurn()
    {
        ShowBanner("Enemy Turn", 1.1f);
        foreach (var f in foes) f.Block = 0;
    }

    static void EndEnemyTurn()
    {
        foreach (var f in foes.Where(f => !f.Dead))
        {
            f.Weak = Math.Max(0, f.Weak - 1);
            f.Vulnerable = Math.Max(0, f.Vulnerable - 1);
            f.Turn++;
            f.Intent = f.Kind.NextIntent(f.Turn, Game.Rng);
            f.IntentPop = 1;
        }
        Actor = null;
    }

    static bool EndTurnRequested() =>
        Input.KeyPressed(KeyboardKey.E) || (Input.LeftPressed && Raylib.CheckCollisionPointRec(Input.Mouse, Visuals.EndTurnButton));

    static bool ClickedHandCard()
    {
        if (!Input.LeftPressed) return false;
        int i = Visuals.HandCardAt(Input.Mouse, hand.Count);
        picked = i >= 0 ? hand[i] : null;
        return picked != null;
    }

    static void DenyPicked()
    {
        picked!.Shake = 1;
        Float(picked.Pos - new Vector2(0, 150), "Not enough energy", new Color(255, 120, 110, 255), 24);
    }

    static Foe? FoeUnderMouse() => foes.FirstOrDefault(f => !f.Dead && Visuals.EnemyHitTest(Input.Mouse, f.Home));

    static void BeginPlay()
    {
        var v = picked!;
        undo.Push(new Snapshot(hand.Select(h => h.Card).ToList(), drawPile.ToList(), discardPile.ToList(), energy,
                               hp, block, strength, weak, vulnerable, rngSeed,
                               foes.Select(f => (f.Hp, f.Block, f.Strength, f.Weak, f.Vulnerable)).ToArray()));
        rng = new Random(rngSeed);           // same seed after an undo: same random results
        rngSeed = rng.Next();
        energy -= v.Card.Cost; energyPulse = 1;
        hand.Remove(v);
        playing = v;
        picked = null;
        if (v.Card.Target == CardTarget.None) Target = null;
    }

    static void FinishPlay()
    {
        discardPile.Add(playing!.Card);
        flying.Add(playing);
        playing = null;
    }

    static void UndoLastCard()
    {
        var s = undo.Pop();
        var views = hand.Concat(flying).ToList();
        hand.Clear();
        foreach (var card in s.Hand)
        {
            var v = views.FirstOrDefault(x => x.Card == card) ?? new CardView { Card = card, Pos = Visuals.DiscardPilePos, Scale = 0.3f };
            flying.Remove(v);
            views.Remove(v);
            hand.Add(v);
        }
        drawPile.Clear(); drawPile.AddRange(s.DrawPile);
        discardPile.Clear(); discardPile.AddRange(s.Discard);
        energy = s.Energy; hp = s.Hp; block = s.Block; strength = s.Strength; weak = s.Weak; vulnerable = s.Vulnerable;
        rngSeed = s.Seed;
        for (int i = 0; i < foes.Count; i++)
        {
            var f = foes[i];
            (f.Hp, f.Block, f.Strength, f.Weak, f.Vulnerable) = s.Foes[i];
            if (!f.Dead) f.DeathT = 0;
        }
        energyPulse = 1;
        Float(Visuals.PlayPos, "Undo", new Color(200, 200, 255, 255), 30);
    }

    // ---- Card drawing ----------------------------------------------------------

    internal static bool HandIsFull => hand.Count >= Rules.MaxHand;
    internal static bool NothingToDraw() => drawPile.Count == 0 && discardPile.Count == 0;
    internal static bool DrawPileEmpty() => drawPile.Count == 0;

    internal static void SayHandIsFull() =>
        Float(new Vector2(640, 470), "Hand is full", new Color(255, 200, 120, 255), 26);

    internal static void ShuffleDiscardIntoDraw()
    {
        drawPile.AddRange(discardPile);
        discardPile.Clear();
        Shuffle(drawPile, rng);
        drawPulse = discardPulse = 1;
        Float(Visuals.DrawPilePos + new Vector2(105, -40), "Shuffle!", new Color(180, 210, 255, 255), 26);
    }

    internal static void DrawTopCard()
    {
        var card = drawPile[^1];
        drawPile.RemoveAt(drawPile.Count - 1);
        hand.Add(new CardView { Card = card, Pos = Visuals.DrawPilePos, Scale = 0.35f });
        drawPulse = 1;
    }

    static void Shuffle(List<Card> list, Random r)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = r.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    // ---- Effects (called by the BT vocabulary) ------------------------------

    internal static bool AnyFoeAlive() => foes.Any(f => !f.Dead);
    internal static Foe RandomLivingFoe()
    {
        var alive = foes.Where(f => !f.Dead).ToList();
        return alive[rng.Next(alive.Count)];
    }

    internal static void ClearHits() => LastHits.Clear();

    internal static void PlayerHits(Foe f, int baseDamage)
    {
        LastHits.Add(f);
        int damage = Rules.Damage(baseDamage, strength, weak > 0, f.Vulnerable > 0);
        int absorbed = Math.Min(f.Block, damage);
        f.Block -= absorbed;
        int lost = Math.Min(f.Hp, damage - absorbed);
        f.Hp -= lost;
        f.Flash = 1; f.HitShake = 1;
        Float(f.Home - new Vector2(0, 70), lost > 0 ? $"{lost}" : "Blocked", lost > 0 ? Color.White : new Color(140, 190, 255, 255), lost > 0 ? 40 : 28);
        screenShake = Math.Max(screenShake, damage >= 12 ? 12 : 5);
        playerLunge = 0.001f;
    }

    internal static void ThornsHitPlayer(Foe source, int damage)
    {
        int absorbed = Math.Min(block, damage);   // Block absorbs it; statuses do not change it
        block -= absorbed;
        int lost = Math.Min(hp, damage - absorbed);
        hp -= lost;
        playerFlash = 1; playerShake = 1;
        Float(Visuals.PlayerHome - new Vector2(0, 90), lost > 0 ? $"{lost}" : "Blocked", lost > 0 ? new Color(255, 90, 80, 255) : new Color(140, 190, 255, 255), lost > 0 ? 40 : 28);
        Float(Visuals.PlayerHome - new Vector2(0, 135), "Thorns", new Color(150, 220, 120, 255), 26);
        screenShake = Math.Max(screenShake, 5);
    }

    internal static int HandCount => hand.Count;

    internal static bool ClickedCardToDiscard()
    {
        if (!Input.LeftPressed) return false;
        int i = Visuals.HandCardAt(Input.Mouse, hand.Count);
        picked = i >= 0 ? hand[i] : null;
        return picked != null;
    }

    internal static void DiscardChosen()
    {
        var v = picked!;
        picked = null;
        ChoosingDiscard = false;
        hand.Remove(v);
        discardPile.Add(v.Card);
        flying.Add(v);
        Flung = v.Card;
    }

    internal static void PlayerHitsAll(int baseDamage)
    {
        foreach (var f in foes.Where(f => !f.Dead))
            PlayerHits(f, baseDamage);
    }

    internal static void FoeHitsPlayer(Foe f, int baseDamage)
    {
        int damage = Rules.Damage(baseDamage, f.Strength, f.Weak > 0, vulnerable > 0);
        int absorbed = Math.Min(block, damage);
        block -= absorbed;
        int lost = Math.Min(hp, damage - absorbed);
        hp -= lost;
        playerFlash = 1; playerShake = 1;
        Float(Visuals.PlayerHome - new Vector2(0, 90), lost > 0 ? $"{lost}" : "Blocked", lost > 0 ? new Color(255, 90, 80, 255) : new Color(140, 190, 255, 255), lost > 0 ? 40 : 28);
        screenShake = Math.Max(screenShake, damage >= 12 ? 12 : 5);
    }

    internal static void FoeGains(Foe f, StatusKind status, int amount)
    {
        switch (status)
        {
            case StatusKind.Strength: f.Strength += amount; break;
            case StatusKind.Weak: f.Weak += amount; break;
            default: f.Vulnerable += amount; break;
        }
        f.IntentPop = 1;
        Float(f.Home - new Vector2(0, 40), $"+{amount} {status}", Visuals.StatusColor(status), 26);
    }

    internal static void AllFoesGain(StatusKind status, int amount)
    {
        foreach (var f in foes.Where(f => !f.Dead))
            FoeGains(f, status, amount);
    }

    internal static void FoeBlocks(Foe f, int amount)
    {
        f.Block += amount;
        Float(f.Home - new Vector2(0, 40), $"+{amount} Block", new Color(140, 190, 255, 255), 26);
    }

    internal static void FoeShouts(Foe f, string text) =>
        Float(f.Home - new Vector2(0, 90), text, new Color(255, 210, 90, 255), 32);

    internal static void PlayerBlocks(int amount)
    {
        block += amount;
        Float(Visuals.PlayerHome - new Vector2(0, 60), $"+{amount} Block", new Color(140, 190, 255, 255), 26);
    }

    internal static void PlayerGains(StatusKind status, int amount)
    {
        switch (status)
        {
            case StatusKind.Strength: strength += amount; break;
            case StatusKind.Weak: weak += amount; break;
            default: vulnerable += amount; break;
        }
        Float(Visuals.PlayerHome - new Vector2(0, 60), $"+{amount} {status}", Visuals.StatusColor(status), 26);
    }

    internal static void PlayerGainsEnergy(int amount)
    {
        energy += amount; energyPulse = 1;
        Float(Visuals.EnergyPos - new Vector2(0, 60), $"+{amount} Energy", new Color(255, 190, 90, 255), 26);
    }

    internal static void PlayerLosesHp(int amount)
    {
        int lost = Math.Min(hp, amount);
        hp -= lost;
        playerFlash = 1;
        Float(Visuals.PlayerHome - new Vector2(0, 90), $"-{lost}", new Color(255, 90, 80, 255), 36);
    }

    static void Float(Vector2 pos, string text, Color color, float size) =>
        floaters.Add(new Floater { Pos = pos, Text = text, Color = color, Size = size });

    static void ShowBanner(string text, float length) { banner = text; bannerT = 0; bannerLength = length; }

    // ======================================================================
    // Frame
    // ======================================================================

    public static void Update(float dt)
    {
        Dt = dt;
        hovered = aiming == null ? Visuals.HandCardAt(Input.Mouse, hand.Count) : -1;
        root.Tick();
        Animate(dt);
    }

    /// <summary>Cosmetic motion, eased every frame. The tree decides when; this decides how it looks.</summary>
    static void Animate(float dt)
    {
        for (int i = 0; i < hand.Count; i++)
        {
            var v = hand[i];
            bool raised = i == hovered || v == aiming;
            var (pos, rot, scale) = raised ? Visuals.RaisedLayout(i, hand.Count) : (Visuals.HandLayout(i, hand.Count).pos, Visuals.HandLayout(i, hand.Count).rot, 1f);
            Ease(v, pos, rot, scale, dt);
        }
        if (playing != null) Ease(playing, Visuals.PlayPos, 0, 1.3f, dt);
        for (int i = flying.Count - 1; i >= 0; i--)
        {
            Ease(flying[i], Visuals.DiscardPilePos, 0, 0.35f, dt);
            if (Vector2.Distance(flying[i].Pos, Visuals.DiscardPilePos) < 25) { flying.RemoveAt(i); discardPulse = 1; }
        }

        foreach (var f in foes)
        {
            f.DisplayHp = Visuals.Damp(f.DisplayHp, f.Hp, 4, dt);
            f.Flash = Math.Max(0, f.Flash - dt * 5);
            f.HitShake = Math.Max(0, f.HitShake - dt * 3);
            f.IntentPop = Math.Max(0, f.IntentPop - dt * 3);
            if (f.LungeT > 0) f.LungeT = f.LungeT + dt / 0.4f >= 1 ? 0 : f.LungeT + dt / 0.4f;
            if (f.Dead) f.DeathT = Math.Min(1, f.DeathT + dt / 0.7f);
        }
        displayHp = Visuals.Damp(displayHp, hp, 4, dt);
        playerFlash = Math.Max(0, playerFlash - dt * 5);
        playerShake = Math.Max(0, playerShake - dt * 3);
        if (playerLunge > 0) playerLunge = playerLunge + dt / 0.3f >= 1 ? 0 : playerLunge + dt / 0.3f;

        for (int i = floaters.Count - 1; i >= 0; i--)
        {
            floaters[i].Age += dt;
            floaters[i].Pos.Y -= 45 * dt;
            if (floaters[i].Age >= 1.1f) floaters.RemoveAt(i);
        }
        screenShake = Math.Max(0, screenShake - dt * 40);
        energyPulse = Math.Max(0, energyPulse - dt * 4);
        drawPulse = Math.Max(0, drawPulse - dt * 4);
        discardPulse = Math.Max(0, discardPulse - dt * 4);
        bannerT += dt;
        if (endScreen) endT += dt;
    }

    static void Ease(CardView v, Vector2 pos, float rot, float scale, float dt)
    {
        v.Pos = Visuals.Damp(v.Pos, pos, 14, dt);
        v.Rot = Visuals.Damp(v.Rot, rot, 14, dt);
        v.Scale = Visuals.Damp(v.Scale, scale, 14, dt);
        v.Shake = Math.Max(0, v.Shake - dt * 2.5f);
    }

    public static void Draw()
    {
        Visuals.BeginWorld(screenShake);
        Visuals.DrawBackground();
        Visuals.DrawPlayer(hp, Rules.StartHp, displayHp, block, strength, weak, vulnerable, playerFlash, playerShake, playerLunge);
        var targeted = aiming != null ? FoeUnderMouse() : null;
        foreach (var f in foes)
        {
            var look = new EnemyLook
            {
                Home = f.Home, Index = f.Index, Hp = f.Hp, MaxHp = f.MaxHp, Block = f.Block,
                Strength = f.Strength, Weak = f.Weak, Vulnerable = f.Vulnerable, DisplayHp = f.DisplayHp,
                Intent = f.Intent, IntentDamage = Rules.Damage(f.Intent.Value, f.Strength, f.Weak > 0, vulnerable > 0),
                IntentPop = f.IntentPop, Flash = f.Flash, HitShake = f.HitShake, LungeT = f.LungeT,
                SpawnT = f.SpawnT, DeathT = f.DeathT, Dead = f.Dead, Targeted = f == targeted,
            };
            Visuals.DrawEnemy(f.Kind, look);
        }
        Visuals.EndWorld();

        Visuals.BeginScreen();
        Visuals.DrawPiles(drawPile.Count, discardPile.Count, drawPulse, discardPulse);
        Visuals.DrawEnergy(energy, maxEnergy, energyPulse);
        bool canEnd = awaitingChoice && aiming == null;
        bool overButton = Raylib.CheckCollisionPointRec(Input.Mouse, Visuals.EndTurnButton);
        Visuals.DrawEndTurnButton(canEnd, canEnd && overButton, canEnd && hand.All(v => v.Card.Cost > energy));

        foreach (var v in flying) DrawCard(v, false);
        for (int i = 0; i < hand.Count; i++)
            if (i != hovered && hand[i] != aiming) DrawCard(hand[i], ChoosingDiscard || (awaitingChoice && aiming == null && hand[i].Card.Cost <= energy));
        if (hovered >= 0 && hovered < hand.Count) DrawCard(hand[hovered], ChoosingDiscard || (awaitingChoice && hand[hovered].Card.Cost <= energy));
        if (aiming != null)
        {
            DrawCard(aiming, true);
            var start = aiming.Pos - new Vector2(0, Visuals.CardH * aiming.Scale / 2);
            Visuals.DrawTargetingArrow(start, Input.Mouse, targeted != null);
        }
        if (playing != null) DrawCard(playing, true);

        foreach (var f in floaters) Visuals.DrawFloatingText(f.Pos, f.Text, f.Color, f.Size, f.Age);
        Visuals.DrawTopInfo(combat, turn, deck.Count, aiming != null);
        if (ChoosingDiscard)
            Visuals.DrawText("Choose a card to discard", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
        Visuals.DrawDebugLine("Tree: " + RunningPath(root));
        Visuals.DrawBanner(banner, bannerT / bannerLength);
        if (endScreen) Visuals.DrawEndScreen(won, endT);
        Visuals.DrawFade(fade);
        Visuals.EndScreen();
    }

    static void DrawCard(CardView v, bool glow) =>
        Visuals.DrawCard(v.Card, v.Pos, v.Rot, v.Scale, v.Shake, 1, glow, energy);
}
