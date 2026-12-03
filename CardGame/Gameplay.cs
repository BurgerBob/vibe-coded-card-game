using System.Numerics;
using Raylib_cs;

namespace CardGame;

/// <summary>
/// StateMachine implementation of SPEC.md: a classic finite state machine.
///
/// The whole combat is ONE enum State. Every variable of the game is a plain
/// static field right below it ("flat" state, no objects per entity: the
/// enemies and the hand are parallel arrays / lists indexed by position).
///
/// - Go(next) changes state and runs the entry actions of the new state
///   (one switch: what happens once, when a state starts).
/// - Update(dt) is one big switch on the current state (what happens every
///   frame in that state, and when to leave it).
/// - Draw() draws everything from the flat variables, whatever the state.
///
/// Waiting is a countdown: each state that lasts sets `timer` on entry and
/// does nothing until it reaches 0. Animations (hand cards, flashes, lunges,
/// floating texts...) are not states: they are numbers that ease toward
/// their target every frame in Animate(), whatever the state.
///
/// Card effects and enemy intents are data: each card / enemy declares a
/// list of opcodes (Op) in its own file. The states CardEffect and
/// EnemyEffect walk that list, one opcode at a time, waiting the pause that
/// Apply() returns after each one.
/// </summary>
public static class Gameplay
{
    // =====================================================================
    // Opcodes: what cards and enemies declare in their regions
    // =====================================================================

    public enum OpKind
    {
        // Player effects (cards). Deal / Vulnerable / Weak use the card's target.
        Deal, DealAll, DealRandom, Vulnerable, Weak, Block, Draw, Energy, Strength, LoseHp,
        // ChooseDiscard: the machine waits for the player to pick a hand card
        // (state ChooseDiscard); DealPerChosenCost then deals Amount x its cost.
        ChooseDiscard, DealPerChosenCost,
        // Enemy effects (intents). The source is the acting enemy.
        HitPlayer, WeakPlayer, EnemyBlock, BuffAllEnemies, Shout,
        // Enemy reactions to a player hit (queued, state HitReaction).
        Thorns,
    }

    /// <summary>One effect, resolved by the state machine in one step.</summary>
    public readonly record struct Op(OpKind Kind, int Amount, string Text = "")
    {
        public static Op Deal(int n) => new(OpKind.Deal, n);
        public static Op DealAll(int n) => new(OpKind.DealAll, n);
        public static Op DealRandom(int n) => new(OpKind.DealRandom, n);
        public static Op Vulnerable(int n) => new(OpKind.Vulnerable, n);
        public static Op Weak(int n) => new(OpKind.Weak, n);
        public static Op Block(int n) => new(OpKind.Block, n);
        public static Op Draw() => new(OpKind.Draw, 1);
        public static Op Energy(int n) => new(OpKind.Energy, n);
        public static Op Strength(int n) => new(OpKind.Strength, n);
        public static Op LoseHp(int n) => new(OpKind.LoseHp, n);
        public static Op HitPlayer(int n) => new(OpKind.HitPlayer, n);
        public static Op WeakPlayer(int n) => new(OpKind.WeakPlayer, n);
        public static Op EnemyBlock(int n) => new(OpKind.EnemyBlock, n);
        public static Op BuffAllEnemies(int n) => new(OpKind.BuffAllEnemies, n);
        public static Op Shout(string text) => new(OpKind.Shout, 0, text);
        public static Op ChooseDiscard() => new(OpKind.ChooseDiscard, 0);
        public static Op DealPerChosenCost(int n) => new(OpKind.DealPerChosenCost, n);
        public static Op Thorns(int n) => new(OpKind.Thorns, n);
    }

    // =====================================================================
    // THE state enum: every state of a run, in the order they happen
    // =====================================================================

    enum State
    {
        // Combat intro
        FadeIn,             // black fades out (0.5 s)
        CombatBanner,       // "Combat N" (1.3 s)
        EnemiesDrop,        // enemies drop in, one after the other
        // Player turn
        PlayerTurnStart,    // block 0, energy refill, "Your Turn", wait 0.6 s
        DrawCards,          // draw 5, one every 0.12 s
        ChooseCard,         // waiting for the player: hover, click a card, End Turn, Z
        Targeting,          // a targeted card is selected: waiting for an enemy click
        CardToCenter,       // the played card moves to the middle (0.22 s)
        CardEffect,         // the card's opcodes resolve one by one
        ChooseDiscard,      // mid-card (Fling): waiting for the player to pick a hand card, no cancel
        HitReaction,        // mid-card: enemy reactions to the last hit (thorns), 0.2 s each
        DiscardHand,        // end of turn: hand discarded, rightmost first, 0.06 s apart
        // Enemy turn
        EnemyTurnStart,     // "Enemy Turn", enemy block 0, wait 0.9 s
        NextEnemy,          // pick the next living enemy, left to right
        EnemyLunge,         // it lunges, 0.2 s
        EnemyEffect,        // its intent's opcodes resolve one by one
        EnemyTurnEnd,       // statuses tick, new intents, wait 0.4 s
        // End of combat
        Victory,            // end screen, click after 1 s
        Defeat,
        FadeToNextCombat,   // fade out (0.5 s), then next combat
        FadeToNewRun,       // fade out (0.5 s), then new run
    }

