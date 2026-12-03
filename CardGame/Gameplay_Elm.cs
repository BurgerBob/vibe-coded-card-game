using System.Collections.Immutable;
using System.Numerics;
using Raylib_cs;

namespace CardGame;

// =============================================================================
// Vocabulary shared with the card and enemy files.
// What a card or an enemy intent does is plain data (a list of ElmEffect),
// declared in its own file. Only the pure update below gives it a meaning.
// =============================================================================

/// <summary>Who an effect lands on, seen from the one who causes it.
/// For an enemy, Target is the player.</summary>
public enum ElmTo { Self, Target, EveryEnemy, RandomEnemy }

/// <summary>One effect of a card or of an enemy intent: a tagged union, as plain immutable data.</summary>
public abstract record ElmEffect
{
    public sealed record Hit(int Damage, ElmTo To) : ElmEffect;
    public sealed record Block(int Amount) : ElmEffect;
    public sealed record Apply(StatusKind Status, int Amount, ElmTo To) : ElmEffect;
    public sealed record Draw() : ElmEffect;
    public sealed record GainEnergy(int Amount) : ElmEffect;
    public sealed record LoseHp(int Amount) : ElmEffect;
    public sealed record Shout(string Text) : ElmEffect;

    /// <summary>The player picks a card in the hand, it is discarded, then the effects Then(card)
    /// returns resolve (card is null if the hand was empty). Like an Elm message tagger:
    /// a function kept in data, called by the update once the choice is known.</summary>
    public sealed record DiscardChosen(Func<Card?, ElmEffect[]> Then) : ElmEffect;

    /// <summary>A reaction hit on the player of fixed damage (Block absorbs it, statuses do not change it).</summary>
    public sealed record Thorns(int Damage) : ElmEffect;
}

/// <summary>
/// The Elm architecture (Model / Msg / Update / View) applied to SPEC.md.
///
/// - <b>Model</b>: one immutable record holds the whole game state (immutable
///   collections, the random seed included). Nothing in it is ever mutated.
/// - <b>Msg</b>: what can happen: a frame passed, the mouse moved, a card or an
///   enemy was clicked, a key was pressed.
/// - <b>Update</b>: a pure function (Model, Msg) -> (Model, Cmds). Cmds are
///   requests for view-only effects (flash, floating text, banner...).
/// - <b>Time</b>: the combat sequence is a <i>script</i> held in the model: a
///   queue of Steps (plain data) plus a Wait timer. Each Tick, the update pops
///   and runs steps while the timer has run out. A step may push more steps
///   in front of the queue (an enemy turn expands into one step per enemy,
///   which expands into its intent's effects...). Ending a combat early is
///   just emptying the queue.
/// - <b>Shell</b>: the only impure part. It turns raw Input into Msgs
///   (subscriptions), feeds them to Update, keeps the new model, executes
///   the Cmds on view-only animation state, and draws (View).
/// - <b>Undo</b> comes for free: the model before a card was played is just
///   a value, kept in Model.UndoPoint.
/// </summary>
public static class GameplayElm
{
    // =========================================================================
    // MODEL
    // =========================================================================

    /// <summary>Pure random generator (SplitMix64): every draw returns the value and the next seed.</summary>
    readonly record struct Seed(ulong State)
    {
        public (int value, Seed next) Next(int maxExclusive)
        {
            ulong s = State + 0x9E3779B97F4A7C15UL;
            ulong z = s;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return ((int)(z % (ulong)maxExclusive), new Seed(s));
        }
    }

    /// <summary>The player (Foe = -1) or the enemy at index Foe.</summary>
    readonly record struct Who(int Foe)
    {
        public static readonly Who Player = new(-1);
        public bool IsPlayer => Foe < 0;
        public override string ToString() => IsPlayer ? "player" : $"enemy {Foe}";
    }

    record CardInst(int Id, Card Card);

    /// <summary>What the player and the enemies have in common.</summary>
    record Fighter(int Hp, int MaxHp, int Block = 0, int Strength = 0, int Weak = 0, int Vulnerable = 0)
    {
        public bool Alive => Hp > 0;
        public Fighter Add(StatusKind status, int n) => status switch
        {
            StatusKind.Strength => this with { Strength = Strength + n },
            StatusKind.Weak => this with { Weak = Weak + n },
            _ => this with { Vulnerable = Vulnerable + n },
        };
        public Fighter TickDown() => this with { Weak = Math.Max(0, Weak - 1), Vulnerable = Math.Max(0, Vulnerable - 1) };
    }

    record Foe(Enemy Kind, Fighter Body, int Turn, Intent Intent);

    /// <summary>What the player may do right now.</summary>
    abstract record Mode
    {
        public sealed record Busy : Mode;                          // the script runs, no choice
        public sealed record Choosing : Mode;                      // a card or End Turn is awaited
        public sealed record Targeting(int CardId) : Mode;         // an enemy is awaited for this card
        public sealed record Ended(bool Win, float Time) : Mode;   // end screen, waiting for a click
        public sealed record Leaving(bool Win, float Time) : Mode; // end screen fading out
        /// <summary>A card's effect waits for a hand card: the script is suspended until the click.</summary>
        public sealed record PickingDiscard(ElmEffect.DiscardChosen Effect, Who? Target) : Mode;
    }

    /// <summary>One step of the combat script: data, run by RunStep.</summary>
    abstract record Step
    {
        public sealed record Pause(float Seconds) : Step;
        public sealed record Emit(Cmd Cmd) : Step;
        public sealed record StartRun : Step;
        public sealed record StartCombat : Step;
        public sealed record StartPlayerTurn : Step;
        public sealed record AwaitChoice : Step;
        public sealed record Resolve(ElmEffect Effect, Who Actor, Who? Target) : Step;
        public sealed record FinishPlay : Step;
        public sealed record DiscardHand : Step;
        public sealed record StartEnemyTurn : Step;
        public sealed record FoeActs(int Index) : Step;
        public sealed record EndEnemyTurn : Step;
    }

