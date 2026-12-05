# Vibe coded card game

An original card game, vibe coded with AI agents.

Current state: a prototype of a deckbuilder combat loop (in the spirit of
Slay the Spire), in C# with [Raylib-cs](https://github.com/raylib-cs/raylib-cs),
written six times in six programming styles to compare them, then six more
times in Lua, then once more in C# in an immediate-mode style (reports
below).

## Build and run

- **Visual Studio 2022**: open `CardGame.sln`, press F5 (startup project
  `CardGame`; `CardGame_Biased` is the frozen first attempt, see below).
- **Command line**: `dotnet run --project CardGame`

Requires the .NET 8 SDK (or newer). NuGet restores Raylib-cs automatically.

## How to play

- A random 12-card deck is drawn from 16 cards at the start of a run.
- Each combat spawns 2 or 3 enemies among 6 types. Their intent is shown
  above their head.
- Click a card to play it; attacks on a single enemy then ask for a target
  (right click or Escape to cancel). **Fling** asks you to discard a card
  from your hand; the **Bramble** hurts you back each time you hit it.
- **End Turn** button or the `E` key ends your turn.
- `Z` undoes the cards played this turn (every implementation).
- `F1` goes to the next implementation (starts a new run), through the seven
  C# ones then the six Lua ones. `F2` reloads the Lua scripts from disk. `F11` toggles
  borderless fullscreen; the window can be resized.
- Win to fight the next combat with the same deck and HP; lose to start a
  new run.

## Code layout

- `SPEC.md`: what the combat loop does. The reference for every
  implementation.
- Six implementations, all always compiled (startup one: `StartWith` in
  `Program.cs`, or `F1`):
  `Gameplay.cs` (state machine), `Gameplay_Await_Async.cs` (async/await),
  `Gameplay_Iterator_Yield.cs` (coroutines with `yield return`),
  `Gameplay_State_Stack.cs` (pushdown automaton), `Gameplay_Behavior_Tree.cs`
  (behavior tree), `Gameplay_Elm.cs` (Elm architecture). A seventh one came
  later: `Gameplay_Immediate.cs` (immediate mode, see the last section).
- Shared, style-neutral code: `Game.cs` (`Rules`: numbers and damage
  formula), `Input.cs`, `Visuals.cs` (drawing functions taking values).
- `Cards/` and `Enemies/`: one file each, saying what the card or enemy is.
  What it *does* is written once per style, in that style's region of the
  file.
- Test bot: `CG_BOT=<seconds> CG_IMPL=<style> dotnet CardGame/bin/Debug/net8.0/CardGame.dll`
  clicks at random, takes screenshots and writes `bot.log` (see `Program.cs`).