    // =====================================================================
    // All the variables, flat
    // =====================================================================

    static State state;
    static float timer;             // countdown: the state waits until it reaches 0
    static float stateTime;         // seconds since the state started

    // Run
    static readonly List<Card> deck = new();
    static int combat, turn;
    static uint rngState;           // our own random generator (xorshift), so undo can rewind it

    // Player
    const int PlayerMaxHp = Rules.StartHp;
    static int playerHp, playerBlock, playerStrength, playerWeak, playerVulnerable;
    static int energy, maxEnergy;
    static float playerDisplayHp, playerFlash, playerShake, playerLungeT;

    // Piles and hand (the hand is parallel lists: card + its animated layout)
    static readonly List<Card> drawPile = new(), discardPile = new();
    static readonly List<Card> hand = new();
    static readonly List<Vector2> handPos = new();
    static readonly List<float> handRot = new(), handScale = new(), handShake = new();
    static int drawsLeft;
    static int hovered = -1;        // hand card under the mouse while choosing
    static int selected = -1;       // hand card being targeted

    // Card being played
    static Card? playing;
    static int playTarget = -1;
    static Vector2 playPos;
    static float playRot, playScale;

    // Opcodes being resolved (card or enemy intent)
    static Op[] ops = Array.Empty<Op>();
    static int opIndex;
    static int actingEnemy;
    static int chosenCost;          // cost of the card discarded by ChooseDiscard (Fling)
    static readonly Queue<(Op op, int source)> reactions = new();  // pending hit reactions (thorns)

    // Enemies: parallel arrays, index = position left to right
    const int MaxEnemies = 3;
    static int enemyCount;
    static readonly Enemy[] enemyKind = new Enemy[MaxEnemies];
    static readonly Vector2[] enemyHome = new Vector2[MaxEnemies];
    static readonly int[] enemyHp = new int[MaxEnemies], enemyMaxHp = new int[MaxEnemies], enemyBlock = new int[MaxEnemies];
    static readonly int[] enemyStrength = new int[MaxEnemies], enemyWeak = new int[MaxEnemies], enemyVulnerable = new int[MaxEnemies];
    static readonly int[] enemyTurn = new int[MaxEnemies];
    static readonly Intent[] enemyIntent = new Intent[MaxEnemies];
    static readonly float[] enemyDisplayHp = new float[MaxEnemies], enemyIntentPop = new float[MaxEnemies];
    static readonly float[] enemyFlash = new float[MaxEnemies], enemyShake = new float[MaxEnemies], enemyLungeT = new float[MaxEnemies];
    static readonly float[] enemySpawnT = new float[MaxEnemies], enemyDeathT = new float[MaxEnemies];

    // Feedback
    static float screenShake, energyPulse, drawPulse, discardPulse, fade, endTime;
    static string bannerText = "";
    static float bannerAge, bannerLife;
    static readonly List<(Vector2 pos, string text, Color color, float size, float age)> floaters = new();
    static readonly List<(Card card, Vector2 from, float rot, float scale, float t)> flyingToDiscard = new();

    // Undo (bonus): one snapshot per card played this turn
    static readonly Stack<Snapshot> undo = new();

    // Timings (seconds)
    const float FadeTime = 0.5f, CombatBannerTime = 1.3f, DropTime = 0.15f, DropGap = 0.2f;
    const float TurnBannerTime = 1.0f, DrawDelay = 0.6f, DrawGap = 0.12f, PlayMoveTime = 0.22f, DiscardGap = 0.06f;
    const float EnemyTurnDelay = 0.9f, LungeDelay = 0.2f, NextTurnDelay = 0.4f, EndScreenDelay = 1f;
    const float ChosenDiscardPause = 0.15f;

    // =====================================================================
    // Entry points
    // =====================================================================

    public static void Init()
    {
        rngState = (uint)Environment.TickCount | 1;
        NewRun();
    }