    sealed record Model(
        Seed Seed,
        int NextCardId,
        ImmutableList<CardInst> Deck,
        int Combat,
        int Turn,
        Fighter Player,
        int Energy,
        ImmutableList<CardInst> DrawPile,
        ImmutableList<CardInst> Hand,
        ImmutableList<CardInst> Discard,
        CardInst? Playing,
        ImmutableList<Foe> Foes,
        Mode Mode,
        ImmutableList<Step> Script,
        float Wait,
        Vector2 Mouse,
        Model? UndoPoint)
    {
        public static Model Initial(Seed seed) => new(
            seed, 0, [], 0, 0, new Fighter(Rules.StartHp, Rules.StartHp), Rules.MaxEnergy,
            [], [], [], null, [], new Mode.Busy(), [new Step.StartRun()], 0, Vector2.Zero, null);

        // ---- Pure helpers (each returns a new model) ----

        /// <summary>Puts steps at the front of the script: they run next, in this order.</summary>
        public Model Then(params Step[] steps) => this with { Script = Script.InsertRange(0, steps) };

        public Model Pause(float seconds) => this with { Wait = Wait + seconds };

        public Fighter Body(Who w) => w.IsPlayer ? Player : Foes[w.Foe].Body;

        public Model WithBody(Who w, Fighter f) => w.IsPlayer
            ? this with { Player = f }
            : this with { Foes = Foes.SetItem(w.Foe, Foes[w.Foe] with { Body = f }) };

        public bool IsAlive(Who w) => w.IsPlayer ? Player.Alive : w.Foe < Foes.Count && Foes[w.Foe].Body.Alive;

        public Who[] LivingFoes() => Enumerable.Range(0, Foes.Count).Where(i => Foes[i].Body.Alive).Select(i => new Who(i)).ToArray();

        public (int value, Model next) Roll(int maxExclusive)
        {
            var (v, s) = Seed.Next(maxExclusive);
            return (v, this with { Seed = s });
        }

        public int UndoDepth => UndoPoint is null ? 0 : 1 + UndoPoint.UndoDepth;
    }

    // =========================================================================
    // MSG and CMD
    // =========================================================================

    abstract record Msg
    {
        public sealed record Tick(float Dt) : Msg;
        public sealed record MouseMoved(Vector2 Pos) : Msg;
        public abstract record Click : Msg;
        public sealed record ClickedCard(int Id) : Click;
        public sealed record ClickedEnemy(int Index) : Click;
        public sealed record ClickedEndTurn : Click;
        public sealed record ClickedNothing : Click;
        public sealed record PressedEndTurn : Msg;
        public sealed record PressedCancel : Msg;
        public sealed record PressedUndo : Msg;
    }

    enum Pulse { Energy, DrawPile, DiscardPile }

    /// <summary>View-only effects requested by the update, executed by the shell.</summary>
    abstract record Cmd
    {
        public sealed record Hurt(Who Who, int Lost, int Damage) : Cmd;
        public sealed record Flash(Who Who) : Cmd;
        public sealed record Lunge(Who Who) : Cmd;
        public sealed record Float(Vector2 Pos, string Text, Color Color) : Cmd;
        public sealed record PulseIt(Pulse What) : Cmd;
        public sealed record IntentPop(int Foe) : Cmd;
        public sealed record Banner(string Text, float Seconds) : Cmd;
        public sealed record Fade(float From, float To, float Seconds) : Cmd;
        public sealed record ShakeCard(int CardId) : Cmd;
        public sealed record NewCombat : Cmd;
        public sealed record Spawn(int Foe) : Cmd;
    }

    /// <summary>The (model, cmds) pair every update function returns.</summary>
    readonly record struct Out(Model Model, ImmutableList<Cmd> Cmds)
    {
        public static Out Of(Model m, params Cmd[] cmds) => new(m, [.. cmds]);
        public static Out Of(Model m, IEnumerable<Cmd> cmds) => new(m, [.. cmds]);
        public Out And(Out next) => new(next.Model, Cmds.AddRange(next.Cmds));
    }

    // =========================================================================
    // UPDATE (pure)
    // =========================================================================

    static Out Update(Model m, Msg msg) => (m.Mode, msg) switch
    {
        (_, Msg.MouseMoved mv) => Out.Of(m with { Mouse = mv.Pos }),
        (_, Msg.Tick t) => Tick(m, t.Dt),

        (Mode.Choosing, Msg.ClickedCard c) => ChooseCard(m, c.Id),
        (Mode.Choosing, Msg.ClickedEndTurn or Msg.PressedEndTurn) => EndTurn(m),
        (Mode.Choosing, Msg.PressedUndo) => Undo(m),

        (Mode.Targeting t, Msg.ClickedEnemy e) when m.IsAlive(new Who(e.Index)) => Play(m, t.CardId, new Who(e.Index)),
        (Mode.Targeting, Msg.Click or Msg.PressedCancel) => Out.Of(m with { Mode = new Mode.Choosing() }),

        // No cancel here: any other message falls to the last arm and does nothing.
        (Mode.PickingDiscard p, Msg.ClickedCard c) => DiscardPicked(m, p, c.Id),

        (Mode.Ended { Time: >= 1f } e, Msg.Click) => Out.Of((m with { Mode = new Mode.Leaving(e.Win, e.Time) })
            .Then(new Step.Emit(new Cmd.Fade(0, 1, 0.5f)), new Step.Pause(0.5f),
                  e.Win ? new Step.StartCombat() : new Step.StartRun())),

        _ => Out.Of(m),
    };

