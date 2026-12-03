using System.Collections;
using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>
/// IteratorYield implementation of SPEC.md: the whole combat loop is written
/// as coroutines, C# iterators that `yield return` what they wait for:
///   yield return null;              wait one frame
///   yield return Wait(0.3f);        wait seconds   (itself a coroutine)
///   yield return Until(() => ...);  wait for a condition
///   yield return SomeRoutine();     run a sub-routine to its end
///   yield return All(a, b);         run routines in parallel, wait for all
///   yield return Race(a, b);        run routines in parallel, the first to finish wins
/// A tiny runner (<see cref="Routine"/>) advances them once per frame.
/// Stopping a routine disposes its iterators, so their `finally` blocks run:
/// that is how a combat that ends in the middle of a card cleans up.
/// Cards and enemy intents are coroutines too (PlayRoutine / IntentRoutine in
/// their own files), built from the effect routines of this class.
/// </summary>
public static class GameplayYield
{
    // =====================================================================
    // Coroutine runner
    // =====================================================================

    /// <summary>
    /// One running coroutine. It keeps a stack of iterators: when an iterator
    /// yields another IEnumerator, that one is pushed and runs (in the same
    /// frame) until it ends, then the parent resumes. Yielding null (or
    /// anything else) ends the frame for this routine.
    /// </summary>
    public sealed class Routine
    {
        readonly Stack<IEnumerator> stack = new();
        public bool Done { get; private set; }

        public Routine(IEnumerator body) => stack.Push(body);

        /// <summary>Advances the routine by one frame.</summary>
        public void Tick()
        {
            while (!Done)
            {
                var top = stack.Peek();
                if (!top.MoveNext())
                {
                    (top as IDisposable)?.Dispose();
                    stack.Pop();
                    Done = stack.Count == 0;
                    continue; // the parent resumes in the same frame
                }
                if (top.Current is IEnumerator child)
                {
                    stack.Push(child); // a sub-routine: starts right now
                    continue;
                }
                return; // null: see you next frame
            }
        }

        /// <summary>Stops the routine: every iterator of the stack is disposed,
        /// innermost first, which runs their pending `finally` blocks.</summary>
        public void Stop()
        {
            if (Done) return;
            Done = true;
            while (stack.Count > 0)
                (stack.Pop() as IDisposable)?.Dispose();
        }

        /// <summary>The chain of routines running, for the debug line.</summary>
        public string Describe() => string.Join(" > ", stack.Reverse().Select(NameOf));

        static string NameOf(IEnumerator e)
        {
            if (e is Parallel p)
                return (p.IsRace ? "Race(" : "All(") + string.Join(" | ", p.Kids.Where(k => !k.Done).Select(k => k.Describe())) + ")";
            // Compiler-generated iterator classes are named "<Method>d__N".
            var type = e.GetType();
            string name = type.Name.StartsWith('<') ? type.Name[1..type.Name.IndexOf('>')] : type.Name;
            var owner = type.DeclaringType;
            return owner is null || owner == typeof(GameplayYield) ? name : $"{owner.Name}.{name}";
        }
    }

    /// <summary>All / Race: an IEnumerator that ticks child routines side by side.
    /// Disposing it (when its parent is stopped) stops all its children.</summary>
    sealed class Parallel : IEnumerator, IDisposable
    {
        public readonly Routine[] Kids;
        public readonly bool IsRace;

        public Parallel(bool race, IEnumerator[] bodies)
        {
            IsRace = race;
            Kids = bodies.Select(b => new Routine(b)).ToArray();
        }

        public object? Current => null;

        public bool MoveNext()
        {
            foreach (var kid in Kids)
            {
                if (kid.Done) continue;
                kid.Tick();
                if (IsRace && kid.Done)
                {
                    Dispose(); // the winner is in: stop the others
                    return false;
                }
            }
            return Kids.Any(k => !k.Done);
        }

        public void Dispose()
        {
            foreach (var kid in Kids)
                kid.Stop();
        }

        public void Reset() => throw new NotSupportedException();
    }