    /// <summary>The state machine: one switch on the current state.</summary>
    public static void Update(float dt)
    {
        stateTime += dt;
        timer -= dt;
        hovered = state is State.ChooseCard or State.ChooseDiscard ? Visuals.HandCardAt(Input.Mouse, hand.Count) : -1;
        Animate(dt);

        switch (state)
        {
            case State.FadeIn:
                fade = Math.Clamp(timer / FadeTime, 0, 1);
                if (timer > 0) break;
                Go(State.CombatBanner);
                break;

            case State.CombatBanner:
                if (timer > 0) break;
                Go(State.EnemiesDrop);
                break;

            case State.EnemiesDrop:
                for (int e = 0; e < enemyCount; e++)
                    enemySpawnT[e] = Math.Clamp((stateTime - e * (DropTime + DropGap)) / DropTime, 0, 1);
                if (timer > 0) break;
                Go(State.PlayerTurnStart);
                break;

            case State.PlayerTurnStart:
                if (timer > 0) break;
                Go(State.DrawCards);
                break;

            case State.DrawCards:
                if (timer > 0) break;
                if (drawsLeft == 0) { Go(State.ChooseCard); break; }
                drawsLeft--;
                DrawOneCard();
                timer = DrawGap;
                break;

            case State.ChooseCard:
                if (Input.KeyPressed(KeyboardKey.Z) && undo.Count > 0) { Undo(); break; }
                if (Input.KeyPressed(KeyboardKey.E) || (Input.LeftPressed && OverEndTurn())) { Go(State.DiscardHand); break; }
                if (!Input.LeftPressed || hovered < 0) break;
                if (hand[hovered].Cost > energy)
                {
                    handShake[hovered] = 1;
                    Floater(handPos[hovered] - new Vector2(0, 150), "Not enough energy", new Color(255, 120, 110, 255), 26);
                }
                else if (hand[hovered].Target == CardTarget.Enemy)
                {
                    selected = hovered;
                    Go(State.Targeting);
                }
                else
                    PlayCard(hovered, -1);
                break;

            case State.Targeting:
                if (Input.RightPressed || Input.KeyPressed(KeyboardKey.Escape)) { selected = -1; Go(State.ChooseCard); break; }
                if (!Input.LeftPressed) break;
                int over = EnemyUnderMouse();
                if (over >= 0)
                    PlayCard(selected, over);
                else
                {
                    selected = -1;
                    Go(State.ChooseCard);
                }
                break;

            case State.CardToCenter:
                if (timer > 0) break;
                // The opcode list is loaded here, not on entering CardEffect:
                // CardEffect is re-entered (resumed) after ChooseDiscard and HitReaction.
                ops = playing!.FsmEffects;
                opIndex = 0;
                chosenCost = 0;
                Go(State.CardEffect);
                break;

            case State.CardEffect:
                if (timer > 0) break;
                if (reactions.Count > 0) { Go(State.HitReaction); break; }
                if (opIndex < ops.Length && ops[opIndex].Kind == OpKind.ChooseDiscard)
                {
                    opIndex++;
                    chosenCost = 0;
                    if (hand.Count > 0) Go(State.ChooseDiscard);   // empty hand: nothing to choose, 0 base damage
                    break;
                }
                if (opIndex < ops.Length) { timer = Apply(ops[opIndex++], -1); break; }
                // All effects done: the card flies to the discard pile, the choice resumes.
                flyingToDiscard.Add((playing!, playPos, playRot, playScale, 0));
                discardPile.Add(playing!);
                playing = null;
                Go(State.ChooseCard);
                break;

            case State.ChooseDiscard:
                // No cancel: only a left click on a hand card does something.
                if (!Input.LeftPressed || hovered < 0) break;
                chosenCost = hand[hovered].Cost;
                DiscardFromHand(hovered);
                Go(State.CardEffect);           // resume the card's opcodes where they were
                timer = ChosenDiscardPause;
                break;

            case State.HitReaction:
                if (timer > 0) break;
                if (reactions.Count == 0) { Go(State.CardEffect); break; }
                var (reaction, source) = reactions.Dequeue();
                timer = Apply(reaction, source);
                break;

            case State.DiscardHand:
                if (timer > 0) break;
                if (hand.Count == 0) { Go(State.EnemyTurnStart); break; }
                DiscardFromHand(hand.Count - 1);
                timer = DiscardGap;
                break;

            case State.EnemyTurnStart:
                if (timer > 0) break;
                Go(State.NextEnemy);
                break;

            case State.NextEnemy:
                do actingEnemy++; while (actingEnemy < enemyCount && !Alive(actingEnemy));
                Go(actingEnemy < enemyCount ? State.EnemyLunge : State.EnemyTurnEnd);
                break;

            case State.EnemyLunge:
                if (timer > 0) break;
                Go(State.EnemyEffect);
                break;

            case State.EnemyEffect:
                if (timer > 0) break;
                if (opIndex < ops.Length && Alive(actingEnemy)) { timer = Apply(ops[opIndex++], actingEnemy); break; }
                Go(State.NextEnemy);
                break;

            case State.EnemyTurnEnd:
                if (timer > 0) break;
                Go(State.PlayerTurnStart);
                break;

            case State.Victory:
            case State.Defeat:
                endTime += dt;
                if (endTime >= EndScreenDelay && Input.LeftPressed)
                    Go(state == State.Victory ? State.FadeToNextCombat : State.FadeToNewRun);
                break;

            case State.FadeToNextCombat:
            case State.FadeToNewRun:
                endTime += dt;
                fade = 1 - Math.Clamp(timer / FadeTime, 0, 1);
                if (timer > 0) break;
                if (state == State.FadeToNextCombat) StartCombat();
                else NewRun();
                break;
        }

        // Global transition: the combat ends as soon as one side is down,
        // whatever the state (mid-card, mid-enemy turn...).
        if (state is >= State.PlayerTurnStart and <= State.EnemyTurnEnd)
        {
            if (playerHp <= 0) Go(State.Defeat);
            else if (!Enumerable.Range(0, enemyCount).Any(Alive)) Go(State.Victory);
        }
    }