    /// <summary>Time passes: run the script while its wait timer has run out.</summary>
    static Out Tick(Model m, float dt)
    {
        m = m.Mode switch
        {
            Mode.Ended e => m with { Mode = e with { Time = e.Time + dt } },
            Mode.Leaving l => m with { Mode = l with { Time = l.Time + dt } },
            _ => m,
        };
        // While a choice suspends the script, its timer does not run either.
        var result = Out.Of(m with { Wait = m.Mode is Mode.PickingDiscard ? 0 : m.Wait - dt });
        while (result.Model.Wait <= 0 && !result.Model.Script.IsEmpty && result.Model.Mode is not Mode.PickingDiscard)
        {
            var model = result.Model;
            var step = model.Script[0];
            result = result.And(RunStep(model with { Script = model.Script.RemoveAt(0) }, step));
            result = result.And(CheckEnd(result.Model));
        }
        // An empty script does not bank time: the next script starts on time.
        return result.Model.Script.IsEmpty ? result with { Model = result.Model with { Wait = 0 } } : result;
    }

    static Out RunStep(Model m, Step step) => step switch
    {
        Step.Pause p => Out.Of(m.Pause(p.Seconds)),
        Step.Emit e => Out.Of(m, e.Cmd),
        Step.StartRun => StartRun(m),
        Step.StartCombat => StartCombat(m),
        Step.StartPlayerTurn => StartPlayerTurn(m),
        Step.AwaitChoice => Out.Of(m with { Mode = new Mode.Choosing() }),
        Step.Resolve r => Resolve(m, r.Effect, r.Actor, r.Target),
        Step.FinishPlay => FinishPlay(m),
        Step.DiscardHand => DiscardHand(m),
        Step.StartEnemyTurn => StartEnemyTurn(m),
        Step.FoeActs f => FoeActs(m, f.Index),
        Step.EndEnemyTurn => EndEnemyTurn(m),
        _ => Out.Of(m),
    };

    /// <summary>SPEC 5: as soon as one side is down, the rest of the script is dropped.</summary>
    static Out CheckEnd(Model m)
    {
        if (m.Mode is not Mode.Busy) return Out.Of(m);
        bool lost = !m.Player.Alive;
        bool won = !m.Foes.IsEmpty && m.Foes.All(f => !f.Body.Alive);
        if (!lost && !won) return Out.Of(m);
        return Out.Of(m with
        {
            Mode = new Mode.Ended(!lost, 0),
            Script = [],
            Wait = 0,
            UndoPoint = null,
            Playing = null,
            Discard = m.Playing is { } card ? m.Discard.Add(card) : m.Discard,
        });
    }

    // ---- Run and combat (SPEC 1) ----

    static Out StartRun(Model m)
    {
        var deck = ImmutableList.CreateBuilder<CardInst>();
        int id = m.NextCardId;
        for (int i = 0; i < Rules.DeckSize; i++)
        {
            (int k, m) = m.Roll(Card.All.Length);
            deck.Add(new CardInst(id++, Card.All[k]()));
        }
        return Out.Of((m with
        {
            NextCardId = id,
            Deck = deck.ToImmutable(),
            Combat = 0,
            Player = new Fighter(Rules.StartHp, Rules.StartHp),
        }).Then(new Step.StartCombat()));
    }

    static Out StartCombat(Model m)
    {
        var (drawPile, seed) = Shuffle(m.Deck, m.Seed);
        m = m with { Seed = seed };
        (int extra, m) = m.Roll(2);
        var foes = ImmutableList.CreateBuilder<Foe>();
        for (int i = 0; i < 2 + extra; i++)
        {
            (int k, m) = m.Roll(Enemy.All.Length);
            var kind = Enemy.All[k]();
            (int hp, m) = m.Roll(kind.MaxHpRoll - kind.MinHp + 1);
            hp += kind.MinHp;
            (var intent, m) = RollIntent(m, kind, 0);
            foes.Add(new Foe(kind, new Fighter(hp, hp), 0, intent));
        }
        int combat = m.Combat + 1;
        m = m with
        {
            Combat = combat,
            Turn = 0,
            Player = m.Player with { Block = 0, Strength = 0, Weak = 0, Vulnerable = 0 },
            Energy = Rules.MaxEnergy,
            DrawPile = drawPile,
            Hand = [],
            Discard = [],
            Playing = null,
            Foes = foes.ToImmutable(),
            Mode = new Mode.Busy(),
            UndoPoint = null,
        };
        // Fade in, banner, enemies drop in one after the other, then the first turn.
        var intro = new List<Step> { new Step.Pause(0.5f), new Step.Emit(new Cmd.Banner($"Combat {combat}", 1.3f)), new Step.Pause(0.15f) };
        for (int i = 0; i < m.Foes.Count; i++)
        {
            if (i > 0) intro.Add(new Step.Pause(0.2f));
            intro.Add(new Step.Emit(new Cmd.Spawn(i)));
        }
        intro.Add(new Step.Pause(1.3f - 0.15f - 0.2f * (m.Foes.Count - 1)));
        intro.Add(new Step.StartPlayerTurn());
        return Out.Of(m.Then([.. intro]), new Cmd.NewCombat(), new Cmd.Fade(1, 0, 0.5f));
    }

    // ---- Player turn (SPEC 2) ----

    static Out StartPlayerTurn(Model m)
    {
        var draws = Enumerable.Repeat<Step>(new Step.Resolve(new ElmEffect.Draw(), Who.Player, null), Rules.HandSize);
        return Out.Of(
            (m with { Turn = m.Turn + 1, Player = m.Player with { Block = 0 }, Energy = Rules.MaxEnergy, UndoPoint = null })
                .Then([new Step.Pause(0.6f), .. draws, new Step.AwaitChoice()]),
            new Cmd.PulseIt(Pulse.Energy), new Cmd.Banner("Your Turn", 1.2f));
    }

