using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>
/// A tiny immediate-mode library in the spirit of Dear ImGui, used by
/// <see cref="GameplayImmediate"/>. ImGui describes a user interface by
/// calling functions every frame, from the top, and keeps the little state it
/// needs out of sight, in a storage indexed by IDs (a label hashed with the
/// ID stack). Im does the same, for TIME as well as for widgets:
///
///   if (Im.Once("start")) { ... }            runs the block the first frame it is reached
///   if (!Im.Wait("pause", 0.6f)) return ...; the flow stops here until 0.6 s have passed
///   if (Im.Begin("turn")) { ...; Im.End(); } a section, skipped once finished (like a closed TreeNode)
///   Im.PushID("play", n) ... Im.PopID();     IDs for loops, like ImGui::PushID
///   Im.OpenPopup / BeginPopupModal / CloseCurrentPopup / EndPopup
///
/// The game's flow is one plain function, called every frame from the top:
/// finished steps are passed through (their storage remembers it), the first
/// unfinished one ends the frame (`return false` all the way up, like an
/// ImGui window that is collapsed). Storage that no code reaches during a
/// frame is forgotten at the end of it, as ImGui forgets windows that are no
/// longer submitted: that is how a finished turn, or a card dropped because
/// the combat ended, cleans itself up.
///
/// Drawing is a draw list in layers, rendered after the frame (ImDrawList).
/// Animation values (Follow, Fire / Pulse...) are kept the same way, keyed by
/// a name and an object, only as long as someone asks for them each frame.
/// </summary>
public static class Im
{
    /// <summary>Anything Im keeps between frames: forgotten when not reached during a frame.</summary>
    public abstract class Kept { public int Frame; }

    // =====================================================================
    // Frame
    // =====================================================================

    /// <summary>Seconds since Reset, advanced by NewFrame.</summary>
    public static float Now { get; private set; }
    public static float Dt { get; private set; }
    static int frame;

    /// <summary>While it returns true, no new step starts (the game: "the combat is over").</summary>
    public static Func<bool> Halt = () => false;

    public static void Reset()
    {
        Now = 0;
        nodes.Clear();
        looks.Clear();
        floats.Clear();
        foreach (var l in layers) l.Clear();
    }

    public static void NewFrame(float dt)
    {
        Dt = dt;
        Now += dt;
        frame++;
        stack.Clear();
        stack.Add(new Level { Id = Root, Name = "" });
        waitingAt = null;
        foreach (var l in layers) l.Clear();
        floats.RemoveAll(f => Now - f.Born >= FloatLife);
    }

    /// <summary>Forgets every step and animation value nobody reached this frame.</summary>
    public static void EndFrame()
    {
        Forget(nodes);
        Forget(looks);
    }

    static void Forget<K, V>(Dictionary<K, V> storage) where K : notnull where V : Kept
    {
        var stale = new List<K>();
        foreach (var (key, value) in storage)
            if (value.Frame != frame)
                stale.Add(key);
        foreach (var key in stale)
            storage.Remove(key);
    }

    // =====================================================================
    // IDs: a stack of hashes, like ImGui's
    // =====================================================================

    sealed class Level
    {
        public ulong Id;
        public string Name = "";
        public int Auto;        // counter for the steps without a label of their own (Step)
        public Node? Node;      // the section or popup this level belongs to (End, CloseCurrentPopup)
    }

    const ulong Root = 14695981039346656037UL;
    static readonly List<Level> stack = new();
    static Level Top => stack[^1];

    static ulong Hash(ulong seed, string s)
    {
        ulong h = seed;
        foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
        return h;
    }

    static ulong Hash(ulong seed, string s, int i)
    {
        ulong h = Hash(seed, s) ^ ((ulong)i + 0x9E3779B97F4A7C15UL + (seed << 6) + (seed >> 2));
        return h * 1099511628211UL;
    }

    public static void PushID(string name) => stack.Add(new Level { Id = Hash(Top.Id, name), Name = name });
    public static void PushID(string name, int i) => stack.Add(new Level { Id = Hash(Top.Id, name, i), Name = $"{name} {i}" });
    public static void PopID() => stack.RemoveAt(stack.Count - 1);

    /// <summary>Pushes a step's own ID: what runs under it belongs to that step (a hit's reactions).</summary>
    public static void PushID(Node node, string name) => stack.Add(new Level { Id = node.Id, Name = name, Node = node });

    // =====================================================================
    // Steps: the storage of the flow
    // =====================================================================

    /// <summary>What Im remembers about one step of the flow, by ID.</summary>
    public sealed class Node : Kept
    {
        public ulong Id;
        public float Start = -1;    // when the flow first reached it (-1: not yet)
        public float Duration;      // Step: its pause
        public bool Done;           // Once, Latch, sections
        public bool Open;           // popups
        public bool Skipped;        // Step: nothing happened (dead target...): no follow-up
        public object? Value;       // anything the step needs to remember (Slot, chosen target...)
    }

    static readonly Dictionary<ulong, Node> nodes = new();

    static Node Touch(ulong id)
    {
        if (!nodes.TryGetValue(id, out var n))
            nodes[id] = n = new Node { Id = id };
        n.Frame = frame;
        return n;
    }

    public static Node Get(string label) => Touch(Hash(Top.Id, label));
    public static Node Get(string label, int i) => Touch(Hash(Top.Id, label, i));

    /// <summary>A step with no label of its own: numbered in call order within its ID level,
    /// like ImGui's "##" IDs. Fine as long as the calls come in the same order every frame.</summary>
    public static Node Auto(string label) => Touch(Hash(Top.Id, label, Top.Auto++));

    /// <summary>True the first time the flow reaches it, false after.</summary>
    public static bool Once(string label) => Once(Get(label));
    public static bool Once(string label, int i) => Once(Get(label, i));