    /// <summary>Changes state and runs the entry actions of the new state.</summary>
    static void Go(State next)
    {
        state = next;
        stateTime = 0;
        timer = 0;
        switch (next)
        {
            case State.FadeIn:
                fade = 1;
                timer = FadeTime;
                break;
            case State.CombatBanner:
                Banner($"Combat {combat}", CombatBannerTime);
                timer = CombatBannerTime;
                break;
            case State.EnemiesDrop:
                timer = (enemyCount - 1) * (DropTime + DropGap) + DropTime;
                break;
            case State.PlayerTurnStart:
                turn++;
                playerBlock = 0;
                energy = maxEnergy;
                energyPulse = 1;
                undo.Clear();
                Banner("Your Turn", TurnBannerTime);
                timer = DrawDelay;
                break;
            case State.DrawCards:
                drawsLeft = Rules.HandSize;
                break;
            case State.CardToCenter:
                timer = PlayMoveTime;
                break;
            case State.DiscardHand:
                undo.Clear();
                playerWeak = Math.Max(0, playerWeak - 1);
                playerVulnerable = Math.Max(0, playerVulnerable - 1);
                break;
            case State.EnemyTurnStart:
                Banner("Enemy Turn", TurnBannerTime);
                for (int e = 0; e < enemyCount; e++) enemyBlock[e] = 0;
                actingEnemy = -1;
                timer = EnemyTurnDelay;
                break;
            case State.EnemyLunge:
                enemyLungeT[actingEnemy] = 0.001f;
                timer = LungeDelay;
                break;
            case State.EnemyEffect:
                ops = enemyKind[actingEnemy].FsmIntentOps(enemyIntent[actingEnemy]);
                opIndex = 0;
                break;
            case State.EnemyTurnEnd:
                for (int e = 0; e < enemyCount; e++)
                {
                    if (!Alive(e)) continue;
                    enemyWeak[e] = Math.Max(0, enemyWeak[e] - 1);
                    enemyVulnerable[e] = Math.Max(0, enemyVulnerable[e] - 1);
                    enemyTurn[e]++;
                    enemyIntent[e] = enemyKind[e].NextIntent(enemyTurn[e], NewRandom());
                    enemyIntentPop[e] = 1;
                }
                timer = NextTurnDelay;
                break;
            case State.Victory:
            case State.Defeat:
                // Whatever was going on is dropped.
                playing = null;
                selected = -1;
                ops = Array.Empty<Op>();
                reactions.Clear();
                undo.Clear();
                bannerLife = 0;
                endTime = 0;
                break;
            case State.FadeToNextCombat:
            case State.FadeToNewRun:
                timer = FadeTime;
                break;
        }
    }

    // =====================================================================
    // Run and combat setup
    // =====================================================================

    static void NewRun()
    {
        playerHp = PlayerMaxHp;
        deck.Clear();
        for (int i = 0; i < Rules.DeckSize; i++)
            deck.Add(Card.All[Rand(Card.All.Length)]());
        combat = 0;
        StartCombat();
    }

    static void StartCombat()
    {
        combat++;
        turn = 0;
        playerBlock = playerStrength = playerWeak = playerVulnerable = 0;
        maxEnergy = Rules.MaxEnergy;
        energy = 0;
        playerDisplayHp = playerHp;
        playerFlash = playerShake = playerLungeT = 0;

        drawPile.Clear();
        drawPile.AddRange(deck);
        Shuffle(drawPile);
        discardPile.Clear();
        hand.Clear(); handPos.Clear(); handRot.Clear(); handScale.Clear(); handShake.Clear();
        flyingToDiscard.Clear();
        floaters.Clear();
        reactions.Clear();
        playing = null;
        selected = hovered = -1;
        undo.Clear();

        enemyCount = 2 + Rand(2);
        var homes = Visuals.EnemyHomes(enemyCount);
        for (int e = 0; e < enemyCount; e++)
        {
            enemyKind[e] = Enemy.All[Rand(Enemy.All.Length)]();
            enemyHome[e] = homes[e];
            enemyMaxHp[e] = enemyKind[e].MinHp + Rand(enemyKind[e].MaxHpRoll - enemyKind[e].MinHp + 1);
            enemyHp[e] = enemyMaxHp[e];
            enemyDisplayHp[e] = enemyHp[e];
            enemyBlock[e] = enemyStrength[e] = enemyWeak[e] = enemyVulnerable[e] = enemyTurn[e] = 0;
            enemyIntent[e] = enemyKind[e].NextIntent(0, NewRandom());
            enemyIntentPop[e] = enemyFlash[e] = enemyShake[e] = enemyLungeT[e] = enemySpawnT[e] = enemyDeathT[e] = 0;
        }
        Go(State.FadeIn);
    }

    // =====================================================================
    // Actions used by the states
    // =====================================================================

    static void PlayCard(int i, int target)
    {
        PushUndo();
        playing = hand[i];
        playTarget = target;
        energy -= playing.Cost;
        energyPulse = 1;
        playPos = handPos[i];
        playRot = handRot[i];
        playScale = handScale[i];
        RemoveFromHand(i);
        selected = -1;
        Go(State.CardToCenter);
    }