    static Out ChooseCard(Model m, int id)
    {
        int i = m.Hand.FindIndex(c => c.Id == id);
        if (i < 0) return Out.Of(m);
        var card = m.Hand[i].Card;
        if (card.Cost > m.Energy)
            return Out.Of(m, new Cmd.ShakeCard(id),
                new Cmd.Float(Visuals.HandLayout(i, m.Hand.Count).pos - new Vector2(0, 160), "Not enough energy", new Color(255, 120, 110, 255)));
        return card.Target == CardTarget.Enemy
            ? Out.Of(m with { Mode = new Mode.Targeting(id) })
            : Play(m, id, null);
    }

    /// <summary>Pays, then scripts: show the card, its effects in order, discard it, back to the choice.</summary>
    static Out Play(Model m, int id, Who? target)
    {
        var card = m.Hand.Find(c => c.Id == id)!;
        var effects = card.Card.ElmEffects.Select(fx => (Step)new Step.Resolve(fx, Who.Player, target));
        var playing = m with
        {
            Energy = m.Energy - card.Card.Cost,
            Hand = m.Hand.Remove(card),
            Playing = card,
            Mode = new Mode.Busy(),
            UndoPoint = m with { Mode = new Mode.Choosing() }, // undo = go back to this very value
        };
        return Out.Of(playing.Then([new Step.Pause(0.22f), .. effects, new Step.FinishPlay(), new Step.AwaitChoice()]),
            new Cmd.PulseIt(Pulse.Energy));
    }

    static Out FinishPlay(Model m) => m.Playing is { } card
        ? Out.Of(m with { Playing = null, Discard = m.Discard.Add(card) }, new Cmd.PulseIt(Pulse.DiscardPile))
        : Out.Of(m);

    /// <summary>The choice a card was waiting for: discard the card, resume the script with the card's continuation.</summary>
    static Out DiscardPicked(Model m, Mode.PickingDiscard picking, int id)
    {
        var card = m.Hand.Find(c => c.Id == id);
        if (card is null) return Out.Of(m);
        var next = picking.Effect.Then(card.Card).Select(fx => (Step)new Step.Resolve(fx, Who.Player, picking.Target));
        return Out.Of(
            (m with { Hand = m.Hand.Remove(card), Discard = m.Discard.Add(card), Mode = new Mode.Busy() })
                .Then([new Step.Pause(0.15f), .. next]),
            new Cmd.PulseIt(Pulse.DiscardPile));
    }

    static Out Undo(Model m) => m.UndoPoint is { } before
        ? Out.Of(before with { Mouse = m.Mouse })
        : Out.Of(m);

    static Out EndTurn(Model m) => Out.Of(
        (m with { Mode = new Mode.Busy(), UndoPoint = null, Player = m.Player.TickDown() })
            .Then(new Step.DiscardHand(), new Step.StartEnemyTurn()));

    /// <summary>Discards the rightmost card, then schedules itself again until the hand is empty.</summary>
    static Out DiscardHand(Model m)
    {
        if (m.Hand.IsEmpty) return Out.Of(m);
        var last = m.Hand[^1];
        return Out.Of(
            (m with { Hand = m.Hand.RemoveAt(m.Hand.Count - 1), Discard = m.Discard.Add(last) })
                .Then(new Step.Pause(0.06f), new Step.DiscardHand()),
            new Cmd.PulseIt(Pulse.DiscardPile));
    }

    static Out DrawOne(Model m)
    {
        if (m.Hand.Count >= Rules.MaxHand)
            return Out.Of(m, new Cmd.Float(new Vector2(640, 470), "Hand is full", new Color(255, 200, 120, 255)));
        var cmds = new List<Cmd>();
        if (m.DrawPile.IsEmpty)
        {
            if (m.Discard.IsEmpty) return Out.Of(m);
            var (pile, seed) = Shuffle(m.Discard, m.Seed);
            m = m with { DrawPile = pile, Discard = [], Seed = seed };
            cmds.Add(new Cmd.Float(Visuals.DrawPilePos - new Vector2(0, 80), "Shuffle!", new Color(170, 200, 255, 255)));
        }
        var top = m.DrawPile[0];
        cmds.Add(new Cmd.PulseIt(Pulse.DrawPile));
        return Out.Of(m with { DrawPile = m.DrawPile.RemoveAt(0), Hand = m.Hand.Add(top) }, cmds);
    }

    // ---- Enemy turn (SPEC 3) ----

    static Out StartEnemyTurn(Model m)
    {
        var foes = m.Foes.Select(f => f with { Body = f.Body with { Block = 0 } }).ToImmutableList();
        var acts = Enumerable.Range(0, foes.Count).Select(i => (Step)new Step.FoeActs(i));
        return Out.Of(
            (m with { Foes = foes })
                .Then([new Step.Pause(0.9f), .. acts, new Step.EndEnemyTurn(), new Step.Pause(0.4f), new Step.StartPlayerTurn()]),
            new Cmd.Banner("Enemy Turn", 1.2f));
    }

    /// <summary>A living enemy lunges, then its intent's effects are scripted.</summary>
    static Out FoeActs(Model m, int i)
    {
        var who = new Who(i);
        if (!m.IsAlive(who)) return Out.Of(m);
        var foe = m.Foes[i];
        var effects = foe.Kind.ElmIntent(foe.Intent).Select(fx => (Step)new Step.Resolve(fx, who, Who.Player));
        return Out.Of(m.Then([new Step.Pause(0.2f), .. effects]), new Cmd.Lunge(who));
    }

