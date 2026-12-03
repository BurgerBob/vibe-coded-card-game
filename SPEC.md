# Combat loop specification

What the combat loop of the game must do, whatever the way it is coded.
Every gameplay implementation follows this document. It describes
behaviour only: how the code is organised is up to each implementation.

Durations marked "about" are indicative: keep them close, exact values
do not matter.

## 1. Run and combats

- **New run**: the player has 70 / 70 HP. The deck is 12 cards, each one
  picked uniformly at random (repeats allowed) among the 16 cards of
  sections 6 and 11. Then the first combat starts.
- **Combat start**:
  - the combat number goes up by 1 (the first combat of a run is 1);
  - the player keeps their HP; Block 0, no status, max Energy 3;
  - the draw pile is the whole deck, shuffled; hand and discard pile are
    empty;
  - 2 or 3 enemies (equal odds), each type picked uniformly among the 6
    types of sections 7 and 11 (repeats allowed), placed left to right at
    `Visuals.EnemyHomes(count)`;
  - each enemy rolls its max HP between its two bounds (inclusive) and
    starts at full HP, with no Block or status, its turn counter at 0 and
    its first intent `NextIntent(0, rng)`.
- **Transition in**: the screen fades in from black (about 0.5 s), then a
  banner "Combat N" (about 1.3 s). Enemies drop into place one after the
  other (about 0.15 s, then 0.2 s between two enemies).
- Then turns alternate, player first, until the combat ends (section 5).

## 2. Player turn

1. The turn number goes up by 1 (shown as "Turn N"). Player Block goes
   back to 0, Energy is refilled to its max (energy counter pulse), and a
   banner "Your Turn" shows.
2. After about 0.6 s, the player draws 5 cards, one by one (about 0.12 s
   apart). Each drawn card flies from the draw pile to the hand.
3. The player then chooses, as many times as they want:
   - **Hovering** a hand card raises and enlarges it. Cards the player can
     afford (cost ≤ energy) glow while a choice is awaited.
   - **Clicking a card they cannot afford**: the card shakes, a text "Not
     enough energy" appears above it. Nothing else.
   - **Clicking an affordable card that needs a target** (`Target ==
     Enemy`): targeting. The card stays raised; an arrow goes from the top
     of the card to the mouse (red when over a living enemy, which shows a
     reticle); a hint "Click an enemy - right click to cancel" shows.
     - Clicking a living enemy plays the card on it.
     - Right click, Escape, or a click anywhere else cancels: back to the
       choice, the card returns to the hand.
   - **Clicking an affordable card without target** plays it at once.
   - **End Turn**: clicking the End Turn button, or the E key. The button
     is enabled only while a choice is awaited; it grows when hovered and
     glows when no card in hand is affordable.
4. **Playing a card**: the energy is paid (energy pulse), the card leaves
   the hand, goes to the middle of the screen (`Visuals.PlayPos`, bigger,
   upright, highlighted) for about 0.22 s, then its effects (section 6)
   resolve in order, one at a time. The card flies to the discard pile.
   The player cannot do anything until all its effects are resolved; then
   the choice resumes.
5. **End of the turn**: the player's Weak and Vulnerable go down by 1
   (not below 0). The hand is discarded one card at a time, rightmost
   first (about 0.06 s apart), each card flying to the discard pile.

**Drawing a card** (start of turn or card effect):
- hand already at 10 cards: text "Hand is full", nothing drawn;
- draw pile empty: if the discard pile is empty too, nothing happens;
  else the discard pile is shuffled into the draw pile (text "Shuffle!"
  near the draw pile, pile pulse), then the card is drawn;
- the drawn card is the top of the draw pile; the draw pile pulses.

The pile counters show the number of cards in each pile (a card still
flying to the discard pile may be counted only when it lands).

## 3. Enemy turn

1. Banner "Enemy Turn". Every enemy's Block goes back to 0.
2. After about 0.9 s, each living enemy acts in turn, left to right: it
   lunges (towards the player for an attack intent, a small hop up
   otherwise), and about 0.2 s later its intent executes (section 7),
   effect by effect.