    static bool Once(Node n)
    {
        if (n.Done) return false;
        n.Done = true;
        return true;
    }

    /// <summary>Seconds since the flow first reached this point.</summary>
    public static float Elapsed(string label)
    {
        var n = Get(label);
        if (n.Start < 0) n.Start = Now;
        return Now - n.Start;
    }

    /// <summary>True once `seconds` have passed since the flow first reached it.
    /// t goes from 0 to 1 meanwhile (for fades).</summary>
    public static bool Wait(string label, float seconds, out float t)
    {
        float e = Elapsed(label);
        t = seconds <= 0 ? 1 : Math.Clamp(e / seconds, 0, 1);
        if (e >= seconds) return true;
        Waiting(label);
        return false;
    }

    public static bool Wait(string label, float seconds) => Wait(label, seconds, out _);

    /// <summary>False until the condition is true once, then true for good.</summary>
    public static bool Latch(string label, bool condition)
    {
        var n = Get(label);
        n.Done |= condition;
        return n.Done;
    }

    /// <summary>An object of your own, kept by ID (like ImGui::GetStateStorage).</summary>
    public static T Slot<T>(string label) where T : class, new() => (T)(Get(label).Value ??= new T());

    /// <summary>A section: false (skip it) once it has reached its End. Pushes its ID.</summary>
    public static bool Begin(string label) => Begin(Get(label), label);
    public static bool Begin(string label, int i) => Begin(Get(label, i), $"{label} {i}");

    static bool Begin(Node n, string name)
    {
        if (n.Done) return false;
        stack.Add(new Level { Id = n.Id, Name = name, Node = n });
        return true;
    }

    /// <summary>The section is finished: from now on Begin skips it, and what was inside is forgotten.</summary>
    public static void End()
    {
        Top.Node!.Done = true;
        PopID();
    }

    /// <summary>One effect: `begin` runs the first frame (it returns the pause that
    /// follows, or a negative number when nothing happened), then the step lasts
    /// that pause. No step starts while Halt() is true.</summary>
    public static bool Step(string label, Func<Node, float> begin, out Node node)
    {
        node = Auto(label);
        if (node.Start < 0)
        {
            if (Halt())
            {
                Waiting(label);
                return false;
            }
            float pause = begin(node);
            node.Start = Now;
            node.Skipped = pause < 0;
            node.Duration = Math.Max(0, pause);
        }
        if (Now - node.Start >= node.Duration) return true;
        Waiting(label);
        return false;
    }

    // ---- Where the flow stopped this frame (debug line) -------------------

    static string? waitingAt;

    /// <summary>Records the first unfinished step of the frame (the flow stops there).</summary>
    public static void Waiting(string label) =>
        waitingAt ??= string.Join(" > ", stack.Skip(1).Select(l => l.Name).Append(label));

    public static string WaitingAt => waitingAt ?? "";

    // =====================================================================
    // Popups (their open state is a step like any other, kept by ID)
    // =====================================================================

    public static void OpenPopup(string label) => Get(label).Open = true;
    public static bool IsPopupOpen(string label) => Get(label).Open;

    public static bool BeginPopupModal(string label)
    {
        var n = Get(label);
        if (!n.Open) return false;
        stack.Add(new Level { Id = n.Id, Name = label, Node = n });
        return true;
    }

    public static void CloseCurrentPopup() => Top.Node!.Open = false;
    public static void EndPopup() => PopID();

    // =====================================================================
    // Draw list, in layers: submitted in any order, rendered after the frame
    // =====================================================================

    public enum Layer { World, Hud, Flying, Hand, HandTop, Play, Arrow, Floats, Info, Banner, Modal, Fade }

    static readonly List<Action>[] layers =
        Enum.GetValues<Layer>().Select(_ => new List<Action>()).ToArray();

    public static void Add(Layer layer, Action draw) => layers[(int)layer].Add(draw);

    /// <summary>Draws the frame: the World layer with screen shake, the others on top.</summary>
    public static void Render(float screenShake)
    {
        Visuals.BeginWorld(screenShake);
        foreach (var draw in layers[(int)Layer.World]) draw();
        Visuals.EndWorld();

        Visuals.BeginScreen();
        for (int i = 1; i < layers.Length; i++)
        {
            if (i == (int)Layer.Floats)
                foreach (var f in floats)
                {
                    float age = Now - f.Born;
                    Visuals.DrawFloatingText(f.Pos - new Vector2(0, age * 45), f.Text, f.Color, f.Size, age, FloatLife);
                }
            foreach (var draw in layers[i]) draw();
        }
        Visuals.EndScreen();
    }

    // ---- Floating texts: fire and forget ------------------------------------

    sealed record Floater(Vector2 Pos, string Text, Color Color, float Size, float Born);
    const float FloatLife = 1.1f;
    static readonly List<Floater> floats = new();

    public static void FloatText(Vector2 pos, string text, Color color, float size = 28) =>
        floats.Add(new Floater(pos, text, color, size, Now));

    // =====================================================================
    // Animation values, kept by (name, object) while asked for every frame
    // =====================================================================

    public readonly record struct Pose(Vector2 Pos, float Rot, float Scale);

    sealed class Look : Kept
    {
        public bool Set;
        public float F;
        public Pose Pose;
        public float Fired = float.NaN;
    }

    static readonly Dictionary<(string, object?), Look> looks = new();

    static Look L(string name, object? who)
    {
        if (!looks.TryGetValue((name, who), out var l))
            looks[(name, who)] = l = new Look();
        l.Frame = frame;
        return l;
    }

    /// <summary>A value that follows its target smoothly (starts at the target).</summary>
    public static float Follow(string name, object? who, float target, float speed)
    {
        var l = L(name, who);
        l.F = l.Set ? Visuals.Damp(l.F, target, speed, Dt) : target;
        l.Set = true;
        return l.F;
    }