    static Out EndEnemyTurn(Model m)
    {
        var cmds = new List<Cmd>();
        for (int i = 0; i < m.Foes.Count; i++)
        {
            var foe = m.Foes[i];
            if (!foe.Body.Alive) continue;
            (var intent, m) = RollIntent(m, foe.Kind, foe.Turn + 1);
            m = m with { Foes = m.Foes.SetItem(i, foe with { Body = foe.Body.TickDown(), Turn = foe.Turn + 1, Intent = intent }) };
            cmds.Add(new Cmd.IntentPop(i));
        }
        return Out.Of(m, cmds);
    }

    // ---- Effects (SPEC 4): the meaning of ElmEffect ----

    static Out Resolve(Model m, ElmEffect effect, Who actor, Who? target)
    {
        // From a dead enemy: skipped, no pause. Thorns are the exception: the hit
        // that kills a Bramble still pricks the player.
        if (!m.IsAlive(actor) && effect is not ElmEffect.Thorns) return Out.Of(m);
        switch (effect)
        {
            case ElmEffect.Hit hit:
            {
                var (victims, m1) = Pick(m, hit.To, actor, target);
                if (victims.Length == 0) return Out.Of(m);
                var cmds = new List<Cmd>();
                var reactions = new List<Step>();
                if (actor.IsPlayer) cmds.Add(new Cmd.Lunge(Who.Player));
                foreach (var v in victims)
                {
                    (m1, var hurt) = Strike(m1, actor, v, hit.Damage);
                    cmds.Add(hurt);
                    // A player hit on an enemy schedules that enemy's reactions (Thorns) right after this hit.
                    if (actor.IsPlayer && !v.IsPlayer)
                        reactions.AddRange(m1.Foes[v.Foe].Kind.ElmWhenHit.Select(fx => (Step)new Step.Resolve(fx, v, Who.Player)));
                }
                float pause = hit.To switch
                {
                    ElmTo.EveryEnemy => 0.3f,
                    ElmTo.RandomEnemy => 0.2f,
                    _ => actor.IsPlayer ? 0.25f : 0.3f,
                };
                return Out.Of(m1.Pause(pause).Then([.. reactions]), cmds);
            }
            case ElmEffect.Thorns thorns:
            {
                var (m1, hurt) = Wound(m, Who.Player, thorns.Damage);
                return Out.Of(m1.Pause(0.2f), hurt,
                    new Cmd.Float(Anchor(m, Who.Player) - new Vector2(0, 30), "Thorns", new Color(150, 220, 120, 255)));
            }
            case ElmEffect.DiscardChosen choose:
                // Nothing to choose: go on at once with no card. Else suspend the script on a choice.
                return m.Hand.IsEmpty
                    ? Out.Of(m.Then([.. choose.Then(null).Select(fx => (Step)new Step.Resolve(fx, actor, target))]))
                    : Out.Of(m with { Mode = new Mode.PickingDiscard(choose, target) });
            case ElmEffect.Block block:
            {
                var body = m.Body(actor);
                return Out.Of(m.WithBody(actor, body with { Block = body.Block + block.Amount }).Pause(actor.IsPlayer ? 0.15f : 0.25f),
                    new Cmd.Float(Anchor(m, actor), $"+{block.Amount} Block", new Color(130, 180, 255, 255)));
            }
            case ElmEffect.Apply apply:
            {
                var (victims, m1) = Pick(m, apply.To, actor, target);
                if (victims.Length == 0) return Out.Of(m);
                var cmds = new List<Cmd>();
                foreach (var v in victims)
                {
                    m1 = m1.WithBody(v, m1.Body(v).Add(apply.Status, apply.Amount));
                    cmds.Add(new Cmd.Float(Anchor(m1, v), $"+{apply.Amount} {apply.Status}", Visuals.StatusColor(apply.Status)));
                    if (!v.IsPlayer) cmds.Add(new Cmd.IntentPop(v.Foe));
                }
                return Out.Of(m1.Pause(apply.To == ElmTo.EveryEnemy ? 0.3f : 0.15f), cmds);
            }
            case ElmEffect.Draw:
            {
                var drawn = DrawOne(m);
                return drawn with { Model = drawn.Model.Pause(0.12f) };
            }
            case ElmEffect.GainEnergy gain:
                return Out.Of((m with { Energy = m.Energy + gain.Amount }).Pause(0.15f),
                    new Cmd.Float(Visuals.EnergyPos - new Vector2(0, 60), $"+{gain.Amount} Energy", new Color(255, 190, 80, 255)),
                    new Cmd.PulseIt(Pulse.Energy));
            case ElmEffect.LoseHp lose:
            {
                var body = m.Body(actor);
                int lost = Math.Min(body.Hp, lose.Amount);
                return Out.Of(m.WithBody(actor, body with { Hp = body.Hp - lost }).Pause(0.2f),
                    new Cmd.Flash(actor), new Cmd.Float(Anchor(m, actor), $"-{lost}", new Color(255, 80, 80, 255)));
            }
            case ElmEffect.Shout shout:
                return Out.Of(m.Pause(0.4f), new Cmd.Float(Anchor(m, actor), shout.Text, new Color(255, 210, 90, 255)));
            default:
                return Out.Of(m);
        }
    }

    /// <summary>Who an effect lands on, right now (random picks advance the seed).</summary>
    static (Who[] victims, Model next) Pick(Model m, ElmTo to, Who actor, Who? target)
    {
        var living = m.LivingFoes();
        switch (to)
        {
            case ElmTo.Self: return ([actor], m);
            case ElmTo.Target: return (target is { } t && m.IsAlive(t) ? [t] : [], m);
            case ElmTo.EveryEnemy: return (living, m);
            default:
                if (living.Length == 0) return ([], m);
                var (k, next) = m.Roll(living.Length);
                return ([living[k]], next);
        }
    }