    // ---- Waiting primitives (all of them are coroutines) -------------------

    /// <summary>Delta time of the current frame, for the waiting coroutines.</summary>
    static float Dt;

    static IEnumerator Wait(float seconds)
    {
        for (float t = 0; t < seconds; t += Dt)
            yield return null;
    }

    static IEnumerator Until(Func<bool> condition)
    {
        while (!condition())
            yield return null;
    }

    static IEnumerator All(params IEnumerator[] routines) => new Parallel(false, routines);
    static IEnumerator Race(params IEnumerator[] routines) => new Parallel(true, routines);

    /// <summary>Calls set(t) with t going from 0 to 1 over the duration, one step per frame.</summary>
    static IEnumerator Tween(float duration, Action<float> set)
    {
        for (float t = 0; t < duration; t += Dt)
        {
            set(t / duration);
            yield return null;
        }
        set(1);
    }

    /// <summary>Fire and forget: a routine that runs beside the combat (animations, floating texts).</summary>
    static Routine Start(IEnumerator body)
    {
        var r = new Routine(body);
        background.Add(r);
        return r;
    }

    /// <summary>A value a routine hands back to its caller (iterators cannot return values).</summary>
    public sealed class Box<T> { public T Value = default!; }

    // =====================================================================
    // Game state (plain fields; the routines below read and write them)
    // =====================================================================

    /// <summary>Player or enemy: what hits and statuses act on.</summary>
    public class Fighter
    {
        public int Hp, MaxHp, Block, Strength, Weak, Vulnerable;
        public float DisplayHp, Flash, HitShake, LungeT;
        public bool IsDead => Hp <= 0;
        public virtual Vector2 Anchor => Visuals.PlayerHome;

        public ref int Status(StatusKind kind)
        {
            if (kind == StatusKind.Weak) return ref Weak;
            if (kind == StatusKind.Vulnerable) return ref Vulnerable;
            return ref Strength;
        }

        // For undo
        public record struct Stats(int Hp, int Block, int Strength, int Weak, int Vulnerable, Intent Intent, int Turn);
        public virtual Stats Save() => new(Hp, Block, Strength, Weak, Vulnerable, default, 0);
        public virtual void Load(Stats s) => (Hp, Block, Strength, Weak, Vulnerable) = (s.Hp, s.Block, s.Strength, s.Weak, s.Vulnerable);
    }

    /// <summary>One enemy in the combat: its type (Kind) plus its live state.</summary>
    public sealed class Foe : Fighter
    {
        public Enemy Kind = null!;
        public Vector2 Home;
        public int Index, Turn;
        public Intent Intent;
        public float IntentPop, SpawnT, DeathT;
        public override Vector2 Anchor => Home;

        public override Stats Save() => base.Save() with { Intent = Intent, Turn = Turn };
        public override void Load(Stats s) { base.Load(s); Intent = s.Intent; Turn = s.Turn; }
    }

    sealed class CardView
    {
        public Card Card = null!;
        public Vector2 Pos;
        public float Rot, Scale = 1, Shake;
    }

    sealed class FloatText
    {
        public Vector2 Pos;
        public string Text = "";
        public Color Color;
        public float Size, Age;
    }

    sealed record Snapshot(CardView[] Hand, Card[] DrawPile, Card[] Discard, int Energy,
                           Fighter.Stats Hero, Fighter.Stats[] Foes, int Seed);

    public static readonly Fighter Hero = new();
    static List<Foe> foes = new();
    static readonly List<Card> deck = new(), drawPile = new(), discard = new();
    static readonly List<CardView> hand = new(), flying = new();
    static readonly List<FloatText> floats = new();
    static readonly List<Routine> background = new(), flights = new();
    static readonly Stack<Snapshot> undo = new();
    static Random rng = new();
    static Routine main = null!;
    static Routine? bannerRoutine;

    static int combat, turn, energy;
    static CardView? playing, targeting;
    static bool choosing, pickingDiscard, showEnd, won;
    static int hovered = -1;
    static float energyPulse, drawPulse, discardPulse, screenShake, fade, endTime, bannerT;
    static string bannerText = "";