    /// <summary>A pose that follows its target smoothly (starts at `from`).</summary>
    public static Pose Follow(string name, object who, Pose target, float speed, Pose from)
    {
        var l = L(name, who);
        var p = l.Set ? l.Pose : from;
        l.Pose = new Pose(Visuals.Damp(p.Pos, target.Pos, speed, Dt),
                          Visuals.Damp(p.Rot, target.Rot, speed, Dt),
                          Visuals.Damp(p.Scale, target.Scale, speed, Dt));
        l.Set = true;
        return l.Pose;
    }

    /// <summary>Where a pose is now (fallback if it has none).</summary>
    public static Pose Where(string name, object who, Pose fallback)
    {
        var l = L(name, who);
        return l.Set ? l.Pose : fallback;
    }

    public static void Place(string name, object who, Pose pose)
    {
        var l = L(name, who);
        l.Pose = pose;
        l.Set = true;
    }

    /// <summary>Starts a one-shot animation (hit flash, pulse, lunge...).</summary>
    public static void Fire(string name, object? who) => L(name, who).Fired = Now;

    /// <summary>Seconds since Fire (infinity if never fired).</summary>
    public static float Since(string name, object? who)
    {
        float fired = L(name, who).Fired;
        return float.IsNaN(fired) ? float.PositiveInfinity : Now - fired;
    }

    /// <summary>1 right after Fire, down to 0 over the duration.</summary>
    public static float Pulse(string name, object? who, float duration) =>
        Math.Max(0, 1 - Since(name, who) / duration);

    /// <summary>0 until Fire, then up to 1 over the duration, and stays at 1.</summary>
    public static float Progress(string name, object? who, float duration)
    {
        float s = Since(name, who);
        return float.IsPositiveInfinity(s) ? 0 : Math.Min(1, s / duration);
    }

    /// <summary>0..1 during the duration after Fire, 0 otherwise (lunges).</summary>
    public static float Run(string name, object? who, float duration)
    {
        float s = Since(name, who);
        return s < duration ? s / duration : 0;
    }

    /// <summary>Seconds the condition has been true without interruption.</summary>
    public static float Timer(string name, object? who, bool running)
    {
        var l = L(name, who);
        l.F = running ? l.F + Dt : 0;
        return l.F;
    }

    /// <summary>Raises a value to at least `amount` (screen shake).</summary>
    public static void Kick(string name, object? who, float amount)
    {
        var l = L(name, who);
        l.F = Math.Max(l.F, amount);
    }

    /// <summary>A value that goes back to 0 smoothly.</summary>
    public static float Decay(string name, object? who, float speed)
    {
        var l = L(name, who);
        l.F = Visuals.Damp(l.F, 0, speed, Dt);
        return l.F;
    }
}

/// <summary>
/// Immediate implementation of SPEC.md: the code looks like calls to an
/// immediate-mode API (see <see cref="Im"/>). Every frame, Update calls
/// Flow() from the top, then Scene():
///
/// - Flow() is the whole combat, written top to bottom like a script of
///   Im.Once / Im.Wait / Im.Begin. It is re-run every frame: what is finished
///   is passed through, the first unfinished step ends the frame. The player's
///   choices are widgets (the hand, the End Turn button) and modal popups
///   (targeting, Fling's choice), called where the flow waits for them.
/// - Scene() submits everything else to the draw list. It reads the game's
///   data, which is plain data: no animation field at all. Flashes, pulses,
///   card positions, displayed HP... are Im.Follow / Im.Fire / Im.Pulse values
///   keyed by (name, object).
///
/// Cards and enemies call the effect functions of this class
/// (GameplayImmediate.Hit, Block...), in their region, every frame from the
/// top, until all of them return true.
/// </summary>
public static class GameplayImmediate
{
    // =====================================================================
    // The game's data: plain data, nothing about time or animation
    // =====================================================================

    public class Fighter
    {
        public int Hp, MaxHp, Block, Strength, Weak, Vulnerable;
        public bool Dead => Hp <= 0;
        public virtual Vector2 Anchor => Visuals.PlayerHome;

        public ref int Status(StatusKind kind)
        {
            if (kind == StatusKind.Weak) return ref Weak;
            if (kind == StatusKind.Vulnerable) return ref Vulnerable;
            return ref Strength;
        }
    }

    public sealed class Foe : Fighter
    {
        public Enemy Kind = null!;
        public Vector2 Home;
        public int Index, Turn;
        public Intent Intent;
        public override Vector2 Anchor => Home;
    }

    /// <summary>The player's choice for one play: a card and its target, or End Turn (Card null).</summary>
    sealed class Pick
    {
        public bool Done;
        public Card? Card;
        public Foe? Target;
    }

    sealed record Flight(Card Card, Im.Pose From, float Born);
    sealed record Stats(int Hp, int Block, int Strength, int Weak, int Vulnerable, Intent Intent, int Turn);
    sealed record Snapshot(Card[] Hand, Card[] DrawPile, Card[] Discard, int Energy, Stats Hero, Stats[] Foes, int Seed);

    static readonly Fighter Hero = new();
    static List<Foe> foes = new();
    static readonly List<Card> deck = new(), drawPile = new(), discard = new(), hand = new();
    static readonly List<Flight> flights = new();       // cards flying to the discard pile
    static readonly Stack<Snapshot> undo = new();
    static Random rng = new();
    static int combat, combatId, turn, round, plays, energy;
    static Card? playing;                                 // the card in the middle of the screen
    static string bannerText = "";

    // Who acts and on whom, for the effect functions (like ImGui's current window).
    static Fighter self = Hero;
    static Fighter? target;