    /// <summary>One hit: Rules.Damage, Block absorbs first, the rest is lost HP.</summary>
    static (Model, Cmd) Strike(Model m, Who from, Who to, int baseDamage)
    {
        var a = m.Body(from);
        int damage = Rules.Damage(baseDamage, a.Strength, a.Weak > 0, m.Body(to).Vulnerable > 0);
        return Wound(m, to, damage);
    }

    /// <summary>Damage already computed lands on a fighter: Block absorbs first, the rest is lost HP.</summary>
    static (Model, Cmd) Wound(Model m, Who to, int damage)
    {
        var d = m.Body(to);
        int absorbed = Math.Min(d.Block, damage);
        int lost = Math.Min(d.Hp, damage - absorbed);
        return (m.WithBody(to, d with { Block = d.Block - absorbed, Hp = d.Hp - lost }), new Cmd.Hurt(to, lost, damage));
    }

    static (ImmutableList<CardInst>, Seed) Shuffle(ImmutableList<CardInst> cards, Seed seed)
    {
        // Fisher-Yates on a private copy: no shared value is mutated.
        var a = cards.ToArray();
        for (int i = a.Length - 1; i > 0; i--)
        {
            (int j, seed) = seed.Next(i + 1);
            (a[i], a[j]) = (a[j], a[i]);
        }
        return ([.. a], seed);
    }

    /// <summary>NextIntent wants a System.Random: build one from the seed, so the model stays the only source of randomness.</summary>
    static (Intent, Model) RollIntent(Model m, Enemy kind, int turn)
    {
        (int s, m) = m.Roll(int.MaxValue);
        return (kind.NextIntent(turn, new Random(s)), m);
    }

    static Vector2 Anchor(Model m, Who w) => w.IsPlayer
        ? Visuals.PlayerHome - new Vector2(0, 110)
        : Visuals.EnemyHomes(m.Foes.Count)[w.Foe] - new Vector2(0, 70);

    // =========================================================================
    // SUBSCRIPTIONS: raw input -> messages (what was clicked on the last view)
    // =========================================================================

    static List<Msg> Subscriptions(Model m, float dt)
    {
        var msgs = new List<Msg> { new Msg.MouseMoved(Input.Mouse), new Msg.Tick(dt) };
        if (Input.LeftPressed) msgs.Add(ClickAt(m, Input.Mouse));
        if (Input.RightPressed || Input.KeyPressed(KeyboardKey.Escape)) msgs.Add(new Msg.PressedCancel());
        if (Input.KeyPressed(KeyboardKey.E)) msgs.Add(new Msg.PressedEndTurn());
        if (Input.KeyPressed(KeyboardKey.Z)) msgs.Add(new Msg.PressedUndo());
        return msgs;
    }

    static Msg ClickAt(Model m, Vector2 pos)
    {
        int card = Visuals.HandCardAt(pos, m.Hand.Count);
        if (card >= 0) return new Msg.ClickedCard(m.Hand[card].Id);
        int foe = FoeAt(m, pos);
        if (foe >= 0) return new Msg.ClickedEnemy(foe);
        if (Raylib.CheckCollisionPointRec(pos, Visuals.EndTurnButton)) return new Msg.ClickedEndTurn();
        return new Msg.ClickedNothing();
    }

    static int FoeAt(Model m, Vector2 pos)
    {
        if (m.Foes.IsEmpty) return -1;
        var homes = Visuals.EnemyHomes(m.Foes.Count);
        for (int i = 0; i < m.Foes.Count; i++)
            if (m.Foes[i].Body.Alive && Visuals.EnemyHitTest(pos, homes[i]))
                return i;
        return -1;
    }

    // =========================================================================
    // SHELL (impure): the current model, and view-only animation state
    // =========================================================================

    class Sprite { public float Flash, HitShake, LungeT, DisplayHp = -1; }
    sealed class FoeSprite : Sprite { public float SpawnT, DeathT, IntentPop; public bool Spawning; }
    sealed class CardSprite { public Vector2 Pos = Visuals.DrawPilePos; public float Rot, Scale = PileScale, Shake; }
    sealed record Floater(Vector2 Pos, string Text, Color Color, float Age);

    const float PileScale = 0.35f, PlayScale = 1.3f;

    static Model model = Model.Initial(new Seed(1));
    static readonly Dictionary<int, CardSprite> cardSprites = new();
    static readonly FoeSprite[] foeSprites = { new(), new(), new() };
    static Sprite playerSprite = new();
    static readonly List<Floater> floaters = new();
    static string bannerText = "";
    static float bannerT, bannerSeconds = 1;
    static float fadeFrom = 1, fadeTo = 1, fadeT, fadeSeconds;
    static float screenShake, energyPulse, drawPulse, discardPulse;

    public static void Init()
    {
        model = Model.Initial(new Seed((ulong)Game.Rng.NextInt64()));
        cardSprites.Clear();
        floaters.Clear();
        playerSprite = new Sprite();
        bannerText = "";
        fadeFrom = fadeTo = 1;
        screenShake = energyPulse = drawPulse = discardPulse = 0;
        Update(0);
    }

    /// <summary>The Elm runtime: messages in, new model and commands out.</summary>
    public static void Update(float dt)
    {
        foreach (var msg in Subscriptions(model, dt))
        {
            var (next, cmds) = Update(model, msg);
            model = next;
            foreach (var cmd in cmds)
                Execute(cmd);
        }
        Animate(dt);
    }

    static Sprite SpriteOf(Who w) => w.IsPlayer ? playerSprite : foeSprites[w.Foe];