    static bool CombatOver => Hero.IsDead || foes.All(f => f.IsDead);
    static IEnumerable<Foe> Living => foes.Where(f => !f.IsDead);

    // =====================================================================
    // Entry points called by Program
    // =====================================================================

    public static void Init()
    {
        background.Clear();
        flights.Clear();
        floats.Clear();
        hand.Clear();
        flying.Clear();
        undo.Clear();
        foes = new List<Foe>();
        playing = targeting = null;
        choosing = pickingDiscard = showEnd = false;
        bannerRoutine = null;
        bannerT = 0;
        fade = 1;
        rng = new Random();
        main = new Routine(Run());
        Start(Animate());
    }

    public static void Update(float dt)
    {
        Dt = dt;
        endTime += dt;
        main.Tick();
        for (int i = 0; i < background.Count; i++) // routines started this frame run this frame too
            background[i].Tick();
        background.RemoveAll(r => r.Done);
        flights.RemoveAll(r => r.Done);
    }

    // =====================================================================
    // The combat sequence: one coroutine, read top to bottom
    // =====================================================================

    static IEnumerator Run()
    {
        while (true) // one run per loop
        {
            NewRun();
            do
            {
                StartCombat();
                // The combat ends as soon as someone is dead: the watcher wins
                // the race and the combat routine is stopped wherever it is
                // (its finally blocks put the card in play away).
                yield return Race(Combat(), Until(() => CombatOver));
                won = !Hero.IsDead;
                yield return EndScreen();
            } while (won);
        }
    }

    static IEnumerator Combat()
    {
        yield return Tween(0.5f, t => fade = 1 - t);
        yield return All(Banner($"Combat {combat}", 1.3f), DropEnemiesIn());
        while (true)
        {
            yield return PlayerTurn();
            yield return EnemyTurn();
        }
    }

    static IEnumerator DropEnemiesIn()
    {
        foreach (var foe in foes)
        {
            Start(Tween(0.15f, t => foe.SpawnT = t));
            yield return Wait(0.2f);
        }
    }

    static IEnumerator PlayerTurn()
    {
        turn++;
        Hero.Block = 0;
        energy = Rules.MaxEnergy;
        Pulse(v => energyPulse = v);
        ShowBanner("Your Turn");
        yield return Wait(0.6f);
        for (int i = 0; i < Rules.HandSize; i++)
            yield return DrawCard();

        undo.Clear(); // undo never crosses a turn
        while (true)
        {
            var choice = new Box<(CardView card, Foe? target)?>();
            yield return Choose(choice);
            if (choice.Value is not var (card, target))
                break; // End Turn
            undo.Push(Save());
            yield return PlayCard(card, target);
        }

        Hero.Weak = Math.Max(0, Hero.Weak - 1);
        Hero.Vulnerable = Math.Max(0, Hero.Vulnerable - 1);
        for (int i = hand.Count - 1; i >= 0; i--) // rightmost first
        {
            var cv = hand[i];
            hand.RemoveAt(i);
            FlyToDiscard(cv);
            yield return Wait(0.06f);
        }
    }

    /// <summary>Waits for the player's choice: a card (and its target) to play,
    /// or null for End Turn. Handles refused cards, targeting and undo.</summary>
    static IEnumerator Choose(Box<(CardView, Foe?)?> result)
    {
        choosing = true;
        try
        {
            while (true)
            {
                bool endTurn = Input.KeyPressed(KeyboardKey.E) ||
                               (Input.LeftPressed && Raylib.CheckCollisionPointRec(Input.Mouse, Visuals.EndTurnButton));
                if (endTurn)
                {
                    result.Value = null;
                    yield break;
                }
                if (Input.KeyPressed(KeyboardKey.Z) && undo.Count > 0)
                    Restore(undo.Pop());
                else if (Input.LeftPressed && Visuals.HandCardAt(Input.Mouse, hand.Count) is var i and >= 0)
                {
                    var cv = hand[i];
                    if (cv.Card.Cost > energy)
                        Start(Refuse(cv));
                    else if (cv.Card.Target == CardTarget.Enemy)
                    {
                        var target = new Box<Foe?>();
                        yield return PickTarget(cv, target);
                        if (target.Value != null)
                        {
                            result.Value = (cv, target.Value);
                            yield break;
                        }
                    }
                    else
                    {
                        result.Value = (cv, null);
                        yield break;
                    }
                }
                yield return null;
            }
        }
        finally { choosing = false; }
    }