    // What the widgets told each other this frame (reset every frame).
    static bool handSubmitted, endTurnSubmitted, targetingHint, discardHint;
    static Foe? aimed;
    static float screenShake;

    static bool Over => Hero.Dead || foes.All(f => f.Dead);

    static readonly Im.Pose DrawPose = new(Visuals.DrawPilePos, 0, 0.4f);
    static readonly Im.Pose DiscardPose = new(Visuals.DiscardPilePos, 20, 0.35f);

    // =====================================================================
    // Entry points called by Program
    // =====================================================================

    public static void Init()
    {
        Im.Reset();
        Im.Halt = () => Over;
        rng = new Random();
        NewRun();
        StartCombat();
    }

    public static void Update(float dt)
    {
        Im.NewFrame(dt);
        handSubmitted = endTurnSubmitted = targetingHint = discardHint = false;
        aimed = null;
        Flow();
        Scene();
        Im.EndFrame();
    }

    public static void Draw() => Im.Render(screenShake);

    // =====================================================================
    // The flow: the whole combat, called every frame from the top
    // =====================================================================

    static void Flow()
    {
        Im.PushID("combat", combatId);
        if (Over)
        {
            EndScreen();
            return;
        }
        if (!Intro()) return;
        while (true)
        {
            Im.PushID("round", round);
            if (!PlayerTurn()) return;
            if (!EnemyTurn()) return;
            Im.PopID();
            round++; // the next round has new IDs: everything of this one is forgotten
        }
    }

    static bool Intro()
    {
        if (!Im.Begin("intro")) return true;
        if (!Im.Wait("fade in", 0.5f, out float f))
        {
            Fade(1 - f);
            return false;
        }
        if (Im.Once("banner"))
            Banner($"Combat {combat}");
        float t = Im.Elapsed("drop");
        for (int i = 0; i < foes.Count; i++)
            if (t >= i * 0.2f && Im.Once("drop", i))
                Im.Fire("spawn", foes[i]);
        if (t < 1.3f)
        {
            Im.Waiting("banner");
            return false;
        }
        Im.End();
        return true;
    }

    static bool PlayerTurn()
    {
        if (!Im.Begin("player turn")) return true;
        if (Im.Once("start"))
        {
            turn++;
            Hero.Block = 0;
            energy = Rules.MaxEnergy;
            Im.Fire("pulse", "energy");
            Banner("Your Turn");
            undo.Clear(); // undo never crosses a turn
            plays = 0;
        }
        if (!Im.Wait("pause", 0.6f)) return false;
        for (int i = 0; i < Rules.HandSize; i++)
        {
            Im.PushID("draw", i);
            if (!DrawCard()) return false;
            Im.PopID();
        }

        while (true)
        {
            Im.PushID("play", plays);
            var pick = Im.Slot<Pick>("pick");
            if (!pick.Done)
            {
                ChooseWindow(pick);
                if (!pick.Done)
                {
                    Im.Waiting(Im.IsPopupOpen("targeting") ? "targeting" : "choose");
                    return false;
                }
            }
            if (pick.Card == null) // End Turn
            {
                Im.PopID();
                break;
            }
            if (!PlayCard(pick)) return false;
            Im.PopID();
            plays++;
        }

        if (Im.Once("end"))
        {
            Hero.Weak = Math.Max(0, Hero.Weak - 1);
            Hero.Vulnerable = Math.Max(0, Hero.Vulnerable - 1);
        }
        // One step per card left: the ID is the hand size, so discarding the
        // card moves the flow on to a new step by itself.
        while (hand.Count > 0)
        {
            Im.PushID("discard", hand.Count);
            if (!Im.Wait("gap", 0.06f)) return false;
            var card = hand[^1];
            hand.RemoveAt(hand.Count - 1);
            Discard(card);
            Im.PopID();
        }
        Im.End();
        return true;
    }

    /// <summary>The player's choice, while it is awaited: hand, End Turn, undo, targeting popup.</summary>
    static void ChooseWindow(Pick pick)
    {
        bool targeting = Im.IsPopupOpen("targeting");
        var clicked = Hand(targeting ? HandMode.Frozen : HandMode.Choose, pick.Card);
        bool endTurn = EndTurnButton(enabled: !targeting) || (!targeting && Input.KeyPressed(KeyboardKey.E));
        if (endTurn)
        {
            pick.Done = true;
            return;
        }
        if (!targeting && Input.KeyPressed(KeyboardKey.Z) && undo.Count > 0)
        {
            Restore(undo.Pop());
            return;
        }
        if (clicked != null)
        {
            if (clicked.Cost > energy)
                Refuse(clicked);
            else if (clicked.Target == CardTarget.Enemy)
            {
                pick.Card = clicked;
                Im.OpenPopup("targeting"); // from the next frame: not the click that picked the card
            }
            else
            {
                pick.Card = clicked;
                pick.Done = true;
            }
            return;
        }

        if (Im.BeginPopupModal("targeting"))
        {
            targetingHint = true;
            aimed = FoeAt(Input.Mouse);
            var card = Im.Where("card", pick.Card!, DrawPose);
            var from = card.Pos - new Vector2(0, Visuals.CardH * card.Scale / 2);
            var (to, onEnemy) = (Input.Mouse, aimed != null);
            Im.Add(Im.Layer.Arrow, () => Visuals.DrawTargetingArrow(from, to, onEnemy));

            if (Input.RightPressed || Input.KeyPressed(KeyboardKey.Escape))
            {
                pick.Card = null;
                Im.CloseCurrentPopup();
            }
            else if (Input.LeftPressed)
            {
                if (aimed != null)
                {
                    pick.Target = aimed;
                    pick.Done = true;
                }
                else
                    pick.Card = null; // clicked elsewhere: cancel
                Im.CloseCurrentPopup();
            }
            Im.EndPopup();
        }
    }