    static void Execute(Cmd cmd)
    {
        switch (cmd)
        {
            case Cmd.Hurt h:
                var s = SpriteOf(h.Who);
                s.Flash = 1;
                s.HitShake = 1;
                AddFloater(Anchor(model, h.Who), h.Lost > 0 ? $"-{h.Lost}" : "Blocked",
                    h.Lost > 0 ? new Color(255, 90, 80, 255) : new Color(170, 200, 255, 255));
                screenShake = Math.Max(screenShake, h.Damage >= 12 ? 11 : h.Lost > 0 ? 5 : 2);
                break;
            case Cmd.Flash f: SpriteOf(f.Who).Flash = 1; break;
            case Cmd.Lunge l: SpriteOf(l.Who).LungeT = 0.001f; break;
            case Cmd.Float f: AddFloater(f.Pos, f.Text, f.Color); break;
            case Cmd.PulseIt { What: Pulse.Energy }: energyPulse = 1; break;
            case Cmd.PulseIt { What: Pulse.DrawPile }: drawPulse = 1; break;
            case Cmd.PulseIt: discardPulse = 1; break;
            case Cmd.IntentPop p: foeSprites[p.Foe].IntentPop = 1; break;
            case Cmd.Banner b: (bannerText, bannerT, bannerSeconds) = (b.Text, 0, b.Seconds); break;
            case Cmd.Fade f: (fadeFrom, fadeTo, fadeT, fadeSeconds) = (f.From, f.To, 0, f.Seconds); break;
            case Cmd.ShakeCard c when cardSprites.TryGetValue(c.CardId, out var cs): cs.Shake = 1; break;
            case Cmd.NewCombat:
                for (int i = 0; i < foeSprites.Length; i++) foeSprites[i] = new FoeSprite();
                break;
            case Cmd.Spawn sp: foeSprites[sp.Foe].Spawning = true; break;
        }
    }

    static void AddFloater(Vector2 pos, string text, Color color)
    {
        // Texts fired at the same spot in quick succession stack upwards.
        int recent = floaters.Count(f => f.Age < 0.35f && Vector2.Distance(f.Pos, pos) < 30);
        floaters.Add(new Floater(pos - new Vector2(0, 26 * recent), text, color, 0));
    }

    /// <summary>View-only animation: follows the model, never changes it.</summary>
    static void Animate(float dt)
    {
        void Common(Sprite s, Fighter body)
        {
            s.Flash = Math.Max(0, s.Flash - dt * 4);
            s.HitShake = Math.Max(0, s.HitShake - dt * 3);
            if (s.LungeT > 0) s.LungeT = s.LungeT + dt / 0.3f >= 1 ? 0 : s.LungeT + dt / 0.3f;
            s.DisplayHp = s.DisplayHp < 0 ? body.Hp : Visuals.Damp(s.DisplayHp, body.Hp, 4, dt);
        }
        Common(playerSprite, model.Player);
        for (int i = 0; i < model.Foes.Count; i++)
        {
            var s = foeSprites[i];
            Common(s, model.Foes[i].Body);
            if (s.Spawning) s.SpawnT = Math.Min(1, s.SpawnT + dt / 0.35f);
            s.DeathT = model.Foes[i].Body.Alive ? 0 : Math.Min(1, s.DeathT + dt / 0.7f);
            s.IntentPop = Math.Max(0, s.IntentPop - dt * 3);
        }

        for (int i = floaters.Count - 1; i >= 0; i--)
        {
            floaters[i] = floaters[i] with { Age = floaters[i].Age + dt };
            if (floaters[i].Age > 1.1f) floaters.RemoveAt(i);
        }
        bannerT += dt;
        fadeT += dt;
        screenShake = Visuals.Damp(screenShake, 0, 9, dt);
        energyPulse = Math.Max(0, energyPulse - dt * 3);
        drawPulse = Math.Max(0, drawPulse - dt * 3);
        discardPulse = Math.Max(0, discardPulse - dt * 3);

        // Cards slide towards where the model says they are.
        var seen = new HashSet<int>();
        void Follow(CardInst c, Vector2 pos, float rot, float scale, bool snap)
        {
            seen.Add(c.Id);
            if (!cardSprites.TryGetValue(c.Id, out var s))
                cardSprites[c.Id] = s = new CardSprite();
            if (snap) { s.Pos = pos; s.Rot = rot; s.Scale = scale; }
            s.Pos = Visuals.Damp(s.Pos, pos, 14, dt);
            s.Rot = Visuals.Damp(s.Rot, rot, 14, dt);
            s.Scale = Visuals.Damp(s.Scale, scale, 14, dt);
            s.Shake = Math.Max(0, s.Shake - dt * 2.5f);
        }
        int n = model.Hand.Count;
        int raised = RaisedIndex(model);
        for (int i = 0; i < n; i++)
        {
            if (i == raised)
            {
                var (p, r, sc) = Visuals.RaisedLayout(i, n);
                Follow(model.Hand[i], p, r, sc, false);
            }
            else
            {
                var (p, r) = Visuals.HandLayout(i, n);
                Follow(model.Hand[i], p, r, 1, false);
            }
        }
        if (model.Playing is { } playing) Follow(playing, Visuals.PlayPos, 0, PlayScale, false);
        foreach (var c in model.Discard) Follow(c, Visuals.DiscardPilePos, 0, PileScale, false);
        foreach (var c in model.DrawPile) Follow(c, Visuals.DrawPilePos, 0, PileScale, true);
        foreach (var id in cardSprites.Keys.Where(id => !seen.Contains(id)).ToList())
            cardSprites.Remove(id);
    }

    /// <summary>The hand card shown raised: the one being targeted with, or the hovered one.</summary>
    static int RaisedIndex(Model m) => m.Mode switch
    {
        Mode.Targeting t => m.Hand.FindIndex(c => c.Id == t.CardId),
        Mode.Choosing or Mode.PickingDiscard => Visuals.HandCardAt(m.Mouse, m.Hand.Count),
        _ => -1,
    };

    // =========================================================================
    // VIEW: draws the model (plus the shell's animation state)
    // =========================================================================