    static IEnumerator PickTarget(CardView cv, Box<Foe?> result)
    {
        targeting = cv;
        try
        {
            while (true)
            {
                yield return null; // not the click that picked the card
                if (Input.RightPressed || Input.KeyPressed(KeyboardKey.Escape))
                    yield break;
                if (Input.LeftPressed)
                {
                    result.Value = FoeAt(Input.Mouse); // null: clicked elsewhere, cancel
                    yield break;
                }
            }
        }
        finally { targeting = null; }
    }

    static IEnumerator PlayCard(CardView cv, Foe? target)
    {
        energy -= cv.Card.Cost;
        Pulse(v => energyPulse = v);
        hand.Remove(cv);
        playing = cv; // Animate() moves it to the middle of the screen
        try
        {
            yield return Wait(0.22f);
            yield return cv.Card.PlayRoutine(target); // the card's own coroutine
        }
        finally
        {
            // Also runs when the combat ends in the middle of the card.
            playing = null;
            FlyToDiscard(cv);
        }
    }

    static IEnumerator EnemyTurn()
    {
        ShowBanner("Enemy Turn");
        foreach (var foe in foes)
            foe.Block = 0;
        yield return Wait(0.9f);

        foreach (var foe in foes)
        {
            if (foe.IsDead) continue;
            Start(Tween(0.4f, t => foe.LungeT = t < 1 ? t : 0));
            yield return Wait(0.2f);
            yield return foe.Kind.IntentRoutine(foe, foe.Intent); // the enemy's own coroutine
        }

        foreach (var foe in Living)
        {
            foe.Weak = Math.Max(0, foe.Weak - 1);
            foe.Vulnerable = Math.Max(0, foe.Vulnerable - 1);
            foe.Turn++;
            foe.Intent = foe.Kind.NextIntent(foe.Turn, rng);
            PopIntent(foe);
        }
        yield return Wait(0.4f);
    }

    static IEnumerator EndScreen()
    {
        showEnd = true;
        endTime = 0;
        undo.Clear();
        try
        {
            yield return Wait(1f);
            yield return Until(() => Input.LeftPressed);
            yield return Tween(0.5f, t => fade = t);
        }
        finally { showEnd = false; }
    }

    // ---- Setup -------------------------------------------------------------

    static void NewRun()
    {
        Hero.MaxHp = Hero.Hp = Rules.StartHp;
        Hero.DisplayHp = Hero.Hp;
        deck.Clear();
        for (int i = 0; i < Rules.DeckSize; i++)
            deck.Add(Card.All[rng.Next(Card.All.Length)]());
        combat = 0;
    }

    static void StartCombat()
    {
        combat++;
        turn = 0;
        energy = Rules.MaxEnergy;
        Hero.Block = Hero.Strength = Hero.Weak = Hero.Vulnerable = 0;
        foreach (var f in flights) f.Stop();
        hand.Clear();
        flying.Clear();
        discard.Clear();
        drawPile.Clear();
        drawPile.AddRange(deck.OrderBy(_ => rng.Next()));
        undo.Clear();
        playing = targeting = null;
        fade = 1;

        int count = rng.Next(2, 4);
        var homes = Visuals.EnemyHomes(count);
        foes = new List<Foe>();
        for (int i = 0; i < count; i++)
        {
            var kind = Enemy.All[rng.Next(Enemy.All.Length)]();
            int hp = rng.Next(kind.MinHp, kind.MaxHpRoll + 1);            foes.Add(new Foe { Kind = kind, Home = homes[i], Index = i, Hp = hp, MaxHp = hp, DisplayHp = hp, Intent = kind.NextIntent(0, rng) });
        }
    }