    static void DrawOneCard()
    {
        if (hand.Count >= Rules.MaxHand)
        {
            Floater(new Vector2(640, 440), "Hand is full", new Color(255, 200, 120, 255), 28);
            return;
        }
        if (drawPile.Count == 0)
        {
            if (discardPile.Count == 0) return;
            drawPile.AddRange(discardPile);
            discardPile.Clear();
            Shuffle(drawPile);
            Floater(Visuals.DrawPilePos - new Vector2(0, 80), "Shuffle!", Color.White, 24);
        }
        var card = drawPile[^1];
        drawPile.RemoveAt(drawPile.Count - 1);
        drawPulse = 1;
        hand.Add(card);
        handPos.Add(Visuals.DrawPilePos);
        handRot.Add(0);
        handScale.Add(0.35f);
        handShake.Add(0);
    }

    static void DiscardFromHand(int i)
    {
        flyingToDiscard.Add((hand[i], handPos[i], handRot[i], handScale[i], 0));
        discardPile.Add(hand[i]);
        RemoveFromHand(i);
    }

    static void RemoveFromHand(int i)
    {
        hand.RemoveAt(i); handPos.RemoveAt(i); handRot.RemoveAt(i); handScale.RemoveAt(i); handShake.RemoveAt(i);
    }

    /// <summary>Resolves one opcode. source: -1 for the player, else the acting enemy.
    /// Returns the pause before the next one (0 = skipped).</summary>
    static float Apply(Op op, int source)
    {
        int n = op.Amount;
        switch (op.Kind)
        {
            case OpKind.Deal:
            case OpKind.DealPerChosenCost:
                if (!Alive(playTarget)) return 0;
                playerLungeT = 0.001f;
                HitEnemy(playTarget, op.Kind == OpKind.Deal ? n : n * chosenCost);
                return 0.25f;
            case OpKind.ChooseDiscard:
                return 0; // handled by the CardEffect state (it switches to ChooseDiscard)
            case OpKind.DealAll:
            {
                var targets = Enumerable.Range(0, enemyCount).Where(Alive).ToArray();
                if (targets.Length == 0) return 0;
                playerLungeT = 0.001f;
                foreach (int e in targets) HitEnemy(e, n);
                return 0.3f;
            }
            case OpKind.DealRandom:
            {
                var targets = Enumerable.Range(0, enemyCount).Where(Alive).ToArray();
                if (targets.Length == 0) return 0;
                playerLungeT = 0.001f;
                HitEnemy(targets[Rand(targets.Length)], n);
                return 0.2f;
            }
            case OpKind.Vulnerable:
            case OpKind.Weak:
                if (!Alive(playTarget)) return 0;
                var status = op.Kind == OpKind.Weak ? StatusKind.Weak : StatusKind.Vulnerable;
                if (status == StatusKind.Weak) enemyWeak[playTarget] += n;
                else enemyVulnerable[playTarget] += n;
                enemyIntentPop[playTarget] = 1;
                Floater(EnemyTextPos(playTarget), $"+{n} {status}", Visuals.StatusColor(status), 26);
                return 0.15f;
            case OpKind.Block:
                playerBlock += n;
                Floater(PlayerTextPos(), $"+{n} Block", BlockColor, 28);
                return 0.15f;
            case OpKind.Draw:
                DrawOneCard();
                return 0.12f;
            case OpKind.Energy:
                energy += n;
                energyPulse = 1;
                Floater(Visuals.EnergyPos - new Vector2(0, 60), $"+{n} Energy", new Color(255, 190, 80, 255), 26);
                return 0.15f;
            case OpKind.Strength:
                playerStrength += n;
                Floater(PlayerTextPos(), $"+{n} Strength", Visuals.StatusColor(StatusKind.Strength), 26);
                return 0.15f;
            case OpKind.LoseHp:
                playerHp = Math.Max(0, playerHp - n);
                playerFlash = 1;
                Floater(PlayerTextPos(), $"-{n}", DamageColor, 34);
                return 0.2f;

            // Enemy opcodes: skipped if the source died meanwhile.
            case OpKind.HitPlayer:
                if (!Alive(source)) return 0;
                HurtPlayer(Rules.Damage(n, enemyStrength[source], enemyWeak[source] > 0, playerVulnerable > 0));
                return 0.3f;

            // Reaction opcodes (queued by HitEnemy): they run even if the
            // source died from the hit that triggered them.
            case OpKind.Thorns:
                HurtPlayer(n);
                Floater(PlayerTextPos() - new Vector2(0, 34), "Thorns", new Color(200, 230, 140, 255), 26);
                return 0.2f;
            case OpKind.WeakPlayer:
                if (!Alive(source)) return 0;
                playerWeak += n;
                Floater(PlayerTextPos(), $"+{n} Weak", Visuals.StatusColor(StatusKind.Weak), 26);
                return 0.15f;
            case OpKind.EnemyBlock:
                if (!Alive(source)) return 0;
                enemyBlock[source] += n;
                Floater(EnemyTextPos(source), $"+{n} Block", BlockColor, 28);
                return 0.25f;
            case OpKind.BuffAllEnemies:
                if (!Alive(source)) return 0;
                for (int e = 0; e < enemyCount; e++)
                {
                    if (!Alive(e)) continue;
                    enemyStrength[e] += n;
                    enemyIntentPop[e] = 1;
                    Floater(EnemyTextPos(e), $"+{n} Strength", Visuals.StatusColor(StatusKind.Strength), 26);
                }
                return 0.3f;
            case OpKind.Shout:
                if (!Alive(source)) return 0;
                Floater(EnemyTextPos(source), op.Text, new Color(255, 210, 90, 255), 32);
                return 0.4f;
        }
        return 0;
    }

