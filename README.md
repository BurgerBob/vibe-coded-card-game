# Vibe coded card game

An original card game, vibe coded with AI agents.

Current state: a prototype of a deckbuilder combat loop (in the spirit of
Slay the Spire), in C# with [Raylib-cs](https://github.com/raylib-cs/raylib-cs),
written six times in six programming styles to compare them (report below).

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
- `F1` goes to the next implementation (starts a new run). `F11` toggles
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
  (behavior tree), `Gameplay_Elm.cs` (Elm architecture).
- Shared, style-neutral code: `Game.cs` (`Rules`: numbers and damage
  formula), `Input.cs`, `Visuals.cs` (drawing functions taking values).
- `Cards/` and `Enemies/`: one file each, saying what the card or enemy is.
  What it *does* is written once per style, in that style's region of the
  file.
- Test bot: `CG_BOT=<seconds> CG_IMPL=<style> dotnet CardGame/bin/Debug/net8.0/CardGame.dll`
  clicks at random, takes screenshots and writes `bot.log` (see `Program.cs`).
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