    // =====================================================================
    // Effects: the building blocks of card and intent coroutines.
    // Each one resolves, shows its feedback, then waits its pause.
    // An effect on, or from, a dead enemy ends at once without pause.
    // =====================================================================

    /// <summary>The player hits one enemy.</summary>
    public static IEnumerator Hit(Foe target, int damage, float pause = 0.25f)
    {
        if (target.IsDead) yield break;
        Lunge(Hero);
        Strike(Hero, target, damage);
        yield return Wait(pause);
        yield return target.Kind.HitReactionRoutine(target); // e.g. Bramble's thorns
    }

    /// <summary>The player hits every living enemy at once, then each one
    /// that was hit reacts, left to right.</summary>
    public static IEnumerator HitAll(int damage)
    {
        var targets = Living.ToList();
        if (targets.Count == 0) yield break;
        Lunge(Hero);
        foreach (var foe in targets)
            Strike(Hero, foe, damage);
        yield return Wait(0.3f);
        foreach (var foe in targets)
            yield return foe.Kind.HitReactionRoutine(foe);
    }

    /// <summary>A thorns hit on the player: Block absorbs it, statuses do not change it.</summary>
    public static IEnumerator ThornsHit(int damage)
    {
        TakeDamage(Hero, damage);
        FloatAt(Hero.Anchor + new Vector2(0, -120), "Thorns", new Color(200, 230, 140, 255), 26);
        yield return Wait(0.2f);
    }

    /// <summary>Fling's choice: waits for a click on a hand card (no cancel),
    /// which flies to the discard pile. Empty hand: nothing is chosen.</summary>
    public static IEnumerator ChooseCardToDiscard(Box<Card?> result)
    {
        result.Value = null;
        if (hand.Count == 0) yield break;
        pickingDiscard = true;
        try
        {
            int i;
            while ((i = Input.LeftPressed ? Visuals.HandCardAt(Input.Mouse, hand.Count) : -1) < 0)
                yield return null;
            var cv = hand[i];
            hand.RemoveAt(i);
            FlyToDiscard(cv);
            result.Value = cv.Card;
        }
        finally { pickingDiscard = false; }
        yield return Wait(0.15f);
    }

    /// <summary>The player hits a living enemy picked at random now.</summary>
    public static IEnumerator HitRandom(int damage)
    {
        var targets = Living.ToList();
        if (targets.Count == 0) yield break;
        yield return Hit(targets[rng.Next(targets.Count)], damage, 0.2f);
    }

    /// <summary>An enemy hits the player.</summary>
    public static IEnumerator HitPlayer(Foe attacker, int damage)
    {
        if (attacker.IsDead) yield break;
        Strike(attacker, Hero, damage);
        yield return Wait(0.3f);
    }

    public static IEnumerator GainBlock(Fighter who, int amount)
    {
        if (who.IsDead) yield break;
        who.Block += amount;
        FloatAt(who, $"+{amount} Block", new Color(120, 180, 255, 255));
        yield return Wait(who is Foe ? 0.25f : 0.15f);
    }

    /// <summary>Adds a status to a fighter. source: the enemy that applies it, if any.</summary>
    public static IEnumerator Apply(Fighter target, StatusKind kind, int amount, Foe? source = null)
    {
        if (target.IsDead || source is { IsDead: true }) yield break;
        AddStatus(target, kind, amount);
        yield return Wait(0.15f);
    }

    public static IEnumerator ApplyToAllFoes(StatusKind kind, int amount, Foe? source = null)
    {
        if (source is { IsDead: true }) yield break;
        foreach (var foe in Living.ToList())
            AddStatus(foe, kind, amount);
        yield return Wait(0.3f);
    }

    public static IEnumerator GainEnergy(int amount)
    {
        energy += amount;
        Pulse(v => energyPulse = v);
        FloatAt(Visuals.EnergyPos + new Vector2(0, -70), $"+{amount} Energy", new Color(255, 190, 80, 255));
        yield return Wait(0.15f);
    }