    static void HitEnemy(int e, int baseDamage)
    {
        int damage = Rules.Damage(baseDamage, playerStrength, playerWeak > 0, enemyVulnerable[e] > 0);
        int lost = TakeHit(ref enemyBlock[e], ref enemyHp[e], damage);
        enemyFlash[e] = 1;
        enemyShake[e] = 1;
        screenShake = Math.Max(screenShake, lost >= 10 ? 9 : 4);
        Floater(EnemyTextPos(e), lost > 0 ? $"-{lost}" : "Blocked", lost > 0 ? DamageColor : BlockColor, 34);
        // The enemy's reactions to a hit (Bramble: thorns) wait in a queue;
        // the HitReaction state resolves them right after this effect.
        foreach (var reaction in enemyKind[e].FsmOnHitOps)
            reactions.Enqueue((reaction, e));
    }

    /// <summary>A hit on the player, already computed: Block first, then HP, with the hit feedback.</summary>
    static void HurtPlayer(int damage)
    {
        int lost = TakeHit(ref playerBlock, ref playerHp, damage);
        playerFlash = 1;
        playerShake = 1;
        screenShake = Math.Max(screenShake, lost >= 10 ? 10 : 5);
        Floater(PlayerTextPos(), lost > 0 ? $"-{lost}" : "Blocked", lost > 0 ? DamageColor : BlockColor, 34);
    }

    /// <summary>Block absorbs first, the rest is lost HP. Returns the HP lost.</summary>
    static int TakeHit(ref int block, ref int hp, int damage)
    {
        int absorbed = Math.Min(block, damage);
        block -= absorbed;
        int lost = Math.Min(hp, damage - absorbed);
        hp -= lost;
        return lost;
    }

    static bool Alive(int e) => e >= 0 && e < enemyCount && enemyHp[e] > 0;

    static int EnemyUnderMouse()
    {
        for (int e = 0; e < enemyCount; e++)
            if (Alive(e) && Visuals.EnemyHitTest(Input.Mouse, enemyHome[e]))
                return e;
        return -1;
    }

    static bool OverEndTurn()
    {
        var b = Visuals.EndTurnButton;
        var m = Input.Mouse;
        return m.X >= b.X && m.X <= b.X + b.Width && m.Y >= b.Y && m.Y <= b.Y + b.Height;
    }

    static readonly Color DamageColor = new(255, 90, 80, 255), BlockColor = new(130, 180, 255, 255);
    static Vector2 PlayerTextPos() => Visuals.PlayerHome - new Vector2(0, 110);
    static Vector2 EnemyTextPos(int e) => enemyHome[e] - new Vector2(0, 60);

    static void Floater(Vector2 pos, string text, Color color, float size) => floaters.Add((pos, text, color, size, 0));

    static void Banner(string text, float life)
    {
        bannerText = text;
        bannerAge = 0;
        bannerLife = life;
    }

    // ---- Random (our own generator, so undo can rewind it) -----------------

    static int Rand(int max)
    {
        rngState ^= rngState << 13;
        rngState ^= rngState >> 17;
        rngState ^= rngState << 5;
        return (int)(rngState % (uint)max);
    }

    static Random NewRandom() => new(Rand(int.MaxValue));