3. Then every living enemy: Weak and Vulnerable go down by 1 (not below
   0), its turn counter goes up by 1, it picks its next intent with
   `NextIntent(turn, rng)` (the intent label pops).
4. About 0.4 s later, the next player turn starts.

## 4. Effects, damage and statuses

Effects resolve **one at a time**, each followed by a short pause so the
player can follow (about: one hit 0.25 s, a hit on all enemies 0.3 s, a
random hit 0.2 s, an enemy hit on the player 0.3 s, Block 0.15 s / 0.25 s
for an enemy, drawing 0.12 s, energy 0.15 s, losing HP 0.2 s, a status
0.15 s, a status on all enemies 0.3 s, a shout 0.4 s).

An effect aimed at a dead enemy, or coming from a dead enemy, is skipped
without pause.

- **Damage** of a hit: `Rules.Damage(base, attacker Strength, attacker is
  Weak, defender is Vulnerable)`. Block absorbs it first, the rest is lost
  HP (HP never go below 0).
- **Hit feedback**: the target flashes white and shakes, a floating number
  shows the HP lost ("Blocked" if none), the screen shakes (more for big
  hits). When the player hits, the player's sword swings (lunge).
- An enemy at 0 HP is **dead**: it fades out and sinks (about 0.7 s), can
  no longer be targeted or hit, and does not act any more.
- **Block**: floating text "+N Block"; the health bar shows the Block.
- **Statuses**: Strength adds to each hit; Weak: deals 25 % less; Vulnerable:
  takes 50 % more (all in `Rules.Damage`). Floating text "+N Strength" etc.
  An enemy getting a status gets a small intent pop.
- **Energy gain**: floating text "+N Energy", energy pulse.
- **Losing HP** (not a hit: Block does not absorb it): the player flashes,
  floating text "-N".
- Intent labels show the damage after Strength / Weak / Vulnerable
  (`Rules.Damage`), updated live.
- Health bars: the red part follows the HP at once, a pale part follows
  it smoothly (displayed HP).

## 5. End of combat

- The combat ends **as soon as** the player is at 0 HP (defeat) or every
  enemy is dead (victory), even in the middle of a card or of an enemy
  turn: the remaining effects are dropped and no more choice is possible.
- The end screen shows at once (`Visuals.DrawEndScreen`, VICTORY or
  DEFEAT). After 1 s, a click fades the screen out (about 0.5 s), then:
  - victory: next combat (section 1) with the same deck and HP;
  - defeat: new run.

## 6. Cards

Effects resolve in the order written. "Deal N" = one hit of N base damage
on the target. Targeted cards have `Target == Enemy`.

| Card | Cost | Type | Target | Effects |
|---|---|---|---|---|
| Strike | 1 | Attack | enemy | Deal 6. |
| Guard | 1 | Skill | — | Gain 5 Block. |
| Ringing Blow | 2 | Attack | enemy | Deal 8. Apply 2 Vulnerable to the target. |
| Sweep | 1 | Attack | — | Deal 8 to every living enemy, all at once (one pause). |
| Shield Bash | 1 | Attack | enemy | Gain 5 Block. Deal 5. |
| Hilt Strike | 1 | Attack | enemy | Deal 9. Draw 1 card. |
| Twin Cut | 1 | Attack | enemy | Deal 5. Deal 5. |
| Bulwark | 2 | Skill | — | Gain 12 Block. |
| Focus | 1 | Skill | — | Draw 1 card. Draw 1 card. |
| Quick Breath | 0 | Skill | — | Gain 1 Energy. Draw 1 card. |
| Hamstring | 1 | Attack | enemy | Deal 4. Apply 2 Weak to the target. |
| Heavy Blow | 2 | Attack | enemy | Deal 14. |
| Warm Up | 1 | Skill | — | Gain 2 Strength. |
| Blood Price | 0 | Skill | — | Lose 3 HP. Gain 2 Energy. |
| Volley | 1 | Attack | — | 3 times: deal 3 to a living enemy picked at random at that moment. |

Names, costs, types, targets and descriptions are already in the card
files (`CardGame/Cards/`).

## 7. Enemies

