using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>
/// AwaitAsync implementation of SPEC.md: the combat is written as async
/// methods that read like the spec, top to bottom (RunAsync > CombatAsync >
/// PlayerTurnAsync / EnemyTurnAsync > card.PlayAsync / enemy.ActAsync).
///
/// Key ideas of the style:
/// - Nothing runs on another thread. A tiny SynchronizationContext
///   (FrameContext) receives every await continuation, and Update drains it
///   once per frame. "Waiting" means awaiting a Task that the frame scheduler
///   completes later: Seconds, NextFrame, Until(condition). Never Task.Delay,
///   Task.Run, timers or threads.
/// - Composition with the Task combinators: Task.WhenAll (intro: banner and
///   enemies dropping in together), Task.WhenAny (targeting: enemy click
///   races cancel input).
/// - Ending a combat "as soon as" is a CancellationToken: the hit that kills
///   cancels the combat token, and the next await anywhere down the call
///   stack (inside a card, inside an enemy intent, inside the player's
///   choice) throws OperationCanceledException; try / finally blocks clean
///   up (choice flags, card being played, banner).
/// - A TaskCompletionSource (combatOver) is the combat result: CombatAsync
///   simply awaits it.
/// - Cosmetic animations are fire-and-forget async tweens (Forget); a new
///   animation on the same object cancels the previous one (Motion).
/// </summary>
public static class GameplayAsync
{
    // =====================================================================
    // Frame scheduler: the whole "async runtime" of the game
    // =====================================================================

    /// <summary>Collects await continuations; Update runs them on the main thread.</summary>
    sealed class FrameContext : SynchronizationContext
    {
        readonly Queue<(SendOrPostCallback callback, object? state)> queue = new();

        public override void Post(SendOrPostCallback d, object? state) => queue.Enqueue((d, state));
        public override void Send(SendOrPostCallback d, object? state) => d(state);
        public override SynchronizationContext CreateCopy() => this;

        /// <summary>Runs continuations until none is left (a continuation may post more).</summary>
        public void Drain()
        {
            while (queue.TryDequeue(out var item))
                item.callback(item.state);
        }
    }

    /// <summary>Makes our context current while the game code runs, then restores the previous one.</summary>
    readonly struct ContextScope : IDisposable
    {
        readonly SynchronizationContext? previous;
        public ContextScope(SynchronizationContext context)
        {
            previous = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(context);
        }
        public void Dispose() => SynchronizationContext.SetSynchronizationContext(previous);
    }

    /// <summary>A pending await: completed by Tick on the first frame its condition holds.</summary>
    sealed class Waiter
    {
        public required Func<bool> Done;
        public required TaskCompletionSource Tcs;
        public CancellationTokenRegistration Registration;
    }

    static FrameContext context = new();
    static readonly List<Waiter> waiters = new();
    static float now; // game time of the scheduler, in seconds