    /// <summary>The player loses HP (not a hit: Block does not absorb it).</summary>
    public static IEnumerator LoseHp(int amount)
    {
        Hero.Hp = Math.Max(0, Hero.Hp - amount);
        Flash(Hero);
        FloatAt(Hero, $"-{amount}", new Color(255, 90, 90, 255));
        yield return Wait(0.2f);
    }

    public static IEnumerator Shout(Foe self, string text)
    {
        if (self.IsDead) yield break;
        FloatAt(self, text, new Color(255, 220, 120, 255));
        yield return Wait(0.4f);
    }

    public static IEnumerator DrawCard()
    {
        if (hand.Count >= Rules.MaxHand)
        {
            FloatAt(Visuals.PlayPos + new Vector2(0, 150), "Hand is full", Color.White);
            yield return Wait(0.12f);
            yield break;
        }
        if (drawPile.Count == 0)
        {
            if (discard.Count == 0) yield break;
            drawPile.AddRange(discard.OrderBy(_ => rng.Next()));
            discard.Clear();
            FloatAt(Visuals.DrawPilePos + new Vector2(30, -80), "Shuffle!", Color.White);
            Pulse(v => discardPulse = v);
        }
        var card = drawPile[^1];
        drawPile.RemoveAt(drawPile.Count - 1);
        hand.Add(new CardView { Card = card, Pos = Visuals.DrawPilePos, Scale = 0.4f });
        Pulse(v => drawPulse = v);
        yield return Wait(0.12f);
    }

    // ---- Effect helpers (instant) -----------------------------------------

    /// <summary>One hit: damage after statuses, Block first, then HP; feedback.</summary>
    static void Strike(Fighter attacker, Fighter defender, int baseDamage)
    {
        TakeDamage(defender, Rules.Damage(baseDamage, attacker.Strength, attacker.Weak > 0, defender.Vulnerable > 0));
    }

    /// <summary>Damage already computed: Block first, then HP; hit feedback.</summary>
    static void TakeDamage(Fighter defender, int damage)
    {
        int absorbed = Math.Min(defender.Block, damage);
        defender.Block -= absorbed;
        int lost = Math.Min(defender.Hp, damage - absorbed);
        defender.Hp -= lost;

        Flash(defender);
        FloatAt(defender, lost > 0 ? $"-{lost}" : "Blocked", lost > 0 ? new Color(255, 90, 90, 255) : new Color(170, 200, 255, 255), 36);
        screenShake = Math.Max(screenShake, lost >= 12 ? 14 : lost > 0 ? 7 : 3);
    }

    static void AddStatus(Fighter target, StatusKind kind, int amount)
    {
        target.Status(kind) += amount;
        FloatAt(target, $"+{amount} {kind}", Visuals.StatusColor(kind));
        if (target is Foe foe)
            PopIntent(foe);
    }

    static void Flash(Fighter f)
    {
        Start(Tween(0.3f, t => f.Flash = 1 - t));
        Start(Tween(0.35f, t => f.HitShake = 1 - t));
    }

    static void Lunge(Fighter f) => Start(Tween(0.3f, t => f.LungeT = t < 1 ? t : 0));
    static void PopIntent(Foe foe) => Start(Tween(0.3f, t => foe.IntentPop = 1 - t));
    static void Pulse(Action<float> set) => Start(Tween(0.3f, t => set(1 - t)));

    static void FloatAt(Fighter f, string text, Color color, float size = 28) =>
        FloatAt(f.Anchor + new Vector2(rng.Next(-20, 21), -70), text, color, size);

    static void FloatAt(Vector2 pos, string text, Color color, float size = 28) =>
        Start(FloatRoutine(new FloatText { Pos = pos, Text = text, Color = color, Size = size }));

    static IEnumerator FloatRoutine(FloatText f)
    {
        floats.Add(f);
        try
        {
            for (; f.Age < 1.1f; f.Age += Dt)
                yield return null;
        }
        finally { floats.Remove(f); }
    }