    static bool PlayCard(Pick pick)
    {
        if (!Im.Begin("card")) return true;
        var card = pick.Card!;
        if (Im.Once("pay"))
        {
            undo.Push(Save());
            energy -= card.Cost;
            Im.Fire("pulse", "energy");
            hand.Remove(card);
            playing = card; // Scene moves it to the middle of the screen
        }
        if (!Im.Wait("to center", 0.22f)) return false;
        (self, target) = (Hero, pick.Target);
        if (!card.PlayImmediate()) return false; // the card's own effects, in its file
        playing = null;
        Discard(card);
        Im.End();
        return true;
    }

    static bool EnemyTurn()
    {
        if (!Im.Begin("enemy turn")) return true;
        if (Im.Once("start"))
        {
            Banner("Enemy Turn");
            foreach (var foe in foes)
                foe.Block = 0;
        }
        if (!Im.Wait("pause", 0.9f)) return false;

        for (int i = 0; i < foes.Count; i++)
        {
            var foe = foes[i];
            if (foe.Dead || !Im.Begin("foe", i)) continue;
            if (Im.Once("lunge"))
                Im.Fire("lunge", foe);
            if (!Im.Wait("windup", 0.2f)) return false;
            (self, target) = (foe, Hero);
            if (!foe.Kind.ActImmediate(foe.Intent)) return false; // the enemy's own effects, in its file
            Im.End();
        }

        if (Im.Once("tick"))
            foreach (var foe in foes.Where(f => !f.Dead))
            {
                foe.Weak = Math.Max(0, foe.Weak - 1);
                foe.Vulnerable = Math.Max(0, foe.Vulnerable - 1);
                foe.Turn++;
                foe.Intent = foe.Kind.NextIntent(foe.Turn, rng);
                Im.Fire("intent", foe);
            }
        if (!Im.Wait("end", 0.4f)) return false;
        Im.End();
        return true;
    }

    static void EndScreen()
    {
        Im.PushID("end");
        if (Im.Once("cleanup"))
        {
            // The combat may end in the middle of a card: its steps are simply
            // no longer reached (and forgotten); only the card is put away.
            if (playing != null)
                Discard(playing);
            playing = null;
            undo.Clear();
        }
        bool won = !Hero.Dead;
        float t = Im.Elapsed("screen");
        Im.Add(Im.Layer.Modal, () => Visuals.DrawEndScreen(won, t));
        if (!Im.Latch("click", t >= 1 && Input.LeftPressed))
        {
            Im.Waiting("click");
            return;
        }
        if (!Im.Wait("fade out", 0.5f, out float f))
        {
            Fade(f);
            return;
        }
        if (!won)
            NewRun();
        StartCombat(); // new combat ID: next frame, the flow starts over from the top
        Fade(1);
    }

    // ---- Setup -------------------------------------------------------------

    static void NewRun()
    {
        Hero.MaxHp = Hero.Hp = Rules.StartHp;
        deck.Clear();
        for (int i = 0; i < Rules.DeckSize; i++)
            deck.Add(Card.All[rng.Next(Card.All.Length)]());
        combat = 0;
    }

    static void StartCombat()
    {
        combat++;
        combatId++;
        turn = round = plays = 0;
        energy = Rules.MaxEnergy;
        Hero.Block = Hero.Strength = Hero.Weak = Hero.Vulnerable = 0;
        hand.Clear();
        discard.Clear();
        flights.Clear();
        undo.Clear();
        playing = null;
        drawPile.Clear();
        drawPile.AddRange(deck.OrderBy(_ => rng.Next()));

        int count = rng.Next(2, 4);
        var homes = Visuals.EnemyHomes(count);
        foes = new List<Foe>();
        for (int i = 0; i < count; i++)
        {
            var kind = Enemy.All[rng.Next(Enemy.All.Length)]();
            int hp = rng.Next(kind.MinHp, kind.MaxHpRoll + 1);
            foes.Add(new Foe { Kind = kind, Home = homes[i], Index = i, Hp = hp, MaxHp = hp, Intent = kind.NextIntent(0, rng) });
        }
    }

    // =====================================================================
    // Effects: what cards and enemies call, in their region, every frame
    // until they all return true. Each one is a step: it happens the first
    // frame it is reached, then holds the flow for its pause. An effect on,
    // or from, a dead enemy happens at once, without pause.
    // The source is the card's player or the acting enemy; the target is the
    // card's enemy, or the player for an enemy.
    // =====================================================================

    /// <summary>One hit of the source on the target. Then the target's reaction (thorns).</summary>
    public static bool Hit(int damage)
    {
        var (attacker, defender) = (self, target);
        if (!Im.Step("Hit", _ =>
        {
            if (defender == null || defender.Dead || attacker.Dead) return -1;
            if (attacker == Hero) Im.Fire("lunge", Hero);
            Strike(attacker, defender, damage);
            return attacker == Hero ? 0.25f : 0.3f;
        }, out var step)) return false;
        return step.Skipped || React(step, defender as Foe, 0);
    }

    /// <summary>The player hits every living enemy at once, then each one reacts, left to right.</summary>
    public static bool HitAll(int damage)
    {
        if (!Im.Step("HitAll", node =>
        {
            var hit = foes.Where(f => !f.Dead).ToArray();
            if (hit.Length == 0) return -1;
            Im.Fire("lunge", Hero);
            foreach (var foe in hit)
                Strike(Hero, foe, damage);
            node.Value = hit;
            return 0.3f;
        }, out var step)) return false;
        if (step.Skipped) return true;
        var targets = (Foe[])step.Value!;
        for (int i = 0; i < targets.Length; i++)
            if (!React(step, targets[i], i)) return false;
        return true;
    }