    public static void Draw()
    {
        var m = model;
        bool choosing = m.Mode is Mode.Choosing;
        bool targeting = m.Mode is Mode.Targeting;
        bool picking = m.Mode is Mode.PickingDiscard;
        int aimed = targeting ? FoeAt(m, m.Mouse) : -1;

        Visuals.BeginWorld(screenShake);
        Visuals.DrawBackground();
        var p = m.Player;
        Visuals.DrawPlayer(p.Hp, p.MaxHp, playerSprite.DisplayHp, p.Block, p.Strength, p.Weak, p.Vulnerable,
            playerSprite.Flash, playerSprite.HitShake, playerSprite.LungeT);

        if (!m.Foes.IsEmpty)
        {
            var homes = Visuals.EnemyHomes(m.Foes.Count);
            for (int i = 0; i < m.Foes.Count; i++)
            {
                var f = m.Foes[i];
                var s = foeSprites[i];
                var look = new EnemyLook
                {
                    Home = homes[i], Index = i,
                    Hp = f.Body.Hp, MaxHp = f.Body.MaxHp, Block = f.Body.Block,
                    Strength = f.Body.Strength, Weak = f.Body.Weak, Vulnerable = f.Body.Vulnerable,
                    DisplayHp = s.DisplayHp, Intent = f.Intent,
                    IntentDamage = Rules.Damage(f.Intent.Value, f.Body.Strength, f.Body.Weak > 0, p.Vulnerable > 0),
                    IntentPop = s.IntentPop, Flash = s.Flash, HitShake = s.HitShake, LungeT = s.LungeT,
                    SpawnT = s.SpawnT, DeathT = s.DeathT, Dead = !f.Body.Alive, Targeted = i == aimed,
                };
                Visuals.DrawEnemy(f.Kind, look);
            }
        }

        Visuals.DrawPiles(m.DrawPile.Count, m.Discard.Count, drawPulse, discardPulse);
        Visuals.DrawEnergy(m.Energy, Rules.MaxEnergy, energyPulse);
        bool canPlay = m.Hand.Any(c => c.Card.Cost <= m.Energy);
        Visuals.DrawEndTurnButton(choosing, choosing && Raylib.CheckCollisionPointRec(m.Mouse, Visuals.EndTurnButton), choosing && !canPlay);

        // Cards: flying to the discard pile, the hand (raised card on top), the card being played.
        void DrawCardOf(CardInst c, bool glow)
        {
            if (cardSprites.TryGetValue(c.Id, out var s))
                Visuals.DrawCard(c.Card, s.Pos, s.Rot, s.Scale, s.Shake, 1, glow, m.Energy);
        }
        foreach (var c in m.Discard)
            if (cardSprites.TryGetValue(c.Id, out var s) && Vector2.Distance(s.Pos, Visuals.DiscardPilePos) > 25)
                DrawCardOf(c, false);
        int raised = RaisedIndex(m);
        for (int i = 0; i < m.Hand.Count; i++)
            if (i != raised) DrawCardOf(m.Hand[i], picking || (choosing && m.Hand[i].Card.Cost <= m.Energy));
        if (raised >= 0) DrawCardOf(m.Hand[raised], targeting || picking || m.Hand[raised].Card.Cost <= m.Energy);
        if (m.Playing is { } playing) DrawCardOf(playing, true);

        if (targeting && raised >= 0)
        {
            var (cardPos, _, scale) = Visuals.RaisedLayout(raised, m.Hand.Count);
            Visuals.DrawTargetingArrow(cardPos - new Vector2(0, Visuals.CardH * scale / 2), m.Mouse, aimed >= 0);
        }

        foreach (var f in floaters)
            Visuals.DrawFloatingText(f.Pos - new Vector2(0, 45 * f.Age), f.Text, f.Color, 26, f.Age);
        Visuals.EndWorld();

        Visuals.BeginScreen();
        Visuals.DrawTopInfo(m.Combat, m.Turn, m.Deck.Count, targeting);
        if (picking) Visuals.DrawText("Choose a card to discard", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
        Visuals.DrawDebugLine(DebugLine(m));
        Visuals.DrawBanner(bannerText, bannerT / bannerSeconds);
        if (m.Mode is Mode.Ended e) Visuals.DrawEndScreen(e.Win, e.Time);
        if (m.Mode is Mode.Leaving l) Visuals.DrawEndScreen(l.Win, l.Time);
        Visuals.DrawFade(fadeSeconds > 0 ? Visuals.Lerp(fadeFrom, fadeTo, Math.Clamp(fadeT / fadeSeconds, 0, 1)) : fadeTo);
        Visuals.EndScreen();
    }

    /// <summary>Where the combat is: the mode, and the next step of the script.</summary>
    static string DebugLine(Model m)
    {
        string mode = m.Mode switch
        {
            Mode.Targeting t => $"Targeting(card {t.CardId})",
            Mode.Ended e => e.Win ? "Ended(victory)" : "Ended(defeat)",
            Mode.Leaving => "Leaving",
            Mode.PickingDiscard => "PickingDiscard (script suspended)",
            _ => m.Mode.GetType().Name,
        };
        string next = m.Script.IsEmpty ? "none" : m.Script[0] switch
        {
            Step.Pause p => $"Pause {p.Seconds:0.##}s",
            Step.Resolve { Effect: ElmEffect.DiscardChosen } r => $"Resolve DiscardChosen by {r.Actor}",
            Step.Resolve r => $"Resolve {r.Effect} by {r.Actor}",
            Step.FoeActs f => $"FoeActs({f.Index})",
            Step.Emit e => $"Emit {e.Cmd.GetType().Name}",
            var s => s.GetType().Name,
        };
        return $"Elm  mode: {mode}  next step: {next}  (+{Math.Max(0, m.Script.Count - 1)} queued, wait {Math.Max(0, m.Wait):0.00}s)  undo: {m.UndoDepth}";
    }
}