    static IEnumerator Refuse(CardView cv)
    {
        FloatAt(cv.Pos + new Vector2(0, -150), "Not enough energy", new Color(255, 120, 110, 255), 24);
        yield return Tween(0.4f, t => cv.Shake = 1 - t);
    }

    /// <summary>The card counts in the discard pile at once, but is drawn flying
    /// until it lands (the pile counter adds it only then).</summary>
    static void FlyToDiscard(CardView cv)
    {
        discard.Add(cv.Card);
        flights.Add(Start(Fly(cv)));
    }

    static IEnumerator Fly(CardView cv)
    {
        flying.Add(cv);
        var (from, rot, scale) = (cv.Pos, cv.Rot, cv.Scale);
        try
        {
            yield return Tween(0.3f, t =>
            {
                float e = Visuals.EaseInOut(t);
                cv.Pos = Vector2.Lerp(from, Visuals.DiscardPilePos, e);
                cv.Rot = Visuals.Lerp(rot, 20, e);
                cv.Scale = Visuals.Lerp(scale, 0.35f, e);
            });
        }
        finally
        {
            flying.Remove(cv);
            Pulse(v => discardPulse = v);
        }
    }

    static IEnumerator Banner(string text, float duration)
    {
        bannerText = text;
        try { yield return Tween(duration, t => bannerT = t); }
        finally { bannerT = 0; }
    }

    static void ShowBanner(string text)
    {
        bannerRoutine?.Stop(); // a new banner replaces the old one
        bannerRoutine = Start(Banner(text, 1.3f));
    }

    static Foe? FoeAt(Vector2 mouse) => Living.FirstOrDefault(f => Visuals.EnemyHitTest(mouse, f.Home));

    /// <summary>Runs forever beside everything: the smooth, per-frame motions.</summary>
    static IEnumerator Animate()
    {
        while (true)
        {
            Hero.DisplayHp = Visuals.Damp(Hero.DisplayHp, Hero.Hp, 4, Dt);
            foreach (var foe in foes)
            {
                foe.DisplayHp = Visuals.Damp(foe.DisplayHp, foe.Hp, 4, Dt);
                foe.DeathT = foe.IsDead ? Math.Min(1, foe.DeathT + Dt / 0.7f) : 0;
            }
            screenShake = Visuals.Damp(screenShake, 0, 10, Dt);

            hovered = (choosing && targeting == null) || pickingDiscard ? Visuals.HandCardAt(Input.Mouse, hand.Count) : -1;
            for (int i = 0; i < hand.Count; i++)
            {
                var cv = hand[i];
                bool raised = i == hovered || cv == targeting;
                var (pos, rot) = Visuals.HandLayout(i, hand.Count);
                float scale = 1;
                if (raised) (pos, rot, scale) = Visuals.RaisedLayout(i, hand.Count);
                MoveCard(cv, pos, rot, scale, raised ? 25 : 12);
            }
            if (playing != null)
                MoveCard(playing, Visuals.PlayPos, 0, 1.35f, 14);
            yield return null;
        }
    }

    static void MoveCard(CardView cv, Vector2 pos, float rot, float scale, float speed)
    {
        cv.Pos = Visuals.Damp(cv.Pos, pos, speed, Dt);
        cv.Rot = Visuals.Damp(cv.Rot, rot, speed, Dt);
        cv.Scale = Visuals.Damp(cv.Scale, scale, speed, Dt);
    }

    // ---- Undo (SPEC.md section 10) ------------------------------------------

    /// <summary>Saved just before a card is played. The random generator is
    /// reseeded from the snapshot so a replayed card draws the same numbers.</summary>
    static Snapshot Save()
    {
        int seed = rng.Next();
        rng = new Random(seed);
        return new Snapshot(hand.ToArray(), drawPile.ToArray(), discard.ToArray(), energy,
                            Hero.Save(), foes.Select(f => f.Save()).ToArray(), seed);
    }