    /// <summary>The player hits a living enemy picked at random when the step starts.</summary>
    public static bool HitRandom(int damage)
    {
        if (!Im.Step("HitRandom", node =>
        {
            var living = foes.Where(f => !f.Dead).ToList();
            if (living.Count == 0) return -1;
            var foe = living[rng.Next(living.Count)];
            Im.Fire("lunge", Hero);
            Strike(Hero, foe, damage);
            node.Value = foe;
            return 0.2f;
        }, out var step)) return false;
        return step.Skipped || React(step, (Foe)step.Value!, 0);
    }

    /// <summary>The enemy's reaction to a hit it took, under the hit's own ID.</summary>
    static bool React(Im.Node hit, Foe? foe, int i)
    {
        if (foe == null) return true;
        Im.PushID(hit, "reaction");
        Im.PushID("foe", i);
        var saved = (self, target);
        (self, target) = (foe, Hero);
        bool done = foe.Kind.OnHitImmediate();
        (self, target) = saved;
        Im.PopID();
        Im.PopID();
        return done;
    }

    /// <summary>Thorns: the source (a Bramble, even dead) pricks the player.
    /// Block absorbs it; statuses do not change it.</summary>
    public static bool Thorns(int damage) => Im.Step("Thorns", _ =>
    {
        TakeDamage(Hero, damage);
        Im.FloatText(Hero.Anchor + new Vector2(0, -120), "Thorns", new Color(200, 230, 140, 255), 26);
        return 0.2f;
    }, out _);

    /// <summary>The source gains Block.</summary>
    public static bool Block(int amount)
    {
        var who = self;
        return Im.Step("Block", _ =>
        {
            if (who.Dead) return -1;
            who.Block += amount;
            FloatAt(who, $"+{amount} Block", new Color(120, 180, 255, 255));
            return who == Hero ? 0.15f : 0.25f;
        }, out _);
    }

    /// <summary>The target gets a status.</summary>
    public static bool Apply(StatusKind kind, int amount)
    {
        var (source, who) = (self, target);
        return Im.Step("Apply", _ =>
        {
            if (who == null || who.Dead || source.Dead) return -1;
            AddStatus(who, kind, amount);
            return 0.15f;
        }, out _);
    }

    /// <summary>The source gets a status (Warm Up: Strength).</summary>
    public static bool Gain(StatusKind kind, int amount)
    {
        var who = self;
        return Im.Step("Gain", _ =>
        {
            if (who.Dead) return -1;
            AddStatus(who, kind, amount);
            return 0.15f;
        }, out _);
    }

    /// <summary>Every living enemy gets a status (Shaman's Buff).</summary>
    public static bool GainAllEnemies(StatusKind kind, int amount)
    {
        var source = self;
        return Im.Step("GainAllEnemies", _ =>
        {
            if (source.Dead) return -1;
            foreach (var foe in foes.Where(f => !f.Dead))
                AddStatus(foe, kind, amount);
            return 0.3f;
        }, out _);
    }

    public static bool GainEnergy(int amount) => Im.Step("GainEnergy", _ =>
    {
        energy += amount;
        Im.Fire("pulse", "energy");
        Im.FloatText(Visuals.EnergyPos + new Vector2(0, -70), $"+{amount} Energy", new Color(255, 190, 80, 255));
        return 0.15f;
    }, out _);

    /// <summary>The player loses HP (not a hit: Block does not absorb it).</summary>
    public static bool LoseHp(int amount) => Im.Step("LoseHp", _ =>
    {
        Hero.Hp = Math.Max(0, Hero.Hp - amount);
        Im.Fire("hit", Hero);
        FloatAt(Hero, $"-{amount}", new Color(255, 90, 90, 255));
        return 0.2f;
    }, out _);

    public static bool Shout(string text)
    {
        var who = self;
        return Im.Step("Shout", _ =>
        {
            if (who.Dead) return -1;
            FloatAt(who, text, new Color(255, 220, 120, 255));
            return 0.4f;
        }, out _);
    }

    /// <summary>The player draws one card.</summary>
    public static bool DrawCard() => Im.Step("DrawCard", _ =>
    {
        if (hand.Count >= Rules.MaxHand)
        {
            Im.FloatText(Visuals.PlayPos + new Vector2(0, 150), "Hand is full", Color.White);
            return 0.12f;
        }
        if (drawPile.Count == 0)
        {
            if (discard.Count == 0) return -1;
            drawPile.AddRange(discard.OrderBy(_ => rng.Next()));
            discard.Clear();
            flights.Clear();
            Im.FloatText(Visuals.DrawPilePos + new Vector2(30, -80), "Shuffle!", Color.White);
            Im.Fire("pulse", "discard");
        }
        hand.Add(drawPile[^1]);
        drawPile.RemoveAt(drawPile.Count - 1);
        Im.Fire("pulse", "draw");
        return 0.12f;
    }, out _);

    /// <summary>Fling: a modal popup asks for a hand card (no cancel), which is discarded.
    /// chosen: that card, or null if the hand was empty.</summary>
    public static bool ChooseDiscard(out Card? chosen)
    {
        var node = Im.Auto("ChooseDiscard");
        if (node.Start < 0)
        {
            if (Im.Halt())
            {
                chosen = null;
                Im.Waiting("ChooseDiscard");
                return false;
            }
            if (hand.Count > 0)
            {
                Im.PushID(node, "ChooseDiscard");
                if (Im.Once("open"))
                    Im.OpenPopup("discard");
                if (Im.BeginPopupModal("discard"))
                {
                    discardHint = true;
                    var card = Hand(HandMode.Pick);
                    if (card != null)
                    {
                        hand.Remove(card);
                        Discard(card);
                        node.Value = card;
                        node.Duration = 0.15f;
                        Im.CloseCurrentPopup();
                    }
                    Im.EndPopup();
                }
                Im.PopID();
                if (node.Value == null)
                {
                    chosen = null;
                    Im.Waiting("ChooseDiscard");
                    return false;
                }
            }
            node.Start = Im.Now;
        }
        chosen = node.Value as Card;
        if (Im.Now - node.Start >= node.Duration) return true;
        Im.Waiting("ChooseDiscard");
        return false;
    }