- `CardGame/Lua/`: six more implementations in Lua 5.4, run inside the
  game by [NLua](https://github.com/NLua/NLua). `GameplayLua.cs` loads
  `Lua/<style>/main.lua` and gives it one table, `game`, with the same
  neutral shared code (`Lua/API.md`). Each style has only its own folder.
- `CardGame_Biased/`: the first six implementations, all translated from
  the state machine. Frozen; kept to show the bias.

## Comparing the six styles

### Why a second attempt

The first six implementations (`CardGame_Biased/`) were written one after
the other, each translated from the first one, a state machine. They
inherited its phases and delays, and above all its shared API: cards put
actions in a queue that the loop interpreted one by one. That API suits a
state machine and hides what async/await or coroutines are good at, so
comparing those versions said little about the styles.

### Method

1. **A spec instead of a reference implementation.** `SPEC.md` describes
   the behaviour (rules, order, feedback, approximate delays) without any
   state vocabulary.
2. **Neutral shared code.** No action queue; drawing functions take plain
   values; input goes through `Input` so a bot can play; enemy intents are
   pure functions. Cards and enemies keep one file each, with one empty
   region per style: each style writes what a card does in its own way
   (a method, an opcode list, a subtree, data...).
3. **Six independent authors.** Each implementation was written by a
   separate AI agent (Claude), in its own git worktree, from the same brief.
   It saw only the spec and the shared code: no access to the archive, to
   the git history or to the other five.
4. **Same checks.** 0 warnings; a bot clicking at random for 150–300 s on
   several seeds without exception; screenshots checked; victory, defeat
   and new run reached with temporary forcing.
5. **A challenge.** Once all six worked, the same agents, now
   "maintainers", received a new requirement (`SPEC.md` section 11), merged
   from a branch that contained nothing of the other styles:
   - **Fling**, a card that stops in the middle of its effects to make the
     player choose a card to discard (no cancel), then deals damage based on
     it;
   - **Bramble**, an enemy with Thorns: after each hit of the player on it,
     the player takes a hit back, which can end the combat in the middle of
     a card.

   Each made it one commit, so the change can be measured.

**Limits.** All six authors are the same model, with the same habits; each
style was written once; line counts include comments; difficulty ratings
are the authors' own; no human has played the six versions side by side
yet. Read the numbers as indications, not measurements.

### Results

| | State machine | async/await | yield | State stack | Behavior tree | Elm |
|---|---|---|---|---|---|---|
| Main file, lines (code only) | 945 (762) | 967 (752) | 896 (716) | 1254 (978) | 1053 (840) | 935 (753) |
| Regions in card/enemy files, code lines | 38 | 120 | 124 | 111 | 40 | 51 |
| Infrastructure built first | none | frame scheduler, `SynchronizationContext` | coroutine runner (~130 l.) | stack machine (~100 l.) | node library (~345 l.) | step-queue interpreter |
| How a card is written | opcode array | async method | coroutine | array of effect states | subtree | effect data |
| Undo bonus | 65 lines | 45 lines | 35 lines | 60 lines | 45 lines | **10 lines** |
| Challenge: main file +/− | +76 / −14 | +59 / −9 | **+46 / −6** | +82 / −9 | +80 / −6 | +61 / −8 |
| Challenge: difficulty (1–5) | 2 | 2 | **1.5** | 2 | 2 | 2 |
| Challenge: restructuring | yes (a state re-entry) | no | no | small (effect base) | no | no |

All six implement the whole spec and the undo bonus, pass the bot runs,
and absorbed the challenge in one commit without breaking anything.

Twin Cut ("Deal 5 damage twice") in each style:

```csharp
// State machine: data, interpreted by the CardEffect state
FsmEffects => new[] { Op.Deal(5), Op.Deal(5) };
// async/await
await fx.Deal(target, 5); await fx.Deal(target, 5);
// yield
yield return Hit(target!, 5); yield return Hit(target!, 5);
// State stack: effect states pushed in order
new State[] { new HitEnemy(target!, 5), new HitEnemy(target!, 5) };
// Behavior tree
BT.Sequence(BT.Deal(5), BT.Deal(5));
// Elm: plain data, given a meaning by the pure Resolve function
[new ElmEffect.Hit(5, ElmTo.Target), new ElmEffect.Hit(5, ElmTo.Target)];
```

Fling (a choice in the middle of a card):

```csharp
// async/await: a choice is one more await, with a return value
Card? discarded = await fx.ChooseAndDiscard();
await fx.Deal(target, 5 * (discarded?.Cost ?? 0));
// yield: same, but an iterator cannot return a value, hence a Box
var discarded = new Box<Card?>();
yield return ChooseCardToDiscard(discarded);
yield return Hit(target!, 5 * (discarded.Value?.Cost ?? 0));
// State stack and Elm: the rest of the card becomes a function of the choice
new ChooseDiscard(chosen => new State[] { new HitEnemy(target!, 5 * (chosen?.Cost ?? 0)) })
new ElmEffect.DiscardChosen(chosen => [new ElmEffect.Hit(5 * (chosen?.Cost ?? 0), ElmTo.Target)])
// Behavior tree and state machine: the choice goes through a shared variable
BT.Sequence(BT.ChooseCardToDiscard(), BT.DealPerFlungCost(5));
new[] { Op.ChooseDiscard(), Op.DealPerChosenCost(5) };
```

### Findings

1. **Code versus data.** The state machine, the state stack, the behavior
   tree and Elm all turned card effects into *data* (opcodes, state
   objects, subtrees, an effect union) run by an interpreter they had to
   write. async/await and yield wrote effects as *code*, and their
   sequence reads like the spec, top to bottom. This is the biggest
   difference between the styles, and the one the biased first attempt
   hid.
2. **Following the sequence.** In async/await and yield, one turn is one
   method you read from top to bottom. In the state machine, each "do,
   then wait" step needs a state or a counter, and one step is spread over
   the enum, the entry actions (`Go`) and the `Update` switch. The state
   stack needed a "push in reverse order" trick to express "then". Elm had
   to put a script of steps *inside the model*, so "what comes next" is
   spread across step handlers. The behavior tree is declarative and
   readable, but every player input becomes a polled condition and every
   result goes through the blackboard.
3. **Ending the combat at any moment** was easy everywhere, each with a
   single mechanism: a global check after the switch, a cancelled token, a
   `Race` plus `finally`, a `PopUntil`, an `AbortWhen` decorator, emptying
   the script. One trap, in async/await: the code after the deciding hit
   keeps running until the next `await`, so thorns could have hurt the
   player after a victory. The author added an explicit check.
4. **A choice in the middle of a card** (Fling) costs almost nothing when
   effects are code (one more `await` / `yield return`). Data styles need a
   way to make "the rest of the card" depend on the choice: a continuation
   function in the data (state stack, Elm, where it is the first non-data
   value in the model), or a shared variable (state machine, behavior
   tree). The state machine was the only one to need a restructuring: a
   state now resumed after the choice used to load the card in its entry
   action, which restarted it.
5. **A reaction to a hit** (Thorns) was solved the same way by all six: an
   "on hit" hook in the `Enemy` base, run after each player hit. Data
   styles queue its effects; code styles await or yield it.
6. **Undo** is where Elm shines: the model is a value, so undo is "keep
   the previous model" (10 lines), and the seed in the model makes replays
   identical. The others copy a snapshot by hand (35–65 lines) and had to
   add their own seeded random generator.
7. **Infrastructure.** Only the state machine needs nothing. async/await
   needs a scheduler that requires real knowledge of the .NET runtime
   (continuations, `RunContinuationsAsynchronously`, fire-and-forget
   exceptions); yield needs a small runner; the behavior tree needs a node
   library of about 300 lines before any game code.
8. **Animation is per-frame everywhere.** Even the async and yield
   versions kept a per-frame "damping" pass for continuous motion (cards
   sliding, health bars, flashes). With immediate-mode drawing, every style
   ends up with a small `Update()` for visuals next to its sequence.
9. **Same reading of the spec.** The six authors independently made the
   same call on an ambiguous case (when the hit that kills the last enemy
   is on a Bramble, victory comes first and the thorns are dropped), and
   the same small deviations (discard counter). The spec, not the code,
   now carries the behaviour.

### Verdict (opinion)

For this kind of game (a timed sequence driven by player choices, with
interruptions), **coroutine styles fit best**: the shortest card code, the
easiest challenge, the sequence readable like the spec. **yield** was the
simplest overall (no runtime subtleties); **async/await** adds return
values and cancellation, at the price of a scheduler that needs expertise
and of care with fire-and-forget tasks.

- **Elm** is the choice when undo, replays, determinism or testing without
  a window matter: they come almost for free. But a timed sequence fights
  the pure update.
- The **state machine** needs no infrastructure and stays robust, but it
  grows with every step and spreads each step over several places.
- The **state stack** suits nested modal screens (targeting over the
  choice); it was the longest code.
- The **behavior tree** is excellent for declarative effects and
  interruptions, poor for player input and for passing values; it fits AI
  better than game flow.

## Lua: six more styles

### Why Lua

Lua has native **stackful** coroutines: a function called at any depth can
yield, and it can return a value. That removes what made the C# coroutine
styles awkward (a routine stack, a `Box<T>` for results, a scheduler that
needs expertise), so "async/await" and "yield" become one style. Lua (and
LÖVE) also have two idioms of their own worth comparing: **continuation
passing** with timers and callbacks (`hump.timer`-style), and a **queue of
closures** (an action queue, as in the biased first attempt and in Slay the
Spire itself).

### Method

The same as for C#, so the two sets can be compared:

- **Inside the same game.** The Lua versions run in the C# program with
  NLua (Lua 5.4) and switch with `F1` like the others. `GameplayLua.cs` is
  the only bridge: it loads `Lua/<style>/main.lua` (`init`, `update(dt)`,
  `draw`) and gives it one table, `game`: thin wrappers over `Rules`,
  `Input`, `Visuals` and the card / enemy catalog, numbers in and out, no
  game logic (`Lua/API.md`). The test bot drives them unchanged; a Lua error
  stops the bot with its traceback.
- **Six independent authors** (the same model as for C#), in parallel, each
  in its own worktree and its own folder. They read only `SPEC.md`,
  `API.md` and the shared C# code: not the C# implementations, not each
  other.
- **The challenge in two steps, as before.** The authors started from a
  branch where `SPEC.md` had no section 11 and the catalog had no Fling or
  Bramble. Once their version worked, they merged a branch restoring both
  and made the change in exactly one commit.
- The Lua state machine has the same constraint as `Gameplay.cs` (one set
  of states, flat variables, one big `if / elseif`). The other styles were
  told what their mechanism is and to avoid the others' (no `coroutine`
  outside the coroutine style, for instance).
- Same checks: bot runs on several seeds, screenshots, victory / defeat /
  undo with temporary forcing; then, after merging, every Lua version again
  on two new seeds.

### Results

Line counts: the whole style folder, cards and intents included (the
shared C# code is not counted), code only (no blank or comment lines).

| | Coroutines | State machine | State stack | Behavior tree | Continuations | Closure queue |
|---|---|---|---|---|---|---|
| Files | 8 | 2 | 11 | 8 | 9 | 8 |
| Code lines, first version | 706 | 637 | 788 | 828 | 721 | 708 |
| Code lines, after the challenge | 747 | 674 | 845 | 879 | 761 | 743 |
| Infrastructure built first | scheduler: `wait`, `run_until`, labels (~85 l.) | effect interpreter, animation pass (~150 l.) | stack and `State` base, leaf states (~140 l.) | node library and runner (~180 l.), effect builders (~70 l.) | timers, tweens, `each` / `all` (~65 l.) | action queue and builders (~80 l.) |
| How a card is written | function; effects yield inside | opcode list | list of effect states | list of subtrees | function taking a `done` callback | function returning actions |
| Undo | ~16 lines | ~35 lines | ~25 lines | ~15 lines | ~25 lines | ~30 lines |
| First version: difficulty (1–5) | 3 | 2.5 | 3 | 3 | 3 | **2** |
| Challenge: +/− lines | +58 / −9 | +53 / −9 | +96 / −12 | +93 / −23 | +84 / −34 | **+51 / −6** |
| Challenge: difficulty (1–5) | **1.5** | 2 | 2 | 2 | 2 | **1.5** |
| Challenge: restructuring | split damage out of the hit | copy the effect list, split the hit | one context per card, reactions on `Action` | effects take a value function, split the hit | helpers moved to a shared module | split the hit |

Undo counts exclude each version's own seeded random generator and deep
copy (about 10–25 lines, written by all six).

Twin Cut ("Deal 5. Deal 5."):

```lua
-- Coroutines: E.deal yields for its pause
["Twin Cut"] = function(target) E.deal(target, 5); E.deal(target, 5) end,
-- State machine: opcodes, interpreted by the effect states
["Twin Cut"] = { { "deal", 5 }, { "deal", 5 } },
-- State stack: one Action state pushed per effect
["Twin Cut"] = { E.deal(5), E.deal(5) },
-- Behavior tree: subtrees in a sequence
["Twin Cut"] = { E.deal(5), E.deal(5) },
-- Continuations: "then" is a callback
["Twin Cut"] = function(me, target, done)
  A.hit(me, target, 5, function()
    A.hit(me, target, 5, done) end)
end,
-- Closure queue: the actions to queue next
["Twin Cut"] = function(fx, t) return { fx.deal(t, 5), fx.deal(t, 5) } end,
```

Fling (a choice in the middle of a card):

```lua
-- Coroutines: a plain return value, no Box
local card = E.choose_discard()
E.deal(target, card and 5 * state.card(card).cost or 0)
-- Continuations: one more level of nesting per step
A.choose_hand_card(function(card)
  A.discard(card, function()
    A.hit(me, target, card and 5 * S.card_info(card).cost or 0, done) end) end)
-- Closure queue: the rest of the card is a function of the choice
fx.discard_chosen(function(cost) return { fx.deal(t, 5 * cost) } end)
-- State machine, state stack, behavior tree: a shared variable
{ { "choose_discard" }, { "deal_chosen", 5 } }
{ E.choose_discard, E.deal_chosen_cost(5) }
{ E.discard_chosen(), E.deal(function(bb) return 5 * bb.flung_cost end) }
```

### Findings

1. **Stackful coroutines deliver what C# needed two styles for.** Fling is
   two lines with a return value, like async/await, and the runtime is 85
   lines of plain Lua with nothing subtle in it (C# async needed a
   `SynchronizationContext`). Ending a combat is "stop resuming the child
   coroutine" (`run_until`). The challenge was among the two easiest.
2. **The same trap as C# async.** Code between two yields always runs to
   the end. In the coroutine version, the hit that kills the last enemy, if
   it is a Bramble, still applies its thorns before the end check, so the
   player can lose a combat they just won. The other five Lua authors, like
   the six C# ones, decided victory comes first; the C# async author had to
   add an explicit check for exactly this. Both readings fit the spec; the
   difference shows where each style checks "is it over?".
3. **The closure queue was the easiest to write and to change** (2/5, then
   the smallest challenge diff). It is the action queue of the biased first
   attempt, and it works well in Lua: a card returns the actions to run
   next, the end of combat clears the queue, and the debug line simply
   shows the next queued labels. Its costs: the flow is spread over what
   gets queued where (`next` versus `push`); a click that ends one waiting
   action must not be read again by the next one in the same frame; and
   closures capture state, so undo is safe only because it happens when
   the queue is empty.
4. **Continuations are coroutines written by hand.** Each "then" is one
   more nested function (Fling has three levels); every effect takes a
   `done` and must *not* call it once the combat is over; nothing says
   where the flow is, so the debug line needs labels set by hand. Fine for
   a tween or a one-shot timer, heavy for a whole combat. It made the
   largest challenge change (helpers had to move so effects could reach
   them).
5. **Code versus data matters less in Lua.** Table constructors and
   closures make every style's cards one-liners (`cards.lua` is about 20
   lines in every style; the C# per-style regions were 38–124 lines). What
   still differs is where the *flow* lives: straight-line code (coroutines),
   callbacks (continuations), a queue, states, or a tree.
6. **Data styles keep their C# shape.** The state machine, the stack and
   the tree again passed Fling's choice through a shared variable, and again
   needed small restructurings for the thorns. The state machine under its
   constraint was the shortest (20 states, "instant" states that do their
   work and move on); the stack and the tree stayed the longest.
7. **Lua is shorter, but not by much.** Against the C# versions of the same
   style (main file plus card and enemy regions): state machine 674 versus
   800 lines, coroutines 747 versus 840 (yield), state stack 845 versus
   1089, behavior tree 879 versus 880.
8. **Undo is cheap everywhere.** With all game state in plain tables, undo
   is a deep copy before each card (15–35 lines). In C# only Elm had that
   for free; in Lua every style does, provided it keeps visuals apart from
   game data (two authors had to split them). All six wrote their own
   seeded generator, because the state of `math.random` cannot be saved.
9. **The bridge was not in the way.** About 100 calls into C# per frame,
   no visible slowdown, the bot and `F1` work unchanged, and Lua errors come
   back with a traceback. Two authors misread `{x, y}` in `API.md` as an
   array (now fixed); one met Lua's rule that a call inside an argument
   list keeps only its first result (`game.mouse()`).

### Verdict (opinion)

- In Lua, **coroutines** are the clear choice for this kind of game: the
  readability of async/await without its runtime complexity. Decide early
  where "is it over?" is checked.
- The **closure queue** is a pragmatic runner-up: the easiest to write and
  to extend, at the price of a flow you reconstruct from what is queued.
- **Continuations** suit small timed effects, not a whole game flow.
- The **state machine**, **state stack** and **behavior tree** behave as in
  C#, slightly more compact.

**Limits**, as for C#: one model, one attempt per style, the authors' own
difficulty ratings, and no human has played the Lua versions side by side
yet.

## A seventh C# style: immediate mode

### Idea

Write the combat loop so that it reads like calls to an immediate-mode API
such as Dear ImGui. ImGui's three ideas, applied to *time* instead of only
to widgets:

1. **The code runs again from the top every frame.** The combat is one
   function, `Flow()`, written as a script. Steps already finished are
   passed through; the first unfinished one ends the frame (`return false`
   all the way up).
2. **A call returns the interaction**: `if (EndTurnButton(enabled))`,
   `Hand(mode)` returns the card clicked, the targeting and Fling's choice
   are modal popups (`Im.OpenPopup`, `Im.BeginPopupModal`...).
3. **The state is hidden in a storage indexed by IDs** (label hashed with
   an ID stack, `Im.PushID("play", n)`). Whatever no code reaches during a
   frame is forgotten at the end of it.

```csharp
if (!Im.Begin("player turn")) return true;          // skipped once finished
if (Im.Once("start")) { turn++; energy = Rules.MaxEnergy; Banner("Your Turn"); }
if (!Im.Wait("pause", 0.6f)) return false;          // the frame stops here
for (int i = 0; i < Rules.HandSize; i++)
{
    Im.PushID("draw", i);
    if (!DrawCard()) return false;
    Im.PopID();
}
```

Cards and enemies are the shortest of all styles: each effect is a step,
and `&&` stops at the first unfinished one.

```csharp
public override bool PlayImmediate() => GameplayImmediate.Hit(5) && GameplayImmediate.Hit(5);
public override bool PlayImmediate() =>                       // Fling
    GameplayImmediate.ChooseDiscard(out var chosen) && GameplayImmediate.Hit(5 * (chosen?.Cost ?? 0));
```

The file has two parts: `Im` (about 400 lines), a small generic
immediate-mode library (IDs, steps, popups, a draw list in layers like
ImDrawList, animation values keyed by `(name, object)`), and
`GameplayImmediate` (about 850 lines), the game itself.

### Findings

- **The end of combat at any moment is free.** `Flow()` checks
  `if (Over)` at the top every frame: the turn is no longer reached, so its
  steps are forgotten. Only the card in the middle of the screen has to be
  put away (one `Im.Once`). No cancellation token, no `finally`.
- **No animation field in the data.** Displayed HP, flashes, lunges, card
  positions, pulses: all are `Im.Follow`, `Im.Fire` / `Im.Pulse` values,
  kept while the scene asks for them. The data (`Fighter`, `Foe`, piles)
  is the rules only.
- **The pitfall is the one of ImGui: unstable IDs.** The code that is run
  again must take the same path, with the same IDs, up to the step that is
  waiting. Two places needed care: an enemy's intent changes at the end of
  the enemy turn, while its act would still be run again (fixed by
  sections, `Im.Begin` / `Im.End`, skipped once finished); and discarding
  the hand changes its size (the step's ID *is* the hand size, so
  discarding a card moves on to the next step by itself). Bugs of this kind
  would be silent: an effect played twice or skipped.
- **Undo is simple**: the data is plain, the choice being awaited is the
  only step alive, and the steps of the cards undone are forgotten.
- **Not comparable on the challenge**: written directly from the full
  `SPEC.md` (section 11 included), so the cost of Fling and the Bramble was
  not measured as for the other styles. Fling's choice was one more step
  with a popup; the thorns are a reaction run under the ID of the hit.

Tested with the bot (3 runs of 240 s, no exception, victories, defeats and
new runs), not yet played by hand.

## One piece of code in every implementation

The same moment of the spec in all thirteen versions: the **start of the
player turn** (SPEC.md section 2, steps 1 and 2). Block back to 0, Energy
refilled, banner "Your Turn", wait about 0.6 s, then draw 5 cards about
0.12 s apart. Twin Cut and Fling above show how a *card* is written; this
shows how the *flow* is written. The excerpts are cut down (undo, debug
traces and random seeds left out, marked `...`), not rewritten.

### C#

**State machine** (`Gameplay.cs`): the step is split across the entry
switch (`Go`) and the per-frame switch (`Update`), with a countdown.

```csharp
// Go(next): what happens once, when a state starts
case State.PlayerTurnStart:
    turn++;
    playerBlock = 0;
    energy = maxEnergy;
    energyPulse = 1;
    Banner("Your Turn", TurnBannerTime);
    timer = DrawDelay;                       // 0.6 s
    break;
case State.DrawCards:
    drawsLeft = Rules.HandSize;
    break;

// Update(dt): what happens every frame, and when to leave
case State.PlayerTurnStart:
    if (timer > 0) break;
    Go(State.DrawCards);
    break;
case State.DrawCards:
    if (timer > 0) break;
    if (drawsLeft == 0) { Go(State.ChooseCard); break; }
    drawsLeft--;
    DrawOneCard();
    timer = DrawGap;                         // 0.12 s
    break;
```

**async/await** (`Gameplay_Await_Async.cs`): reads like the spec; the
banner runs beside the turn (`Forget`), the token cancels it all.

```csharp
static async Task PlayerTurnAsync(CancellationToken ct)
{
    turn++;
    player.Block = 0;
    energy = maxEnergy;
    energyPulse = 1;
    Forget(Banner("Your Turn", 1.2f, ct));
    await Seconds(0.6f, ct);
    for (int i = 0; i < Rules.HandSize; i++)
        await DrawAsync(ct);                 // waits its own 0.12 s
    ...
}
```

**yield** (`Gameplay_Iterator_Yield.cs`): the same shape, with
`yield return` instead of `await`.

```csharp
static IEnumerator PlayerTurn()
{
    turn++;
    Hero.Block = 0;
    energy = Rules.MaxEnergy;
    Pulse(v => energyPulse = v);
    ShowBanner("Your Turn");
    yield return Wait(0.6f);
    for (int i = 0; i < Rules.HandSize; i++)
        yield return DrawCard();             // waits its own 0.12 s
    ...
}
```

**State stack** (`Gameplay_State_Stack.cs`): the turn is a state that
pushes the rest of the turn as a sequence of states, then pops.

```csharp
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
```

**Behavior tree** (`Gameplay_Behavior_Tree.cs`): the sequence is data;
the actions are plain methods (`StartPlayerTurn`).

```csharp
static BT.Node PlayerTurn() => Sequence(
    Do(StartPlayerTurn),                     // turn++, block 0, energy, banner
    Wait(0.6f),
    Repeat(Rules.HandSize, BT.Draw()).Named("Draw"),
    UntilFailure(Sequence(...)),             // the choices
    ...);
```

**Elm** (`Gameplay_Elm.cs`): a pure function returns the new model, the
steps still to run (`Then`) and the side effects for the view (`Cmd`).

```csharp
static Out StartPlayerTurn(Model m)
{
    var draws = Enumerable.Repeat<Step>(new Step.Resolve(new ElmEffect.Draw(), Who.Player, null), Rules.HandSize);
    return Out.Of(
        (m with { Turn = m.Turn + 1, Player = m.Player with { Block = 0 }, Energy = Rules.MaxEnergy, UndoPoint = null })
            .Then([new Step.Pause(0.6f), .. draws, new Step.AwaitChoice()]),
        new Cmd.PulseIt(Pulse.Energy), new Cmd.Banner("Your Turn", 1.2f));
}
```

**Immediate mode** (`Gameplay_Immediate.cs`): called every frame from the
top; finished steps are passed through, the first unfinished one ends the
frame.

```csharp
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
        ...
    }
    if (!Im.Wait("pause", 0.6f)) return false;
    for (int i = 0; i < Rules.HandSize; i++)
    {
        Im.PushID("draw", i);
        if (!DrawCard()) return false;       // a step with its own 0.12 s
        Im.PopID();
    }
    ...
}
```

### Lua

**Coroutines** (`Lua/coroutine/flow.lua`): the shortest; `wait` yields.

```lua
local function player_turn()
  local p = S.player
  S.turn = S.turn + 1
  p.block = 0
  S.energy = S.max_energy
  fx.energy_pulse = 1
  fx.banner("Your Turn", 1.2)
  wait(0.6)
  step("draw " .. game.rules.hand_size, function()
    for _ = 1, game.rules.hand_size do E.draw() end
  end)
  step("choose", choose)
  ...
end
```

**State machine** (`Lua/state_machine/main.lua`): one big `if` /
`elseif`, as in `Gameplay.cs`, with one state more for the pause.

```lua
elseif state == PLAYER_TURN_START then
  turn = turn + 1
  block = 0
  energy = max_energy
  energy_pulse = 1
  show_banner("Your Turn", 1.0)
  set_state(PLAYER_BANNER, 0.6)

elseif state == PLAYER_BANNER then
  if timer <= 0 then
    draws_left = RULES.hand_size
    set_state(PLAYER_DRAW)
  end

elseif state == PLAYER_DRAW then
  if timer <= 0 then
    if draws_left == 0 then
      set_state(CHOOSE)
    else
      draw_one()
      draws_left = draws_left - 1
      timer = 0.12
    end
  end
```

**State stack** (`Lua/state_stack/turns.lua`): same idea as in C#.

```lua
function PlayerTurn:enter()
  S.turn = S.turn + 1
  S.player.block = 0
  S.energy = S.max_energy
  fx.energy_pulse = 1
  W.banner("Your Turn", 1.0)
  local seq = { Wait.new(0.6) }
  for _ = 1, game.rules.hand_size do seq[#seq + 1] = Action.new(E.draw) end
  seq[#seq + 1] = player.Choice.new()
  seq[#seq + 1] = EndPlayerTurn.new()
  self:push_sequence(seq)
end
```

**Behavior tree** (`Lua/behavior_tree/flow.lua`): the whole turn as one
table of nodes.

```lua
local player_turn = bt.seq{ name = "Player turn",
  bt.act("Start", function(bb) W.start_player_turn(bb) bb.turn_over = false end),
  bt.wait(0.6),
  bt.times(game.rules.hand_size, bt.seq{ name = "Draw", bt.act(nil, W.draw_card), bt.wait(0.12) }),
  bt.repeat_until(function(bb) return bb.turn_over end, choice, "Choices"),
  ...
}
```

**Continuations** (`Lua/continuations/combat.lua`): each "then" is one
more nested callback.

```lua
function C.player_turn(done)
  S.turn = S.turn + 1
  S.player.block = 0
  S.energy = S.max_energy
  S.vis.energy_pulse = 1
  banner("Your Turn", 1.0)
  S.wait(0.6, function()
    flow.times(rules.hand_size, function(_, again) A.draw(again) end, function()
      C.choose(function() C.end_player_turn(done) end)
    end)
  end)
end
```

**Closure queue** (`Lua/closure_queue/combat.lua`): the turn queues the
actions that come next.

```lua
function C.player_turn()
  return A.once("start of player turn", function()
    local S = W.S
    S.turn = S.turn + 1
    S.player.block = 0
    S.energy = S.max_energy
    W.V.energy_pulse = 1
    W.banner("Your Turn")
    W.Q:next(A.wait(0.6, "banner: Your Turn"))
    for i = 1, R.hand_size do W.Q:next(fx.draw(("draw %d/%d"):format(i, R.hand_size))) end
    W.Q:next(C.choose())
  end)
end
```

### What it shows

- **Written as a sequence, read top to bottom**: async/await, yield, Lua
  coroutines, immediate mode. The code follows the order of the spec.
- **Sequence built as data, then run**: state stack, behavior tree, Elm,
  closure queue. Short to write; the waits are objects in a list.
- **Sequence spread over states**: the two state machines. Each pause
  becomes one more state and a countdown; the order of the spec is no
  longer visible in one place.
- **Sequence as nesting**: continuations. Each step indents the next one.
