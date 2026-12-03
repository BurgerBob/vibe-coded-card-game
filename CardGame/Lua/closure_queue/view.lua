-- Animation and drawing. Not part of the queue: what the actions set (a
-- flash, a lunge, a banner...) plays out here every frame, alongside.
local W = require("world")

local view = {}

local function decay(v, rate, dt) return math.max(0, v - rate * dt) end

-- Advances a 0..1 animation started by setting it above 0; `reset` puts it
-- back to 0 when it ends (a lunge), else it stays at 1 (a spawn, a death).
local function advance(v, duration, dt, reset)
  if v <= 0 or v >= 1 then return v end
  v = v + dt / duration
  if v >= 1 then return reset and 0 or 1 end
  return v
end

local function animate_fighter(f, dt)
  f.display_hp = game.damp(f.display_hp, f.hp, 4, dt)
  f.flash = decay(f.flash, 4, dt)
  f.shake = decay(f.shake, 3, dt)
  f.lunge = advance(f.lunge, 0.4, dt, true)
end

local function affordable(card)
  return W.card_info(card).cost <= W.S.energy
end

-- Where a hand card should be: its slot, or raised when hovered / selected.
local function hand_target(i, n, card)
  local V = W.V
  if i == V.hovered or card == V.selected then
    return game.raised_layout(i, n)
  end
  local x, y, rot = game.hand_layout(i, n)
  return x, y, rot, 1
end

