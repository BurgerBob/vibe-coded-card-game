# Vibe coded card game

An original card game, vibe coded with AI agents.

Current state: a prototype of a deckbuilder combat loop (in the spirit of
Slay the Spire), in C# with [Raylib-cs](https://github.com/raylib-cs/raylib-cs).

## Build and run

- **Visual Studio 2022**: open `CardGame.sln`, press F5.
- **Command line**: `dotnet run --project CardGame`

Requires the .NET 8 SDK (or newer). NuGet restores Raylib-cs automatically.

## How to play

- A random 12-card deck is drawn from 15 cards at the start of a run.
- Each combat spawns 2 or 3 enemies among 5 types. Their intent is shown
  above their head.
- Click a card to play it; attacks on a single enemy then ask for a target
  (right click or Escape to cancel).
- **End Turn** button or the `E` key ends your turn.
- The window can be resized (the game scales and keeps its 16:9 ratio);
  `F11` toggles borderless fullscreen.
- `F1` goes to the next gameplay implementation (starts a new run).
- `Z` (Elm implementation only): undo the last card played this turn.
- Win to fight the next combat with the same deck and HP; lose to start a
  new run.

## Code layout

The combat loop exists in six implementations, all always compiled
(choose the startup one with `StartWith` in `Program.cs`, or press `F1`):

- `CardGame/Gameplay.cs`: state machine, one big `State` enum with flat
  variables and one `Update()` switch.
- `CardGame/Gameplay_Await_Async.cs`: the same sequence written with
  async/await (`Task.WhenAll`, `Task.WhenAny`, cancellation, async tweens),
  driven frame by frame on the main thread by a small scheduler.
- `CardGame/Gameplay_Iterator_Yield.cs`: the same sequence as coroutines
  (iterators with `yield return`: wait, sub-routines, `All`, `Race`), run by a
  small coroutine runner.
- `CardGame/Gameplay_State_Stack.cs`: pushdown automaton, one class per state
  on a stack (`Push`, `Pop`, `Replace`).
- `CardGame/Gameplay_Behavior_Tree.cs`: behavior tree, the sequence built as
  data (`Sequence`, `Selector`, `Race`, `Repeat`, `Wait`...) and ticked each
  frame.
- `CardGame/Gameplay_Elm.cs`: Elm architecture, an immutable model and a pure
  `Update(model, message)` returning the new model and effects. `Z` undoes
  the last card played.

Shared code:

- `CardGame/Game.cs`: what cards and enemies can do (action queue).
- `CardGame/Visuals.cs`: all the drawing.
- `CardGame/Cards/`: one file per card, base class `Card`.
- `CardGame/Enemies/`: one file per enemy, base class `Enemy`.