    static void Shuffle(List<Card> cards)
    {
        for (int i = cards.Count - 1; i > 0; i--)
        {
            int j = Rand(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }

    // =====================================================================
    // Animation: values easing toward their targets, every frame, any state
    // =====================================================================

    static void Animate(float dt)
    {
        playerDisplayHp = Visuals.Damp(playerDisplayHp, playerHp, 4, dt);
        playerFlash = Math.Max(0, playerFlash - dt * 4);
        playerShake = Math.Max(0, playerShake - dt * 3);
        if (playerLungeT > 0) playerLungeT = playerLungeT + dt / 0.3f >= 1 ? 0 : playerLungeT + dt / 0.3f;

        for (int e = 0; e < enemyCount; e++)
        {
            enemyDisplayHp[e] = Visuals.Damp(enemyDisplayHp[e], enemyHp[e], 4, dt);
            enemyIntentPop[e] = Math.Max(0, enemyIntentPop[e] - dt * 3);
            enemyFlash[e] = Math.Max(0, enemyFlash[e] - dt * 4);
            enemyShake[e] = Math.Max(0, enemyShake[e] - dt * 3);
            if (enemyLungeT[e] > 0) enemyLungeT[e] = enemyLungeT[e] + dt / 0.4f >= 1 ? 0 : enemyLungeT[e] + dt / 0.4f;
            enemyDeathT[e] = enemyHp[e] <= 0 ? Math.Min(1, enemyDeathT[e] + dt / 0.7f) : 0;
        }

        screenShake = Visuals.Damp(screenShake, 0, 10, dt);
        energyPulse = Math.Max(0, energyPulse - dt * 4);
        drawPulse = Math.Max(0, drawPulse - dt * 4);
        discardPulse = Math.Max(0, discardPulse - dt * 4);
        bannerAge += dt;

        for (int i = floaters.Count - 1; i >= 0; i--)
        {
            var f = floaters[i];
            f.age += dt;
            f.pos.Y -= 45 * dt;
            if (f.age >= 1.1f) floaters.RemoveAt(i);
            else floaters[i] = f;
        }

        for (int i = flyingToDiscard.Count - 1; i >= 0; i--)
        {
            var f = flyingToDiscard[i];
            f.t += dt / 0.3f;
            if (f.t >= 1) { flyingToDiscard.RemoveAt(i); discardPulse = 1; }
            else flyingToDiscard[i] = f;
        }

        // Hand cards ease toward their layout (raised when hovered / targeting).
        int raised = RaisedCard();
        for (int i = 0; i < hand.Count; i++)
        {
            Vector2 pos; float rot, scale = 1;
            if (i == raised) (pos, rot, scale) = Visuals.RaisedLayout(i, hand.Count);
            else (pos, rot) = Visuals.HandLayout(i, hand.Count);
            handPos[i] = Visuals.Damp(handPos[i], pos, 14, dt);
            handRot[i] = Visuals.Damp(handRot[i], rot, 14, dt);
            handScale[i] = Visuals.Damp(handScale[i], scale, 14, dt);
            handShake[i] = Math.Max(0, handShake[i] - dt * 2.5f);
        }

        if (playing != null)
        {
            playPos = Visuals.Damp(playPos, Visuals.PlayPos, 16, dt);
            playRot = Visuals.Damp(playRot, 0, 16, dt);
            playScale = Visuals.Damp(playScale, 1.35f, 16, dt);
        }
    }

    static int RaisedCard() => state is State.ChooseCard or State.ChooseDiscard ? hovered : state == State.Targeting ? selected : -1;

    // =====================================================================
    // Undo (bonus): a snapshot of the flat variables before each card
    // =====================================================================

    sealed class Snapshot
    {
        public Card[] Hand = Array.Empty<Card>(), DrawPile = Array.Empty<Card>(), DiscardPile = Array.Empty<Card>();
        public int Energy, Hp, Block, Strength, Weak, Vulnerable;
        public uint Rng;
        public int[] EHp = Array.Empty<int>(), EBlock = Array.Empty<int>(), EStrength = Array.Empty<int>();
        public int[] EWeak = Array.Empty<int>(), EVulnerable = Array.Empty<int>();
        public Intent[] EIntent = Array.Empty<Intent>();
    }

    static void PushUndo() => undo.Push(new Snapshot
    {
        Hand = hand.ToArray(), DrawPile = drawPile.ToArray(), DiscardPile = discardPile.ToArray(),
        Energy = energy, Hp = playerHp, Block = playerBlock,
        Strength = playerStrength, Weak = playerWeak, Vulnerable = playerVulnerable,
        Rng = rngState,
        EHp = (int[])enemyHp.Clone(), EBlock = (int[])enemyBlock.Clone(), EStrength = (int[])enemyStrength.Clone(),
        EWeak = (int[])enemyWeak.Clone(), EVulnerable = (int[])enemyVulnerable.Clone(),
        EIntent = (Intent[])enemyIntent.Clone(),
    });

    static void Undo()
    {
        var s = undo.Pop();
        // Cards still in hand keep their place; the others fly back from the discard pile.
        var oldHand = hand.ToList();
        var oldPos = handPos.ToList();
        hand.Clear(); handPos.Clear(); handRot.Clear(); handScale.Clear(); handShake.Clear();
        foreach (var card in s.Hand)
        {
            int old = oldHand.IndexOf(card);
            hand.Add(card);
            handPos.Add(old >= 0 ? oldPos[old] : Visuals.DiscardPilePos);
            handRot.Add(0);
            handScale.Add(old >= 0 ? 1 : 0.35f);
            handShake.Add(0);
        }
        flyingToDiscard.RemoveAll(f => hand.Contains(f.card));
        drawPile.Clear(); drawPile.AddRange(s.DrawPile);
        discardPile.Clear(); discardPile.AddRange(s.DiscardPile);
        energy = s.Energy; playerHp = s.Hp; playerBlock = s.Block;
        playerStrength = s.Strength; playerWeak = s.Weak; playerVulnerable = s.Vulnerable;
        rngState = s.Rng;
        s.EHp.CopyTo(enemyHp, 0); s.EBlock.CopyTo(enemyBlock, 0); s.EStrength.CopyTo(enemyStrength, 0);
        s.EWeak.CopyTo(enemyWeak, 0); s.EVulnerable.CopyTo(enemyVulnerable, 0);
        s.EIntent.CopyTo(enemyIntent, 0);
        energyPulse = 1;
        Floater(new Vector2(640, 440), "Undo", Color.White, 28);
    }

    // =====================================================================
    // Draw: everything, from the flat variables
    // =====================================================================

    public static void Draw()
    {
        bool choosing = state == State.ChooseCard;
        bool targeting = state == State.Targeting;
        int over = targeting ? EnemyUnderMouse() : -1;

        Visuals.BeginWorld(screenShake);
        Visuals.DrawBackground();
        Visuals.DrawPlayer(playerHp, PlayerMaxHp, playerDisplayHp, playerBlock, playerStrength, playerWeak, playerVulnerable,
                           playerFlash, playerShake, playerLungeT);

        for (int e = 0; e < enemyCount; e++)
        {
            var look = new EnemyLook
            {
                Home = enemyHome[e], Index = e,
                Hp = enemyHp[e], MaxHp = enemyMaxHp[e], Block = enemyBlock[e],
                Strength = enemyStrength[e], Weak = enemyWeak[e], Vulnerable = enemyVulnerable[e],
                DisplayHp = enemyDisplayHp[e], Intent = enemyIntent[e],
                IntentDamage = Rules.Damage(enemyIntent[e].Value, enemyStrength[e], enemyWeak[e] > 0, playerVulnerable > 0),
                IntentPop = enemyIntentPop[e], Flash = enemyFlash[e], HitShake = enemyShake[e], LungeT = enemyLungeT[e],
                SpawnT = enemySpawnT[e], DeathT = enemyDeathT[e], Dead = enemyHp[e] <= 0, Targeted = e == over,
            };
            Visuals.DrawEnemy(enemyKind[e], look);
        }

        Visuals.DrawPiles(drawPile.Count, discardPile.Count, drawPulse, discardPulse);
        Visuals.DrawEnergy(energy, maxEnergy, energyPulse);
        Visuals.DrawEndTurnButton(choosing, choosing && OverEndTurn(), choosing && !hand.Any(c => c.Cost <= energy));

        // Hand: the raised card last, on top.
        int raised = RaisedCard();
        for (int i = 0; i < hand.Count; i++)
            if (i != raised)
                Visuals.DrawCard(hand[i], handPos[i], handRot[i], handScale[i], handShake[i], 1, (choosing && hand[i].Cost <= energy) || state == State.ChooseDiscard, energy);
        if (raised >= 0 && raised < hand.Count)
            Visuals.DrawCard(hand[raised], handPos[raised], handRot[raised], handScale[raised], handShake[raised], 1,
                             hand[raised].Cost <= energy, energy);

        if (playing != null)
            Visuals.DrawCard(playing, playPos, playRot, playScale, 0, 1, true, playing.Cost);

        foreach (var f in flyingToDiscard)
        {
            float k = Visuals.EaseIn(f.t);
            var pos = Vector2.Lerp(f.from, Visuals.DiscardPilePos, k);
            Visuals.DrawCard(f.card, pos, Visuals.Lerp(f.rot, 0, k), Visuals.Lerp(f.scale, 0.35f, k), 0, 1, false, f.card.Cost);
        }

        if (targeting && selected >= 0 && selected < hand.Count)
        {
            var top = handPos[selected] - new Vector2(0, Visuals.CardH * handScale[selected] / 2);
            Visuals.DrawTargetingArrow(top, Input.Mouse, over >= 0);
        }

        foreach (var f in floaters)
            Visuals.DrawFloatingText(f.pos, f.text, f.color, f.size, f.age);
        Visuals.EndWorld();

        Visuals.BeginScreen();
        Visuals.DrawTopInfo(combat, turn, deck.Count, targeting);
        if (state == State.ChooseDiscard)
            Visuals.DrawText("Choose a card to discard", new Vector2(640, 470), 20, new Color(230, 220, 230, 255));
        Visuals.DrawDebugLine(DebugText());
        if (bannerLife > 0) Visuals.DrawBanner(bannerText, bannerAge / bannerLife);
        if (state is State.Victory or State.FadeToNextCombat) Visuals.DrawEndScreen(true, endTime);
        if (state is State.Defeat or State.FadeToNewRun) Visuals.DrawEndScreen(false, endTime);
        Visuals.DrawFade(fade);
        Visuals.EndScreen();
    }

    static string DebugText()
    {
        string text = $"State.{state}   t={stateTime:0.00}s";
        if (timer > 0) text += $"   timer={timer:0.00}s";
        if (state is State.CardEffect or State.EnemyEffect && opIndex > 0 && opIndex <= ops.Length)
            text += $"   op {opIndex}/{ops.Length} {ops[opIndex - 1].Kind}";
        if (state is State.EnemyLunge or State.EnemyEffect) text += $"   enemy #{actingEnemy} {enemyKind[actingEnemy].Name}";
        if (state == State.HitReaction) text += $"   reactions left {reactions.Count}";
        if (state == State.DrawCards) text += $"   draws left {drawsLeft}";
        if (undo.Count > 0) text += $"   undo {undo.Count}";
        return text;
    }
}
