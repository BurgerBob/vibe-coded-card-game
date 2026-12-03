# Lua API

The Lua implementations run inside the C# game with NLua (Lua 5.4).
`GameplayLua.cs` loads `Lua/<style>/main.lua`, which must return a table:

```lua
local M = {}
function M.init() end        -- new run (also after F1 / F2)
function M.update(dt) end    -- once per frame, dt in seconds (at most 1/20)
function M.draw() end        -- once per frame, after update
return M
```

- `require("x")` loads `Lua/<style>/x.lua`: a style sees only its own
  folder. Organise it as you like (one file per card, one `cards.lua`...).
- The standard Lua libraries are available (`math`, `string`, `table`,
  `coroutine`...). `math.random` is seeded randomly at each start.
- The only link to the game is the global table `game` below: the same
  neutral shared code as the C# implementations (`Rules`, `Input`, `Visuals`,
  the card and enemy catalog). It holds no game logic and no state.
- Errors: a Lua error stops the game with the Lua traceback (the test bot
  logs it and exits with code 1).
- F2 reloads the scripts from disk (when run from the project's `bin`
  folder, the project's own `Lua/` folder is used, so edits apply at once).

Conventions: numbers in, numbers out; several results are several return
values (`local x, y = game.mouse()`); **indices are 1-based** (cards, enemies,
hand slots, enemy slots); colours are `r, g, b` (and `a`) from 0 to 255.

## Constants and catalog

| Name | Value |
|---|---|
| `game.screen_w`, `game.screen_h` | 1280, 720 (virtual resolution) |
| `game.rules` | `{start_hp, deck_size, hand_size, max_hand, max_energy}` |
| `game.card_w`, `game.card_h`, `game.hover_scale` | card size, hover scale |
| `game.player_home`, `game.draw_pile_pos`, `game.discard_pile_pos`, `game.play_pos`, `game.energy_pos` | `{x = ..., y = ...}` (named fields: `p.x`, `p.y`) |
| `game.end_turn_button` | `{x = ..., y = ..., w = ..., h = ...}` (named fields) |
| `game.cards` | array of `{id, name, cost, kind, target, description}`; `kind` is `"Attack"` or `"Skill"`, `target` is `"Enemy"` or `"None"` |
| `game.enemies` | array of `{id, name, min_hp, max_hp, thorns}` (`thorns`: 0 except for the Bramble) |

What a card or an intent *does* is not in the catalog: each style writes it
(SPEC.md sections 6 and 7), in its own folder.

## Rules, time, enemy intents

| Function | Returns |
|---|---|
| `game.damage(base, attacker_strength, attacker_weak, defender_vulnerable)` | damage of one hit (`Rules.Damage`) |
| `game.time()` | seconds since start, for idle animations |
| `game.next_intent(enemy_id, turn, seed)` | `kind, value, hits`; kind is `"Attack"`, `"AttackDebuff"`, `"Defend"`, `"Buff"` or `"Charge"`. `seed` is any integer you pick (for example `math.random(1, 1e9)`): the same seed gives the same intent, so random draws can be replayed |

## Input

Read input only here (the test bot plays through it).

| Function | Returns |
|---|---|
| `game.mouse()` | `x, y` (virtual coordinates) |
| `game.left_pressed()`, `game.right_pressed()` | clicked this frame |
| `game.key_pressed(key)` | `key` is `"E"`, `"Escape"` or `"Z"` |

## Layout and maths

| Function | Returns |
|---|---|
| `game.hand_layout(i, n)` | `x, y, rot`: slot `i` of a hand of `n` cards |
| `game.raised_layout(i, n)` | `x, y, rot, scale`: hovered / selected card |
| `game.hand_card_at(mx, my, n)` | index of the hand card under the mouse, or `nil` |
| `game.enemy_homes(count)` | `x1, y1, x2, y2[, x3, y3]` for 2 or 3 enemies |
| `game.enemy_hit_test(mx, my, home_x, home_y)` | is the mouse over the enemy standing there |
| `game.damp(a, b, speed, dt)` | smooth approach of `a` towards `b` |
| `game.lerp(a, b, t)`, `game.ease_out_back(t)`, `game.ease_in_out(t)`, `game.ease_out(t)`, `game.ease_in(t)` | easing |
| `game.bezier(ax, ay, cx, cy, bx, by, t)` | `x, y` on a quadratic curve |
| `game.rotate(x, y, deg)` | `x, y` rotated |

## Drawing

Same order as the C# implementations: in `draw()`, the world between
`game.begin_world(screen_shake)` and `game.end_world()`, then the overlays
between `game.begin_screen()` and `game.end_screen()`.

| Function | Draws |
|---|---|
| `game.draw_background()` | the room |
| `game.draw_player(hp, max_hp, display_hp, block, strength, weak, vulnerable, flash, hit_shake, lunge_t)` | the player with health bar and statuses (`flash`, `hit_shake` 0..1; `lunge_t` 0 = none, then 0..1) |
| `game.draw_enemy(enemy_id, look)` | an enemy; `look` is a table, fields below |
| `game.draw_piles(draw_count, discard_count, draw_pulse, discard_pulse)` | both piles |
| `game.draw_energy(energy, max_energy, pulse)` | the energy counter |
| `game.draw_end_turn_button(enabled, hovered, glow)` | the End Turn button |
| `game.draw_top_info(combat, turn, deck_size, targeting)` | the top info line |
| `game.draw_card(card_id, x, y, rot, scale, shake, alpha, glow, energy)` | a card (its cost turns red above `energy`) |
| `game.draw_targeting_arrow(sx, sy, ex, ey, on_enemy)` | the targeting arrow |
| `game.draw_floating_text(x, y, text, r, g, b, size, age, life)` | a floating text; `age` from 0 to `life` (0 = default 1.1 s); you move it up yourself (about 45 px/s) |
| `game.draw_debug_line(text)` | where the combat is, in the words of the implementation (SPEC.md section 8) |
| `game.draw_banner(text, progress)` | a banner, `progress` 0..1 |
| `game.draw_end_screen(win, t)` | VICTORY / DEFEAT, `t` = seconds shown |
| `game.draw_fade(alpha)` | black fade |
| `game.draw_text(text, x, y, size, r, g, b, a)`, `game.draw_text_left(...)` | text, centred / left-aligned |

`look` fields (all optional, default 0 / false):
`x, y` (home), `index` (position in the row, 1-based), `hp, max_hp,
display_hp, block, strength, weak, vulnerable`, `intent_kind,
intent_value, intent_hits, intent_damage, intent_pop`, `flash, hit_shake,
lunge_t, spawn_t` (1 = in place: leave it at 0 and the enemy is invisible),
`death_t, dead, targeted`.