    /// <summary>Completes on the first frame (after this one) where done() is true.</summary>
    static Task Until(Func<bool> done, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            return Task.FromCanceled(ct);
        // RunContinuationsAsynchronously: continuations are posted to the FrameContext
        // instead of running inside Tick, so the order of execution stays simple.
        var w = new Waiter { Done = done, Tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        if (ct.CanBeCanceled)
            w.Registration = ct.Register(() => { waiters.Remove(w); w.Tcs.TrySetCanceled(ct); });
        waiters.Add(w);
        return w.Tcs.Task;
    }

    static Task NextFrame(CancellationToken ct) => Until(() => true, ct);

    static Task Seconds(float seconds, CancellationToken ct)
    {
        float end = now + seconds;
        return Until(() => now >= end, ct);
    }

    /// <summary>Async tween: calls apply(t) with t going from 0 to 1 over duration, one step per frame.</summary>
    static async Task Tween(float duration, Action<float> apply, CancellationToken ct)
    {
        float start = now;
        apply(0);
        while (now - start < duration)
        {
            await NextFrame(ct);
            apply(Math.Min(1, (now - start) / duration));
        }
    }

    /// <summary>One frame of the scheduler: completes the waiters that are done, then runs the continuations.</summary>
    static void Tick(float dt)
    {
        now += dt;
        // Snapshot: waiters added while continuations run wait at least until the next frame.
        foreach (var w in waiters.ToArray())
        {
            if (w.Tcs.Task.IsCompleted || !w.Done()) continue;
            waiters.Remove(w);
            w.Registration.Dispose();
            w.Tcs.TrySetResult();
        }
        context.Drain();
    }

    /// <summary>
    /// Fire and forget a side task (animation, banner). A cancellation is normal;
    /// any other exception is rethrown by async void through the FrameContext,
    /// so it surfaces in Update.
    /// </summary>
    static async void Forget(Task task)
    {
        try { await task; }
        catch (OperationCanceledException) { }
    }

    /// <summary>One animation slot of an object: starting a new animation cancels the previous one.</summary>
    internal sealed class Motion
    {
        CancellationTokenSource? cts;

        public CancellationToken Restart(CancellationToken outer = default)
        {
            cts?.Cancel();
            cts = outer.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(outer) : new CancellationTokenSource();
            return cts.Token;
        }

        public void Stop() { cts?.Cancel(); cts = null; }

        public bool Owns(CancellationToken token) => cts != null && cts.Token == token;
    }

    // =====================================================================
    // Game objects
    // =====================================================================

    /// <summary>What the player and the enemies have in common.</summary>
    public class Fighter
    {
        public int Hp, MaxHp, Block, Strength, Weak, Vulnerable;
        public float DisplayHp, Flash, HitShake, LungeT;
        internal Vector2 Center;

        internal (int, int, int, int, int) Save() => (Hp, Block, Strength, Weak, Vulnerable);
        internal void Load((int, int, int, int, int) s) => (Hp, Block, Strength, Weak, Vulnerable) = s;
    }

    /// <summary>An enemy in the combat.</summary>
    public sealed class Foe : Fighter
    {
        public required Enemy Kind;
        public Vector2 Home;
        public Intent Intent;
        public int Turn;
        public bool Dead;
        public float SpawnT, DeathT, IntentPop;
        internal readonly Motion DeathMotion = new();
    }

    /// <summary>A card on screen: it eases towards its target position every frame.</summary>
    sealed class CardView
    {
        public readonly Card Card;
        public Vector2 Pos, TargetPos;
        public float Rot, TargetRot, Scale = 0.4f, TargetScale = 1, Shake;
        public readonly Motion Motion = new();

        public CardView(Card card, Vector2 from) { Card = card; Pos = TargetPos = from; }

        public void MoveTo(Vector2 pos, float rot, float scale) { TargetPos = pos; TargetRot = rot; TargetScale = scale; }
    }

    sealed record Play(CardView View, Foe? Target);

    sealed class FloatingText
    {
        public required Vector2 Pos;
        public required string Text;
        public required Color Color;
        public float Size = 30, Born;
    }

    // =====================================================================
    // State (plain fields, read by Draw)
    // =====================================================================

    static Task mainTask = Task.CompletedTask;
    static TaskCompletionSource<bool> combatOver = new();
    static CancellationTokenSource combatCts = new();
    static Random rng = Game.Rng;

    static readonly Fighter player = new() { Center = Visuals.PlayerHome };
    static readonly List<Card> deck = new();
    static List<Card> drawPile = new(), discard = new();
    static List<CardView> hand = new();
    static List<Foe> foes = new();
    static readonly List<CardView> flying = new();
    static readonly List<FloatingText> texts = new();
    static CardView? playing, targeting;
    static bool choosing, pickingDiscard; // pickingDiscard: Fling awaits a card of the hand
    static int combat, turn, energy, maxEnergy = Rules.MaxEnergy;
    static int turnSeed, playCount; // undo: the random draws of a card depend only on these

    static float fade = 1, screenShake, energyPulse, drawPulse, discardPulse;
    static string? banner;
    static float bannerT;
    static readonly Motion bannerMotion = new();
    static (bool won, float since)? endScreen;
    static string where = "";

    // =====================================================================
    // Program entry points
    // =====================================================================

    public static void Init()
    {
        // A fresh context and scheduler: the tasks of a previous game are simply dropped.
        context = new FrameContext();
        waiters.Clear();
        now = 0;
        flying.Clear();
        texts.Clear();
        playing = targeting = null;
        choosing = pickingDiscard = false;
        fade = 1;
        banner = null;
        endScreen = null;
        using (new ContextScope(context))
        {
            mainTask = RunAsync();
            context.Drain();
        }
    }

    public static void Update(float dt)
    {
        using (new ContextScope(context))
        {
            Tick(dt);
            Animate(dt);
        }
        if (mainTask.IsFaulted)
            mainTask.GetAwaiter().GetResult(); // rethrow, so the error is not swallowed
    }

    // =====================================================================
    // The combat sequence
    // =====================================================================

    static async Task RunAsync()
    {
        while (true)
        {
            // New run
            player.MaxHp = player.Hp = Rules.StartHp;
            player.DisplayHp = player.Hp;
            deck.Clear();
            for (int i = 0; i < Rules.DeckSize; i++)
                deck.Add(Card.All[Game.Rng.Next(Card.All.Length)]());
            combat = 0;

            while (await CombatAsync()) { } // victory: next combat; defeat: new run
        }
    }

    /// <summary>One combat, from the fade in to the end screen. Returns true on victory.</summary>
    static async Task<bool> CombatAsync()
    {
        StartCombat();
        using var cts = new CancellationTokenSource();
        combatCts = cts;
        combatOver = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        // The fight never returns by itself: it is cancelled when the combat is decided.
        Task fight = FightAsync(cts.Token);
        bool won = await combatOver.Task;
        try { await fight; }
        catch (OperationCanceledException) { }

        Trace($"CombatAsync: {(won ? "victory" : "defeat")}, await click");
        endScreen = (won, now);
        await Seconds(1, default);
        await Until(() => Input.LeftPressed, default);
        await Tween(0.5f, t => fade = t, default);
        endScreen = null;
        return won;
    }

    static void StartCombat()
    {
        combat++;
        turn = 0;
        player.Block = player.Strength = player.Weak = player.Vulnerable = 0;
        maxEnergy = energy = Rules.MaxEnergy;
        rng = Game.Rng;
        drawPile = deck.OrderBy(_ => rng.Next()).ToList();
        discard = new();
        hand = new();
        flying.Clear();
        playing = targeting = null;

        int count = Game.Rng.Next(2, 4);
        var homes = Visuals.EnemyHomes(count);
        foes = new();
        for (int i = 0; i < count; i++)
        {
            var kind = Enemy.All[Game.Rng.Next(Enemy.All.Length)]();
            int hp = Game.Rng.Next(kind.MinHp, kind.MaxHpRoll + 1);
            foes.Add(new Foe
            {
                Kind = kind, Home = homes[i], Center = homes[i] + new Vector2(0, 15),
                MaxHp = hp, Hp = hp, DisplayHp = hp, Intent = kind.NextIntent(0, Game.Rng),
            });
        }
    }

    static async Task FightAsync(CancellationToken ct)
    {
        Trace("FightAsync: intro");
        await Tween(0.5f, t => fade = 1 - t, ct);
        // The banner and the enemies dropping in, at the same time.
        await Task.WhenAll(
            Banner($"Combat {combat}", 1.3f, ct),
            Task.WhenAll(foes.Select((f, i) => DropInAsync(f, 0.15f + 0.2f * i, ct))));

        while (true)
        {
            await PlayerTurnAsync(ct);
            await EnemyTurnAsync(ct);
        }
    }

    static async Task DropInAsync(Foe foe, float delay, CancellationToken ct)
    {
        await Seconds(delay, ct);
        await Tween(0.4f, t => foe.SpawnT = t, ct);
    }

    static async Task PlayerTurnAsync(CancellationToken ct)
    {
        turn++;
        Trace($"PlayerTurnAsync #{turn}: start");
        player.Block = 0;
        energy = maxEnergy;
        energyPulse = 1;
        Forget(Banner("Your Turn", 1.2f, ct));
        await Seconds(0.6f, ct);

        rng = Game.Rng;
        for (int i = 0; i < Rules.HandSize; i++)
        {
            Trace($"PlayerTurnAsync #{turn}: await DrawAsync ({i + 1}/{Rules.HandSize})");
            await DrawAsync(ct);
        }

        // Undo history: a local of the turn, so nothing can be undone across turns.
        var history = new Stack<Snapshot>();
        turnSeed = Game.Rng.Next();
        playCount = 0;
        while (await ChooseAsync(history, ct) is { } play)
        {
            history.Push(new Snapshot());
            await PlayCardAsync(play.View, play.Target, ct);
        }

        Trace($"PlayerTurnAsync #{turn}: end, discarding the hand");
        player.Weak = Math.Max(0, player.Weak - 1);
        player.Vulnerable = Math.Max(0, player.Vulnerable - 1);
        for (int i = hand.Count - 1; i >= 0; i--)
        {
            var view = hand[i];
            hand.RemoveAt(i);
            discard.Add(view.Card);
            Forget(FlyToDiscardAsync(view));
            await Seconds(0.06f, ct);
        }
    }

    /// <summary>
    /// Awaits the player's next decision: a card to play (with its target) or
    /// null for End Turn. Z (undo) and unaffordable clicks are handled here.
    /// </summary>
    static async Task<Play?> ChooseAsync(Stack<Snapshot> history, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                choosing = true;
                Trace($"PlayerTurnAsync #{turn}: await ChooseAsync");
                await NextFrame(ct);

                bool onEndTurn = Contains(Visuals.EndTurnButton, Input.Mouse);
                if (Input.KeyPressed(KeyboardKey.E) || (Input.LeftPressed && onEndTurn))
                    return null;

                if (Input.KeyPressed(KeyboardKey.Z) && history.Count > 0)
                {
                    history.Pop().Restore();
                    continue;
                }

                int i = Input.LeftPressed ? Visuals.HandCardAt(Input.Mouse, hand.Count) : -1;
                if (i < 0) continue;
                var view = hand[i];
                if (view.Card.Cost > energy)
                {
                    view.Shake = 1;
                    Float(Visuals.RaisedLayout(i, hand.Count).pos - new Vector2(0, 150), "Not enough energy", new Color(255, 120, 110, 255), 26);
                    continue;
                }
                if (view.Card.Target == CardTarget.None)
                    return new Play(view, null);

                choosing = false;
                if (await PickTargetAsync(view, ct) is { } target)
                    return new Play(view, target);
            }
        }
        finally { choosing = false; }
    }

    /// <summary>Targeting: a click on a living enemy races the cancel inputs (Task.WhenAny).</summary>
    static async Task<Foe?> PickTargetAsync(CardView view, CancellationToken ct)
    {
        Trace($"PickTargetAsync({view.Card.Name}): await Task.WhenAny(enemy click, cancel)");
        targeting = view;
        using var race = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            Task enemyClicked = Until(() => Input.LeftPressed && FoeUnderMouse() != null, race.Token);
            Task cancelled = Until(() => Input.RightPressed || Input.KeyPressed(KeyboardKey.Escape)
                                         || (Input.LeftPressed && FoeUnderMouse() == null), race.Token);
            Task first = await Task.WhenAny(enemyClicked, cancelled);
            await first; // throws if the combat ended meanwhile
            return first == enemyClicked ? FoeUnderMouse() : null;
        }
        finally
        {
            race.Cancel(); // the loser of the race stops waiting
            targeting = null;
        }
    }

    static async Task PlayCardAsync(CardView view, Foe? target, CancellationToken ct)
    {
        Trace($"PlayCardAsync: await {view.Card.Name}.PlayAsync");
        energy -= view.Card.Cost;
        energyPulse = 1;
        hand.Remove(view);
        playing = view;
        view.MoveTo(Visuals.PlayPos, 0, 1.35f);
        rng = new Random(turnSeed + 7919 * playCount++); // same draws if replayed after an undo
        try
        {
            await Seconds(0.22f, ct);
            await view.Card.PlayAsync(new CardFx(ct), target);
        }
        finally { playing = null; }
        discard.Add(view.Card);
        Forget(FlyToDiscardAsync(view));
    }

    static async Task EnemyTurnAsync(CancellationToken ct)
    {
        Trace("EnemyTurnAsync: start");
        Forget(Banner("Enemy Turn", 1.2f, ct));
        foreach (var f in foes)
            f.Block = 0;
        await Seconds(0.9f, ct);

        foreach (var foe in foes)
        {
            if (foe.Dead) continue;
            Trace($"EnemyTurnAsync: await {foe.Kind.Name}.ActAsync({foe.Intent.Kind})");
            Forget(Tween(0.45f, t => foe.LungeT = t < 1 ? t : 0, default));
            await Seconds(0.2f, ct);
            await foe.Kind.ActAsync(new IntentFx(foe, ct), foe.Intent);
        }

        foreach (var foe in foes.Where(f => !f.Dead))
        {
            foe.Weak = Math.Max(0, foe.Weak - 1);
            foe.Vulnerable = Math.Max(0, foe.Vulnerable - 1);
            foe.Turn++;
            foe.Intent = foe.Kind.NextIntent(foe.Turn, Game.Rng);
            foe.IntentPop = 1;
        }
        Trace("EnemyTurnAsync: end");
        await Seconds(0.4f, ct);
    }

    // =====================================================================
    // Building blocks: drawing, hits, the end of the combat
    // =====================================================================

    static async Task DrawAsync(CancellationToken ct)
    {
        if (hand.Count >= Rules.MaxHand)
        {
            Float(new Vector2(640, 470), "Hand is full", new Color(255, 200, 120, 255), 26);
            await Seconds(0.12f, ct);
            return;
        }
        if (drawPile.Count == 0)
        {
            if (discard.Count == 0) return;
            drawPile = discard.OrderBy(_ => rng.Next()).ToList();
            discard = new();
            Float(Visuals.DrawPilePos + new Vector2(95, -30), "Shuffle!", new Color(200, 220, 255, 255), 26);
            drawPulse = discardPulse = 1;
        }
        var card = drawPile[^1];
        drawPile.RemoveAt(drawPile.Count - 1);
        hand.Add(new CardView(card, Visuals.DrawPilePos));
        drawPulse = 1;
        await Seconds(0.12f, ct);
    }

    static async Task FlyToDiscardAsync(CardView view)
    {
        var token = view.Motion.Restart();
        view.MoveTo(Visuals.DiscardPilePos, 0, 0.35f);
        flying.Add(view);
        try
        {
            float end = now + 0.6f;
            await Until(() => now >= end || Vector2.Distance(view.Pos, view.TargetPos) < 12, token);
            discardPulse = 1;
        }
        finally { flying.Remove(view); }
    }

    static async Task Banner(string text, float duration, CancellationToken ct)
    {
        var token = bannerMotion.Restart(ct); // a new banner replaces the current one
        banner = text;
        try { await Tween(duration, t => bannerT = t, token); }
        finally
        {
            if (bannerMotion.Owns(token))
                banner = null;
        }
    }

    /// <summary>One hit, with its feedback. Block absorbs first; may end the combat.</summary>
    static void Hit(Fighter attacker, Fighter defender, int baseDamage) =>
        Damage(defender, Rules.Damage(baseDamage, attacker.Strength, attacker.Weak > 0, defender.Vulnerable > 0));

    /// <summary>Damage already computed (a hit, or thorns which ignore statuses), with its feedback.</summary>
    static void Damage(Fighter defender, int damage)
    {
        int absorbed = Math.Min(defender.Block, damage);
        defender.Block -= absorbed;
        int lost = Math.Min(defender.Hp, damage - absorbed);
        defender.Hp -= lost;
        defender.Flash = defender.HitShake = 1;
        screenShake = Math.Max(screenShake, lost >= 12 ? 12 : lost > 0 ? 6 : 2);
        Float(defender.Center + new Vector2(0, -70), lost > 0 ? $"{lost}" : "Blocked",
              lost > 0 ? new Color(255, 230, 120, 255) : new Color(170, 200, 255, 255), lost > 0 ? 40 : 30);
        if (defender is Foe { Hp: <= 0, Dead: false } foe)
        {
            foe.Dead = true;
            Forget(Tween(0.7f, t => foe.DeathT = t, foe.DeathMotion.Restart()));
        }
        CheckCombatEnd();
    }

    /// <summary>
    /// "As soon as": the result is set and the combat token cancelled right
    /// now, so the next await of the card / intent / choice in progress throws.
    /// </summary>
    static void CheckCombatEnd()
    {
        bool? won = player.Hp <= 0 ? false : foes.All(f => f.Dead) ? true : null;
        if (won is bool w && combatOver.TrySetResult(w))
            combatCts.Cancel();
    }

    static void PlayerSwing() => Forget(Tween(0.3f, t => player.LungeT = t < 1 ? t : 0, default));

    static Foe? FoeUnderMouse() => foes.FirstOrDefault(f => !f.Dead && Visuals.EnemyHitTest(Input.Mouse, f.Home));

    static void Float(Vector2 pos, string text, Color color, float size = 28)
    {
        var t = new FloatingText { Pos = pos, Text = text, Color = color, Size = size, Born = now };
        Forget(FloatAsync(t));
    }

    /// <summary>A floating text lives as long as this task: shown, 1.1 s, removed.</summary>
    static async Task FloatAsync(FloatingText t)
    {
        texts.Add(t);
        try { await Seconds(1.1f, default); }
        finally { texts.Remove(t); }
    }

    static void Trace(string text) => where = text;

    static bool Contains(Rectangle r, Vector2 p) => p.X >= r.X && p.X <= r.X + r.Width && p.Y >= r.Y && p.Y <= r.Y + r.Height;

    // =====================================================================
    // Effects API used by the cards and the enemy intents
    // =====================================================================

    /// <summary>What a card can do. Each method is one effect: it resolves, shows its feedback and pauses.</summary>
    public sealed class CardFx
    {
        readonly CancellationToken ct;
        internal CardFx(CancellationToken ct) => this.ct = ct;

        Task Pause(float seconds) => Seconds(seconds, ct);

        /// <summary>
        /// A player hit on a foe, then the foe's reaction to it (Bramble: thorns),
        /// awaited right after the hit. If the hit just won the combat, the token
        /// is already cancelled: the reaction is dropped.
        /// </summary>
        async Task HitFoe(Foe foe, int damage)
        {
            Hit(player, foe, damage);
            ct.ThrowIfCancellationRequested();
            await foe.Kind.OnPlayerHitAsync(new IntentFx(foe, ct));
        }

        public async Task Deal(Foe? target, int damage)
        {
            if (target is not { Dead: false }) return; // aimed at a dead enemy: skipped, no pause
            PlayerSwing();
            await HitFoe(target, damage);
            await Pause(0.25f);
        }

        public async Task DealAll(int damage)
        {
            var living = foes.Where(f => !f.Dead).ToList();
            if (living.Count == 0) return;
            PlayerSwing();
            foreach (var foe in living)
                await HitFoe(foe, damage); // instant unless the foe reacts (thorns)
            await Pause(0.3f);
        }

        public async Task DealRandom(int damage)
        {
            var living = foes.Where(f => !f.Dead).ToList();
            if (living.Count == 0) return;
            PlayerSwing();
            await HitFoe(living[rng.Next(living.Count)], damage);
            await Pause(0.2f);
        }

        /// <summary>
        /// Fling: awaits the player's choice of a hand card (no cancel), discards it
        /// and returns it; null if the hand is empty.
        /// </summary>
        public async Task<Card?> ChooseAndDiscard()
        {
            if (hand.Count == 0) return null;
            Trace("Fling: await CardFx.ChooseAndDiscard (no cancel)");
            pickingDiscard = true;
            CardView view;
            try
            {
                await Until(() => Input.LeftPressed && Visuals.HandCardAt(Input.Mouse, hand.Count) >= 0, ct);
                view = hand[Visuals.HandCardAt(Input.Mouse, hand.Count)];
            }
            finally { pickingDiscard = false; }
            hand.Remove(view);
            discard.Add(view.Card);
            Forget(FlyToDiscardAsync(view));
            await Pause(0.15f);
            return view.Card;
        }

        public async Task GainBlock(int amount)
        {
            player.Block += amount;
            Float(player.Center + new Vector2(0, -70), $"+{amount} Block", new Color(140, 190, 255, 255));
            await Pause(0.15f);
        }

        public Task Draw() => DrawAsync(ct);

        public async Task GainEnergy(int amount)
        {
            energy += amount;
            energyPulse = 1;
            Float(Visuals.EnergyPos + new Vector2(0, -70), $"+{amount} Energy", new Color(255, 190, 90, 255));
            await Pause(0.15f);
        }

        public async Task LoseHp(int amount)
        {
            int lost = Math.Min(player.Hp, amount);
            player.Hp -= lost;
            player.Flash = 1;
            Float(player.Center + new Vector2(0, -70), $"-{lost}", new Color(255, 100, 100, 255), 36);
            CheckCombatEnd();
            await Pause(0.2f);
        }

        public async Task GainStrength(int amount)
        {
            player.Strength += amount;
            Float(player.Center + new Vector2(0, -70), $"+{amount} Strength", Visuals.StatusColor(StatusKind.Strength));
            await Pause(0.15f);
        }

        public async Task Apply(Foe? target, StatusKind status, int amount)
        {
            if (target is not { Dead: false }) return;
            AddStatus(target, status, amount);
            target.IntentPop = 1;
            await Pause(0.15f);
        }
    }

    /// <summary>What an enemy intent can do, on behalf of Self.</summary>
    public sealed class IntentFx
    {
        readonly CancellationToken ct;
        public Foe Self { get; }
        internal IntentFx(Foe self, CancellationToken ct) { Self = self; this.ct = ct; }

        Task Pause(float seconds) => Seconds(seconds, ct);

        public async Task HitPlayer(int damage)
        {
            if (Self.Dead) return; // coming from a dead enemy: skipped
            Hit(Self, player, damage);
            await Pause(0.3f);
        }

        /// <summary>A reaction hit on the player: Block absorbs it, statuses do not change it.
        /// Not skipped when Self is dead (the hit that kills a Bramble still pricks).</summary>
        public async Task Thorns(int damage)
        {
            Trace($"HitFoe: await {Self.Kind.Name}.OnPlayerHitAsync (thorns)");
            Damage(player, damage);
            Float(player.Center + new Vector2(0, -105), "Thorns", new Color(150, 220, 120, 255), 26);
            await Pause(0.2f);
        }

        public async Task WeakenPlayer(int amount)
        {
            if (Self.Dead) return;
            AddStatus(player, StatusKind.Weak, amount);
            await Pause(0.15f);
        }

        public async Task Defend(int amount)
        {
            if (Self.Dead) return;
            Self.Block += amount;
            Float(Self.Center + new Vector2(0, -70), $"+{amount} Block", new Color(140, 190, 255, 255));
            await Pause(0.25f);
        }

        public async Task BuffAllies(int amount)
        {
            if (Self.Dead) return;
            foreach (var foe in foes.Where(f => !f.Dead))
            {
                AddStatus(foe, StatusKind.Strength, amount);
                foe.IntentPop = 1;
            }
            await Pause(0.3f);
        }

        public async Task Shout(string text)
        {
            if (Self.Dead) return;
            Float(Self.Center + new Vector2(0, -90), text, new Color(255, 210, 90, 255), 34);
            await Pause(0.4f);
        }
    }

    static void AddStatus(Fighter f, StatusKind status, int amount)
    {
        switch (status)
        {
            case StatusKind.Strength: f.Strength += amount; break;
            case StatusKind.Weak: f.Weak += amount; break;
            default: f.Vulnerable += amount; break;
        }
        Float(f.Center + new Vector2(0, -70), $"+{amount} {status}", Visuals.StatusColor(status));
    }

    // =====================================================================
    // Undo (SPEC.md section 10)
    // =====================================================================

    /// <summary>Everything a card can change, taken just before it is played.</summary>
    sealed class Snapshot
    {
        readonly List<CardView> hand = new(GameplayAsync.hand);
        readonly List<Card> drawPile = new(GameplayAsync.drawPile), discard = new(GameplayAsync.discard);
        readonly int energy = GameplayAsync.energy, playCount = GameplayAsync.playCount;
        readonly (int, int, int, int, int) player = GameplayAsync.player.Save();
        readonly (Foe foe, (int, int, int, int, int) stats, bool dead, Intent intent)[] foes =
            GameplayAsync.foes.Select(f => (f, f.Save(), f.Dead, f.Intent)).ToArray();

        public void Restore()
        {
            foreach (var view in hand)
            {
                view.Motion.Stop(); // a card flying to the discard pile comes back
                flying.Remove(view);
            }
            GameplayAsync.hand = new(hand);
            GameplayAsync.drawPile = new(drawPile);
            GameplayAsync.discard = new(discard);
            GameplayAsync.energy = energy;
            GameplayAsync.playCount = playCount;
            GameplayAsync.player.Load(player);
            foreach (var (foe, stats, dead, intent) in foes)
            {
                foe.Load(stats);
                foe.Intent = intent;
                if (foe.Dead && !dead)
                {
                    foe.DeathMotion.Stop();
                    foe.DeathT = 0;
                }
                foe.Dead = dead;
            }
            energyPulse = 1;
            Float(new Vector2(640, 470), "Undo", new Color(220, 220, 255, 255), 26);
        }
    }

    // =====================================================================
    // Per-frame easing (continuous followers, not sequences)
    // =====================================================================

    static void Animate(float dt)
    {
        float Decay(float v, float speed) => Math.Max(0, v - dt * speed);

        foreach (var f in foes.Append(player))
        {
            f.DisplayHp = Visuals.Damp(f.DisplayHp, f.Hp, 4, dt);
            f.Flash = Decay(f.Flash, 4);
            f.HitShake = Decay(f.HitShake, 3);
        }
        foreach (var f in foes)
            f.IntentPop = Decay(f.IntentPop, 3);
        screenShake = Visuals.Damp(screenShake, 0, 10, dt);
        energyPulse = Decay(energyPulse, 3);
        drawPulse = Decay(drawPulse, 4);
        discardPulse = Decay(discardPulse, 4);

        int hovered = choosing || pickingDiscard ? Visuals.HandCardAt(Input.Mouse, hand.Count) : -1;
        for (int i = 0; i < hand.Count; i++)
        {
            var v = hand[i];
            if (i == hovered || v == targeting)
            {
                var (p, r, s) = Visuals.RaisedLayout(i, hand.Count);
                v.MoveTo(p, r, s);
            }
            else
            {
                var (p, r) = Visuals.HandLayout(i, hand.Count);
                v.MoveTo(p, r, 1);
            }
        }
        foreach (var v in hand.Concat(flying).Append(playing))
        {
            if (v == null) continue;
            v.Pos = Visuals.Damp(v.Pos, v.TargetPos, 14, dt);
            v.Rot = Visuals.Damp(v.Rot, v.TargetRot, 14, dt);
            v.Scale = Visuals.Damp(v.Scale, v.TargetScale, 14, dt);
            v.Shake = Decay(v.Shake, 2.5f);
        }
    }

    // =====================================================================
    // Drawing
    // =====================================================================

    public static void Draw()
    {
        Visuals.BeginWorld(screenShake);
        Visuals.DrawBackground();
        Visuals.DrawPlayer(player.Hp, player.MaxHp, player.DisplayHp, player.Block, player.Strength, player.Weak,
                           player.Vulnerable, player.Flash, player.HitShake, player.LungeT);

        var aimed = targeting != null ? FoeUnderMouse() : null;
        for (int i = 0; i < foes.Count; i++)
        {
            var f = foes[i];
            Visuals.DrawEnemy(f.Kind, new EnemyLook
            {
                Home = f.Home, Index = i, Hp = f.Hp, MaxHp = f.MaxHp, Block = f.Block,
                Strength = f.Strength, Weak = f.Weak, Vulnerable = f.Vulnerable, DisplayHp = f.DisplayHp,
                Intent = f.Intent,
                IntentDamage = Rules.Damage(f.Intent.Value, f.Strength, f.Weak > 0, player.Vulnerable > 0),
                IntentPop = f.IntentPop, Flash = f.Flash, HitShake = f.HitShake, LungeT = f.LungeT,
                SpawnT = f.SpawnT, DeathT = f.DeathT, Dead = f.Dead, Targeted = f == aimed,
            });
        }

        Visuals.DrawPiles(drawPile.Count, discard.Count, drawPulse, discardPulse);
        Visuals.DrawEnergy(energy, maxEnergy, energyPulse);
        bool canPlay = hand.Any(v => v.Card.Cost <= energy);
        Visuals.DrawEndTurnButton(choosing, choosing && Contains(Visuals.EndTurnButton, Input.Mouse), choosing && !canPlay);

        // Hand: raised cards (hovered, targeting) on top.
        int hovered = choosing || pickingDiscard ? Visuals.HandCardAt(Input.Mouse, hand.Count) : -1;
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < hand.Count; i++)
            {
                var v = hand[i];
                bool raised = i == hovered || v == targeting;
                if (raised != (pass == 1)) continue;
                Visuals.DrawCard(v.Card, v.Pos, v.Rot, v.Scale, v.Shake, 1, choosing && v.Card.Cost <= energy, energy);
            }
        foreach (var v in flying)
            Visuals.DrawCard(v.Card, v.Pos, v.Rot, v.Scale, 0, 1, false, energy);
        if (playing != null)
            Visuals.DrawCard(playing.Card, playing.Pos, playing.Rot, playing.Scale, 0, 1, true, int.MaxValue);
        if (targeting != null)
            Visuals.DrawTargetingArrow(targeting.Pos - new Vector2(0, Visuals.CardH * targeting.Scale / 2), Input.Mouse, aimed != null);

        foreach (var t in texts)
        {
            float age = now - t.Born;
            Visuals.DrawFloatingText(t.Pos - new Vector2(0, 45 * age), t.Text, t.Color, t.Size, age);
        }
        Visuals.EndWorld();

        Visuals.BeginScreen();
        Visuals.DrawTopInfo(combat, turn, deck.Count, targeting != null);
        if (pickingDiscard)
            Visuals.DrawText("Choose a card to discard", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
        Visuals.DrawDebugLine($"{where}   [{waiters.Count} pending awaits]");
        if (banner != null)
            Visuals.DrawBanner(banner, bannerT);
        if (endScreen is var (won, since))
            Visuals.DrawEndScreen(won, now - since);
        Visuals.DrawFade(fade);
        Visuals.EndScreen();
    }
}