    // ---- Instant helpers --------------------------------------------------

    static void Strike(Fighter attacker, Fighter defender, int baseDamage) =>
        TakeDamage(defender, Rules.Damage(baseDamage, attacker.Strength, attacker.Weak > 0, defender.Vulnerable > 0));

    /// <summary>Damage already computed: Block first, then HP; hit feedback.</summary>
    static void TakeDamage(Fighter defender, int damage)
    {
        int absorbed = Math.Min(defender.Block, damage);
        defender.Block -= absorbed;
        int lost = Math.Min(defender.Hp, damage - absorbed);
        defender.Hp -= lost;
        Im.Fire("hit", defender);
        FloatAt(defender, lost > 0 ? $"-{lost}" : "Blocked", lost > 0 ? new Color(255, 90, 90, 255) : new Color(170, 200, 255, 255), 36);
        Im.Kick("screen shake", null, lost >= 12 ? 14 : lost > 0 ? 7 : 3);
    }

    static void AddStatus(Fighter who, StatusKind kind, int amount)
    {
        who.Status(kind) += amount;
        FloatAt(who, $"+{amount} {kind}", Visuals.StatusColor(kind));
        if (who is Foe foe)
            Im.Fire("intent", foe);
    }

    /// <summary>Puts a card on the discard pile; it is drawn flying until it lands.</summary>
    static void Discard(Card card)
    {
        discard.Add(card);
        flights.Add(new Flight(card, Im.Where("card", card, DrawPose), Im.Now));
    }

    static void Refuse(Card card)
    {
        Im.Fire("refuse", card);
        var pos = Im.Where("card", card, DrawPose).Pos;
        Im.FloatText(pos + new Vector2(0, -150), "Not enough energy", new Color(255, 120, 110, 255), 24);
    }

    static void Banner(string text)
    {
        bannerText = text;
        Im.Fire("banner", null);
    }

    static void Fade(float alpha) => Im.Add(Im.Layer.Fade, () => Visuals.DrawFade(alpha));

    static void FloatAt(Fighter f, string text, Color color, float size = 28) =>
        Im.FloatText(f.Anchor + new Vector2(Game.Rng.Next(-20, 21), -70), text, color, size);

    static Foe? FoeAt(Vector2 mouse) => foes.FirstOrDefault(f => !f.Dead && Visuals.EnemyHitTest(mouse, f.Home));

    // ---- Undo (SPEC.md section 10) ------------------------------------------

    /// <summary>Saved just before a card is played. The random generator is
    /// reseeded from the snapshot so a replayed card draws the same numbers.</summary>
    static Snapshot Save()
    {
        int seed = rng.Next();
        rng = new Random(seed);
        static Stats Of(Fighter f) => f is Foe e
            ? new(e.Hp, e.Block, e.Strength, e.Weak, e.Vulnerable, e.Intent, e.Turn)
            : new(f.Hp, f.Block, f.Strength, f.Weak, f.Vulnerable, default, 0);
        return new Snapshot(hand.ToArray(), drawPile.ToArray(), discard.ToArray(), energy,
                            Of(Hero), foes.Select(Of).ToArray(), seed);
    }

    static void Restore(Snapshot s)
    {
        foreach (var card in s.Hand.Except(hand))
            Im.Place("card", card, DiscardPose); // back from the discard pile
        flights.Clear();
        hand.Clear(); hand.AddRange(s.Hand);
        drawPile.Clear(); drawPile.AddRange(s.DrawPile);
        discard.Clear(); discard.AddRange(s.Discard);
        energy = s.Energy;
        Load(Hero, s.Hero);
        for (int i = 0; i < foes.Count; i++)
        {
            Load(foes[i], s.Foes[i]);
            foes[i].Intent = s.Foes[i].Intent;
            foes[i].Turn = s.Foes[i].Turn;
        }
        rng = new Random(s.Seed);
        Im.Fire("pulse", "energy");
        Im.FloatText(Visuals.PlayPos + new Vector2(0, 150), "Undo", Color.White);

        static void Load(Fighter f, Stats st) =>
            (f.Hp, f.Block, f.Strength, f.Weak, f.Vulnerable) = (st.Hp, st.Block, st.Strength, st.Weak, st.Vulnerable);
    }

    // =====================================================================
    // Widgets: each one draws (into the draw list) and returns the interaction
    // =====================================================================

    enum HandMode { Display, Choose, Frozen, Pick }

    /// <summary>The hand. Choose: hover raises, affordable cards glow. Pick: hover
    /// raises (Fling). Frozen: only `raised` is up (targeting). Display: no input.
    /// Returns the card clicked this frame, if any. Submitted once per frame;
    /// Scene shows it in Display mode if the flow did not ask for it.</summary>
    static Card? Hand(HandMode mode, Card? raised = null)
    {
        handSubmitted = true;
        int n = hand.Count;
        int hovered = mode is HandMode.Choose or HandMode.Pick ? Visuals.HandCardAt(Input.Mouse, n) : -1;
        int e = energy;
        for (int i = 0; i < n; i++)
        {
            var card = hand[i];
            bool up = i == hovered || card == raised;
            Im.Pose goal;
            if (up)
            {
                var (p, r, s) = Visuals.RaisedLayout(i, n);
                goal = new Im.Pose(p, r, s);
            }
            else
            {
                var (p, r) = Visuals.HandLayout(i, n);
                goal = new Im.Pose(p, r, 1);
            }
            var pose = Im.Follow("card", card, goal, up ? 25 : 12, DrawPose);
            float shake = Im.Pulse("refuse", card, 0.4f);
            bool glow = (mode == HandMode.Choose && card.Cost <= e) || card == raised;
            Im.Add(up ? Im.Layer.HandTop : Im.Layer.Hand,
                   () => Visuals.DrawCard(card, pose.Pos, pose.Rot, pose.Scale, shake, 1, glow, e));
        }
        return Input.LeftPressed && hovered >= 0 ? hand[hovered] : null;
    }