    static void Restore(Snapshot s)
    {
        foreach (var f in flights) f.Stop(); // cards in flight land at once
        hand.Clear(); hand.AddRange(s.Hand);
        drawPile.Clear(); drawPile.AddRange(s.DrawPile);
        discard.Clear(); discard.AddRange(s.Discard);
        energy = s.Energy;
        Hero.Load(s.Hero);
        for (int i = 0; i < foes.Count; i++)
            foes[i].Load(s.Foes[i]);
        rng = new Random(s.Seed);
        Pulse(v => energyPulse = v);
        FloatAt(Visuals.PlayPos + new Vector2(0, 150), "Undo", Color.White);
    }

    // =====================================================================
    // Drawing
    // =====================================================================

    public static void Draw()
    {
        Visuals.BeginWorld(screenShake);
        Visuals.DrawBackground();
        Visuals.DrawPlayer(Hero.Hp, Hero.MaxHp, Hero.DisplayHp, Hero.Block, Hero.Strength, Hero.Weak, Hero.Vulnerable,
                           Hero.Flash, Hero.HitShake, Hero.LungeT);
        var aimed = targeting != null ? FoeAt(Input.Mouse) : null;
        foreach (var foe in foes)
        {
            var look = new EnemyLook
            {
                Home = foe.Home, Index = foe.Index,
                Hp = foe.Hp, MaxHp = foe.MaxHp, Block = foe.Block,
                Strength = foe.Strength, Weak = foe.Weak, Vulnerable = foe.Vulnerable,
                DisplayHp = foe.DisplayHp, Intent = foe.Intent,
                IntentDamage = Rules.Damage(foe.Intent.Value, foe.Strength, foe.Weak > 0, Hero.Vulnerable > 0),
                IntentPop = foe.IntentPop, Flash = foe.Flash, HitShake = foe.HitShake, LungeT = foe.LungeT,
                SpawnT = foe.SpawnT, DeathT = foe.DeathT, Dead = foe.IsDead, Targeted = foe == aimed,
            };
            Visuals.DrawEnemy(foe.Kind, look);
        }
        Visuals.EndWorld();

        Visuals.BeginScreen();
        Visuals.DrawPiles(drawPile.Count, discard.Count - flying.Count, drawPulse, discardPulse);
        Visuals.DrawEnergy(energy, Rules.MaxEnergy, energyPulse);
        bool canEnd = choosing && targeting == null;
        bool anyAffordable = hand.Any(c => c.Card.Cost <= energy);
        Visuals.DrawEndTurnButton(canEnd, canEnd && Raylib.CheckCollisionPointRec(Input.Mouse, Visuals.EndTurnButton), canEnd && !anyAffordable);

        foreach (var cv in flying)
            DrawCard(cv, false);
        CardView? onTop = targeting ?? (hovered >= 0 && hovered < hand.Count ? hand[hovered] : null);
        foreach (var cv in hand)
            if (cv != onTop)
                DrawCard(cv, canEnd && cv.Card.Cost <= energy);
        if (onTop != null)
            DrawCard(onTop, canEnd && onTop.Card.Cost <= energy || onTop == targeting);
        if (playing != null)
            DrawCard(playing, true);
        if (targeting != null)
            Visuals.DrawTargetingArrow(targeting.Pos - new Vector2(0, Visuals.CardH * targeting.Scale / 2), Input.Mouse, aimed != null);

        foreach (var f in floats)
            Visuals.DrawFloatingText(f.Pos - new Vector2(0, f.Age * 45), f.Text, f.Color, f.Size, f.Age);

        Visuals.DrawTopInfo(combat, turn, deck.Count, targeting != null);
        if (pickingDiscard)
            Visuals.DrawText("Choose a card to discard", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
        Visuals.DrawDebugLine("routine: " + main.Describe());
        Visuals.DrawBanner(bannerText, bannerT);
        if (showEnd)
            Visuals.DrawEndScreen(won, endTime);
        Visuals.DrawFade(fade);
        Visuals.EndScreen();
    }

    static void DrawCard(CardView cv, bool glow) =>
        Visuals.DrawCard(cv.Card, cv.Pos, cv.Rot, cv.Scale, cv.Shake, 1, glow, energy);
}
