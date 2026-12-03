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
- Win to fight the next combat with the same deck and HP; lose to start a
  new run.

## Code layout

- `CardGame/Gameplay.cs`: the whole combat sequence, as one big `State` enum
  with flat variables.
- `CardGame/Cards/`: one file per card, base class `Card`.
- `CardGame/Enemies/`: one file per enemy, base class `Enemy`.