    /// <summary>The End Turn button: true when clicked (only when enabled).</summary>
    static bool EndTurnButton(bool enabled)
    {
        endTurnSubmitted = true;
        bool hovered = enabled && Raylib.CheckCollisionPointRec(Input.Mouse, Visuals.EndTurnButton);
        bool glow = enabled && !hand.Any(c => c.Cost <= energy);
        Im.Add(Im.Layer.Hud, () => Visuals.DrawEndTurnButton(enabled, hovered, glow));
        return hovered && Input.LeftPressed;
    }

    // =====================================================================
    // Scene: everything the flow did not draw, from the data and Im's values
    // =====================================================================

    static void Scene()
    {
        screenShake = Im.Decay("screen shake", null, 10);

        // Player
        var h = (Hero.Hp, Hero.MaxHp, Hero.Block, Hero.Strength, Hero.Weak, Hero.Vulnerable);
        float heroHp = Im.Follow("hp", Hero, Hero.Hp, 4);
        float flash = Im.Pulse("hit", Hero, 0.3f), shake = Im.Pulse("hit", Hero, 0.35f), lunge = Im.Run("lunge", Hero, 0.3f);
        Im.Add(Im.Layer.World, () => Visuals.DrawPlayer(h.Hp, h.MaxHp, heroHp, h.Block, h.Strength, h.Weak, h.Vulnerable, flash, shake, lunge));

        // Enemies
        foreach (var foe in foes)
        {
            var look = new EnemyLook
            {
                Home = foe.Home, Index = foe.Index,
                Hp = foe.Hp, MaxHp = foe.MaxHp, Block = foe.Block,
                Strength = foe.Strength, Weak = foe.Weak, Vulnerable = foe.Vulnerable,
                DisplayHp = Im.Follow("hp", foe, foe.Hp, 4),
                Intent = foe.Intent,
                IntentDamage = Rules.Damage(foe.Intent.Value, foe.Strength, foe.Weak > 0, Hero.Vulnerable > 0),
                IntentPop = Im.Pulse("intent", foe, 0.3f),
                Flash = Im.Pulse("hit", foe, 0.3f),
                HitShake = Im.Pulse("hit", foe, 0.35f),
                LungeT = Im.Run("lunge", foe, 0.4f),
                SpawnT = Im.Progress("spawn", foe, 0.15f),
                DeathT = Math.Min(1, Im.Timer("dead", foe, foe.Dead) / 0.7f),
                Dead = foe.Dead,
                Targeted = foe == aimed,
            };
            var kind = foe.Kind;
            Im.Add(Im.Layer.World, () => Visuals.DrawEnemy(kind, look));
        }

        // Piles and energy. A flying card is counted when it lands.
        for (int i = flights.Count - 1; i >= 0; i--)
        {
            var f = flights[i];
            float t = (Im.Now - f.Born) / 0.3f;
            if (t >= 1)
            {
                flights.RemoveAt(i);
                Im.Fire("pulse", "discard");
                continue;
            }
            float k = Visuals.EaseInOut(t);
            var pos = Vector2.Lerp(f.From.Pos, DiscardPose.Pos, k);
            float rot = Visuals.Lerp(f.From.Rot, DiscardPose.Rot, k), scale = Visuals.Lerp(f.From.Scale, DiscardPose.Scale, k);
            int en = energy;
            Im.Add(Im.Layer.Flying, () => Visuals.DrawCard(f.Card, pos, rot, scale, 0, 1, false, en));
        }
        var piles = (drawPile.Count, discard.Count - flights.Count, Im.Pulse("pulse", "draw", 0.3f), Im.Pulse("pulse", "discard", 0.3f));
        Im.Add(Im.Layer.Hud, () => Visuals.DrawPiles(piles.Item1, piles.Item2, piles.Item3, piles.Item4));
        var power = (energy, Im.Pulse("pulse", "energy", 0.3f));
        Im.Add(Im.Layer.Hud, () => Visuals.DrawEnergy(power.energy, Rules.MaxEnergy, power.Item2));

        // Widgets the flow did not submit this frame, without interaction
        if (!handSubmitted) Hand(HandMode.Display);
        if (!endTurnSubmitted) EndTurnButton(enabled: false);

        // The card being played
        if (playing is { } card)
        {
            var pose = Im.Follow("card", card, new Im.Pose(Visuals.PlayPos, 0, 1.35f), 14, DrawPose);
            int en = energy;
            Im.Add(Im.Layer.Play, () => Visuals.DrawCard(card, pose.Pos, pose.Rot, pose.Scale, 0, 1, true, en));
        }

        // Texts and overlays
        var info = (combat, turn, deck.Count, targetingHint, discardHint, Im.WaitingAt);
        Im.Add(Im.Layer.Info, () =>
        {
            Visuals.DrawTopInfo(info.combat, info.turn, info.Count, info.targetingHint);
            if (info.discardHint)
                Visuals.DrawText("Choose a card to discard", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
            Visuals.DrawDebugLine("step: " + info.WaitingAt);
        });
        var banner = (bannerText, Im.Since("banner", null) / 1.3f);
        Im.Add(Im.Layer.Banner, () => Visuals.DrawBanner(banner.bannerText, banner.Item2));
    }
}