`NextIntent(turn, rng)` is already written in each enemy file. What an
intent does when it executes:

| Intent | Effect |
|---|---|
| Attack (Value, Hits) | Hits times: hit the player for Value. |
| AttackDebuff (Value) | Hit the player for Value, then apply 1 Weak to the player. |
| Defend (Value) | The enemy gains Value Block. |
| Buff (Value) | Every living enemy gains Value Strength. |
| Charge | The enemy shouts "Grrr..." (floating text), nothing else. |

| Enemy | HP | Intents |
|---|---|---|
| Goblin | 20–24 | Turns 2, 5, 8…: Attack 3 × 2. Else Attack 5–7 (random). |
| Slime | 26–30 | Even turns: AttackDebuff 4. Odd turns: Attack 7. |
| Skeleton | 30–34 | Even turns: Attack 8. Odd turns: Defend 7. |
| Shaman | 18–22 | Even turns: Buff 2. Odd turns: Attack 5. |
| Brute | 40–44 | Even turns: Charge. Odd turns: Attack 18. |

## 8. Screen

All drawing goes through `Visuals` (pure functions, see the file). Each
frame shows: background, player, enemies (with intent, health bar,
statuses), draw and discard piles, energy, End Turn button, the hand, the
card being played, the targeting arrow, floating texts, the top info line
(`Visuals.DrawTopInfo`), then on top: the banner, the end screen, the
fade. The implementation label (top right) is drawn by `Program`.

A line at (16, 38) (`Visuals.DrawDebugLine`) should show where the
combat is, in the words of the implementation (for example its current
state, task, routine or node). It helps compare the implementations.

## 9. Input

Read input only through `Input` (`Input.Mouse`, `Input.LeftPressed`,
`Input.RightPressed`, `Input.KeyPressed(key)`), never through raylib
directly: the test bot drives the game through it. F1 and F11 are handled
by `Program`.

## 10. Optional bonus: undo

**Z** undoes the last card played this turn, while a choice is awaited:
everything goes back to how it was just before that card was played
(hand, piles, energy, HP, Block, statuses, enemies, intents), and the
random draws give the same results if the card is played again. Several
presses undo several cards, back to the start of the turn's choices.
Nothing can be undone across an end of turn or an end of combat.

## 11. Challenge: a choice inside a card, and a reaction to hits

Added after the first version of every implementation, to compare what
each style has to change. Both are already in `Card.All` / `Enemy.All`.

### Fling (card)

| Card | Cost | Type | Target | Effects |
|---|---|---|---|---|
| Fling | 1 | Attack | enemy | Choose a card in your hand and discard it. Deal 5 × its cost. |

- Once Fling's energy is paid and it is in the middle of the screen, its
  first effect asks the player to **choose a card in the hand** (Fling is
  no longer in it). Every hand card can be chosen, affordable or not, and
  is raised when hovered. A hint "Choose a card to discard" shows. There
  is no cancel: right click, Escape, E, End Turn and clicks elsewhere do
  nothing.
- The chosen card leaves the hand and flies to the discard pile (pause
  about 0.15 s). Then Fling deals 5 × that card's cost (a hit like any
  other: Strength, Weak and Vulnerable apply, so a 0-cost card still
  deals Strength damage).
- If the hand is empty, there is nothing to choose: nothing is discarded,
  the hit uses 0 base damage.
- Undo (bonus) treats Fling like any other card.

### Bramble (enemy)

| Enemy | HP | Intents |
|---|---|---|
| Bramble | 28–32 | Even turns: Defend 6. Odd turns: Attack 6. |

- **Thorns 3** (`Bramble.Thorns`): every time a hit of the player lands on
  a Bramble (even fully blocked, even the hit that kills it), right after
  that hit the player takes a thorns hit of 3: Block absorbs it, but
  Strength, Weak and Vulnerable do not change it. Usual hit feedback on
  the player, plus a floating text "Thorns", then a pause (about 0.2 s).
- With a hit on several enemies (Sweep), the thorns of each Bramble hit
  come after that hit, one after the other.
- The thorns can kill the player: the combat then ends at once (defeat),
  as in section 5.
