-- How the combat looks: animation of the visual fields (every frame, whatever
-- the state) and drawing. `ui` is the top state of the stack: the view asks
-- it what the player is doing (awaiting_choice, selected card, hover_enemy).

local W = require("world")
local S, fx = W.S, W.fx

local V = {}

local FLOAT_LIFE, FLY_TIME = 1.1, 0.3

local function decay(v, speed, dt) return math.max(0, v - speed * dt) end

local function is_attack(kind) return kind == "Attack" or kind == "AttackDebuff" end

-- The hand card shown raised: the selected one while targeting, else the hovered one.
local function raised_index(ui)
  if ui.selected then return ui.selected end
  local mx, my = game.mouse()
  return game.hand_card_at(mx, my, #S.hand)
end

local function animate_fighter(f, dt)
  f.display_hp = game.damp(f.display_hp, f.hp, 4, dt)
  f.flash = decay(f.flash, 4, dt)
  f.hit_shake = decay(f.hit_shake, 3, dt)
  if f.lunge_t > 0 then
    f.lunge_t = f.lunge_t + dt / 0.35
    if f.lunge_t >= 1 then f.lunge_t = 0 end
  end
end

function V.animate(dt, ui)
  if not S.hand then return end
  local n, raised = #S.hand, raised_index(ui)
  for i, c in ipairs(S.hand) do
    local x, y, rot, scale
    if i == raised then x, y, rot, scale = game.raised_layout(i, n)
    else x, y, rot = game.hand_layout(i, n); scale = 1 end
    c.x, c.y = game.damp(c.x, x, 14, dt), game.damp(c.y, y, 14, dt)
    c.rot, c.scale = game.damp(c.rot, rot, 14, dt), game.damp(c.scale, scale, 14, dt)
    c.shake = decay(c.shake, 2.5, dt)
  end
  local p = S.playing
  if p then
    p.x, p.y = game.damp(p.x, game.play_pos.x, 12, dt), game.damp(p.y, game.play_pos.y, 12, dt)
    p.rot, p.scale = game.damp(p.rot, 0, 12, dt), game.damp(p.scale, 1.35, 12, dt)
  end
  for i = #fx.fliers, 1, -1 do
    local f = fx.fliers[i]
    f.t = f.t + dt / FLY_TIME
    if f.t >= 1 then table.remove(fx.fliers, i) end
  end
  for i = #fx.floats, 1, -1 do
    local f = fx.floats[i]
    f.age = f.age + dt
    if f.age >= FLOAT_LIFE then table.remove(fx.floats, i) end
  end
  if fx.banner then
    fx.banner.t = fx.banner.t + dt
    if fx.banner.t >= fx.banner.duration then fx.banner = nil end
  end
  fx.shake = game.damp(fx.shake, 0, 10, dt)
  fx.energy_pulse = decay(fx.energy_pulse, 3, dt)
  fx.draw_pulse = decay(fx.draw_pulse, 3, dt)
  fx.discard_pulse = decay(fx.discard_pulse, 3, dt)
  animate_fighter(S.player, dt)
  for _, e in ipairs(S.enemies) do
    animate_fighter(e, dt)
    e.intent_pop = decay(e.intent_pop, 4, dt)
    if e.spawn_delay and e.spawn_t < 1 then
      e.spawn_delay = e.spawn_delay - dt
      if e.spawn_delay <= 0 then e.spawn_t = math.min(1, e.spawn_t + dt / 0.3) end
    end
    if e.dead then e.death_t = math.min(1, e.death_t + dt / 0.7) end
  end
end

local function any_affordable()
  for _, c in ipairs(S.hand) do
    if W.card_by_id[c.id].cost <= S.energy then return true end
  end
  return false
end

local function draw_hand_card(c, glow)
  game.draw_card(c.id, c.x, c.y, c.rot, c.scale, c.shake, 1, glow, S.energy)
end

function V.draw_world(ui)
  local p = S.player
  game.draw_background()
  game.draw_player(p.hp, p.max_hp, p.display_hp, p.block, p.strength, p.weak, p.vulnerable,
                   p.flash, p.hit_shake, p.lunge_t)
  for _, e in ipairs(S.enemies) do
    local intent = e.intent
    local damage = is_attack(intent.kind)
      and game.damage(intent.value, e.strength, e.weak > 0, p.vulnerable > 0) or 0
    game.draw_enemy(e.id, {
      x = e.x, y = e.y, index = e.index, hp = e.hp, max_hp = e.max_hp, display_hp = e.display_hp,
      block = e.block, strength = e.strength, weak = e.weak, vulnerable = e.vulnerable,
      intent_kind = intent.kind, intent_value = intent.value, intent_hits = intent.hits,
      intent_damage = damage, intent_pop = e.intent_pop,
      flash = e.flash, hit_shake = e.hit_shake, lunge_t = e.lunge_t, spawn_t = e.spawn_t,
      death_t = e.death_t, dead = e.dead, targeted = ui.hover_enemy == e,
    })
  end
  game.draw_piles(#S.draw, #S.discard, fx.draw_pulse, fx.discard_pulse)
  game.draw_energy(S.energy, S.max_energy, fx.energy_pulse)

  local choosing = ui.awaiting_choice == true
  local mx, my = game.mouse()
  local b = game.end_turn_button
  local over_button = choosing and mx >= b.x and mx <= b.x + b.w and my >= b.y and my <= b.y + b.h
  game.draw_end_turn_button(choosing, over_button, choosing and not any_affordable())

  -- Lit: affordable while a choice is awaited, any card while one must be chosen.
  local function lit(c)
    return ui.choosing_card or (choosing and W.card_by_id[c.id].cost <= S.energy)
  end
  local raised = raised_index(ui)
  for i, c in ipairs(S.hand) do
    if i ~= raised then draw_hand_card(c, lit(c)) end
  end
  if raised and S.hand[raised] then
    local c = S.hand[raised]
    draw_hand_card(c, ui.selected ~= nil or lit(c))
  end
  for _, f in ipairs(fx.fliers) do
    local t = game.ease_in_out(f.t)
    local d = game.discard_pile_pos
    game.draw_card(f.id, game.lerp(f.x, d.x, t), game.lerp(f.y, d.y, t), game.lerp(f.rot, 0, t),
                   game.lerp(f.scale, 0.35, t), 0, 1, false, S.energy)
  end
  if S.playing then
    local c = S.playing
    game.draw_card(c.id, c.x, c.y, c.rot, c.scale, 0, 1, true, S.energy)
  end
  for _, f in ipairs(fx.floats) do
    game.draw_floating_text(f.x, f.y - 45 * f.age, f.text, f.r, f.g, f.b, f.size, f.age, FLOAT_LIFE)
  end
end

function V.draw_screen(ui)
  game.draw_top_info(S.combat, S.turn, #S.deck, ui.selected ~= nil)
  if fx.banner then game.draw_banner(fx.banner.text, fx.banner.t / fx.banner.duration) end
end

return V
