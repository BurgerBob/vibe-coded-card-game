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
- `F1` switches between the two gameplay implementations (starts a new run).
- Win to fight the next combat with the same deck and HP; lose to start a
  new run.

## Code layout

The combat loop exists in two implementations, both always compiled
(choose the startup one with `StartWithAsync` in `Program.cs`, or press `F1`):

- `CardGame/Gameplay.cs`: state machine, one big `State` enum with flat
  variables and one `Update()` switch.
- `CardGame/Gameplay_Await_Async.cs`: the same sequence written with
  async/await (`Task.WhenAll`, `Task.WhenAny`, cancellation, async tweens),
  driven frame by frame on the main thread by a small scheduler.

Shared code:

- `CardGame/Game.cs`: what cards and enemies can do (action queue).
- `CardGame/Visuals.cs`: all the drawing.
- `CardGame/Cards/`: one file per card, base class `Card`.
- `CardGame/Enemies/`: one file per enemy, base class `Enemy`.