function view.animate(dt)
  local S, V = W.S, W.V
  animate_fighter(S.player, dt)
  for _, e in ipairs(S.enemies) do
    animate_fighter(e, dt)
    e.spawn = advance(e.spawn, 0.35, dt)
    e.death = advance(e.death, 0.7, dt)
    e.intent_pop = decay(e.intent_pop, 3, dt)
  end

  V.hovered = nil
  if V.mode == "choose" or V.mode == "discard" then
    local mx, my = game.mouse()
    V.hovered = game.hand_card_at(mx, my, #S.hand)
  end
  local n = #S.hand
  for i, card in ipairs(S.hand) do
    local x, y, rot, scale = hand_target(i, n, card)
    card.x, card.y = game.damp(card.x, x, 14, dt), game.damp(card.y, y, 14, dt)
    card.rot, card.scale = game.damp(card.rot, rot, 14, dt), game.damp(card.scale, scale, 14, dt)
    card.shake = decay(card.shake, 2.5, dt)
  end
  local card = S.playing
  if card then
    local pos = game.play_pos
    card.x, card.y = game.damp(card.x, pos.x, 16, dt), game.damp(card.y, pos.y, 16, dt)
    card.rot, card.scale = game.damp(card.rot, 0, 16, dt), game.damp(card.scale, 1.4, 16, dt)
  end

  for i = #V.flying, 1, -1 do
    local f = V.flying[i]
    f.t = f.t + dt / 0.3
    if f.t >= 1 then
      table.remove(V.flying, i)
      V.discard_pulse = 1
    end
  end
  for i = #V.floaters, 1, -1 do
    local f = V.floaters[i]
    f.age = f.age + dt
    if f.age >= 1.1 then table.remove(V.floaters, i) end
  end
  if V.banner then
    V.banner.t = V.banner.t + dt
    if V.banner.t >= V.banner.life then V.banner = nil end
  end
  if V.end_screen then V.end_screen.t = V.end_screen.t + dt end
  V.shake = game.damp(V.shake, 0, 8, dt)
  V.energy_pulse = decay(V.energy_pulse, 4, dt)
  V.draw_pulse = decay(V.draw_pulse, 4, dt)
  V.discard_pulse = decay(V.discard_pulse, 4, dt)
end

-- ---- Drawing --------------------------------------------------------------------

local function draw_enemy(e, targeted)
  local p = W.S.player
  local it = e.intent
  local damage = 0
  if it.kind == "Attack" or it.kind == "AttackDebuff" then
    damage = game.damage(it.value, e.strength, e.weak > 0, p.vulnerable > 0)
  end
  game.draw_enemy(e.id, {
    x = e.x, y = e.y, index = e.index,
    hp = e.hp, max_hp = e.max_hp, display_hp = e.display_hp, block = e.block,
    strength = e.strength, weak = e.weak, vulnerable = e.vulnerable,
    intent_kind = it.kind, intent_value = it.value, intent_hits = it.hits,
    intent_damage = damage, intent_pop = e.intent_pop,
    flash = e.flash, hit_shake = e.shake, lunge_t = e.lunge,
    spawn_t = e.spawn, death_t = e.death, dead = e.dead, targeted = targeted,
  })
end

local function draw_card(card, glow)
  game.draw_card(card.id, card.x, card.y, card.rot, card.scale, card.shake, 1, glow, W.S.energy)
end

local function debug_text()
  local labels, count = W.Q:labels(3)
  local text = ("queue (%d): %s"):format(count, table.concat(labels, "  >  "))
  if #W.undo > 0 then text = text .. ("   [undo: %d]"):format(#W.undo) end
  return text
end

function view.draw()
  local S, V = W.S, W.V
  local p = S.player
  local mx, my = game.mouse()
  local choosing, targeting = V.mode == "choose", V.mode == "target"
  local aimed = targeting and W.enemy_at(mx, my) or nil

  game.begin_world(V.shake)
  game.draw_background()
  game.draw_player(p.hp, p.max_hp, p.display_hp, p.block, p.strength, p.weak, p.vulnerable, p.flash, p.shake, p.lunge)
  for _, e in ipairs(S.enemies) do draw_enemy(e, e == aimed) end
  game.draw_piles(#S.draw, #S.discard - #V.flying, V.draw_pulse, V.discard_pulse)
  game.draw_energy(S.energy, S.max_energy, V.energy_pulse)

  local any_affordable = false
  for _, card in ipairs(S.hand) do any_affordable = any_affordable or affordable(card) end
  local hovered_button = choosing and W.over_end_turn_button(mx, my)
  game.draw_end_turn_button(choosing, hovered_button, choosing and not any_affordable)

  local on_top
  for i, card in ipairs(S.hand) do
    if i == V.hovered or card == V.selected then
      on_top = card
    else
      draw_card(card, choosing and affordable(card))
    end
  end
  if on_top then draw_card(on_top, (choosing and affordable(on_top)) or targeting) end

  local dp = game.discard_pile_pos
  for _, f in ipairs(V.flying) do
    local k = game.ease_in_out(f.t)
    game.draw_card(f.id, game.lerp(f.x, dp.x, k), game.lerp(f.y, dp.y, k), game.lerp(f.rot, 0, k),
                   game.lerp(f.scale, 0.35, k), 0, 1, false, S.energy)
  end
  if S.playing then draw_card(S.playing, true) end

  if targeting and V.selected then
    local c = V.selected
    game.draw_targeting_arrow(c.x, c.y - game.card_h * c.scale / 2, mx, my, aimed ~= nil)
  end
  for _, f in ipairs(V.floaters) do
    game.draw_floating_text(f.x, f.y - f.age * 45, f.text, f.color[1], f.color[2], f.color[3], f.size, f.age, 0)
  end
  game.end_world()

  game.begin_screen()
  game.draw_top_info(S.combat, S.turn, #S.deck, targeting)
  if V.mode == "discard" then game.draw_text("Choose a card to discard", 640, 470, 20, 230, 220, 230, 255) end
  game.draw_debug_line(debug_text())
  if V.banner then game.draw_banner(V.banner.text, V.banner.t / V.banner.life) end
  if V.end_screen then game.draw_end_screen(V.end_screen.win, V.end_screen.t) end
  game.draw_fade(V.fade)
  game.end_screen()
end

return view
