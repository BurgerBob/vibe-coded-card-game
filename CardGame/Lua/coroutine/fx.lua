-- What the screen shows beyond the state: positions, flashes, floating
-- texts, banners... Continuous visuals are updated every frame here; the
-- flow only kicks them (fx.hit, fx.float...) or animates them by yielding.
local sched = require("sched")
local state = require("state")
local S = state.S

local fx = {}

local STATUS_COLOR = {
  strength = { 230, 90, 80 }, weak = { 170, 130, 230 }, vulnerable = { 240, 150, 60 },
}

local function visual(hp)
  return { display_hp = hp, flash = 0, hit_shake = 0, lunge_t = 0, spawn_t = 0, death_t = 0, intent_pop = 0 }
end

-- Called at a new run and at each combat start.
function fx.reset()
  fx.ui = { mode = "busy" }  -- "busy", "choose", "target" or "discard"; selected = hand index; playing = card
  fx.player = visual(S.player and S.player.hp or 0)
  fx.enemies = {}
  for slot, e in ipairs(S.enemies or {}) do fx.enemies[slot] = visual(e.hp) end
  fx.cards, fx.sprites, fx.texts = {}, {}, {}
  fx.banner_text, fx.end_screen = nil, nil
  fx.fade = fx.fade or 1
  fx.shake, fx.draw_pulse, fx.discard_pulse, fx.energy_pulse = 0, 0, 0, 0
end

function fx.of(unit)
  if unit == S.player then return fx.player end
  return fx.enemies[unit.slot]
end

local function pos_of(unit)
  if unit == S.player then return game.player_home.x, game.player_home.y end
  return unit.x, unit.y
end

-- ---- Kicks (called by the flow) ----------------------------------------

function fx.float(x, y, text, color, size)
  color = color or { 255, 255, 255 }
  fx.texts[#fx.texts + 1] = {
    x = x + math.random(-12, 12), y = y, text = text, r = color[1], g = color[2], b = color[3],
    size = size or 30, age = 0, life = 1.1,
  }
end

function fx.float_on(unit, text, color, size)
  local x, y = pos_of(unit)
  fx.float(x, y - 70, text, color, size)
end

function fx.status_color(status) return STATUS_COLOR[status] end

function fx.hit(unit, lost)
  local v = fx.of(unit)
  v.flash, v.hit_shake = 1, 1
  if lost > 0 then
    fx.float_on(unit, tostring(lost), { 255, 80, 70 }, 40)
  else
    fx.float_on(unit, "Blocked", { 150, 190, 255 }, 30)
  end
  fx.shake = math.max(fx.shake, 3 + math.min(lost, 24) * 0.5)
end

function fx.banner(text, seconds)
  fx.banner_text, fx.banner_start, fx.banner_life = text, sched.clock, seconds
end

-- Runs fn(k) (k from 0 to 1) beside the flow.
local function beside(seconds, fn)
  sched.go(function() sched.animate(seconds, fn) end)
end

function fx.lunge(unit, seconds)
  local v = fx.of(unit)
  beside(seconds, function(k) v.lunge_t = k < 1 and k or 0 end)
end

function fx.drop_in(unit)
  local v = fx.of(unit)
  beside(0.4, function(k) v.spawn_t = k end)
end

function fx.pop_intent(unit)
  fx.of(unit).intent_pop = 1
end

function fx.card_drawn(card)
  fx.cards[card.uid] = { x = game.draw_pile_pos.x, y = game.draw_pile_pos.y, rot = 0, scale = 0.45, shake = 0 }
  fx.draw_pulse = 1
end

local function card_visual(card)
  if not fx.cards[card.uid] then fx.card_drawn(card) end
  return fx.cards[card.uid]
end

-- The card being played: from the hand to the middle of the screen (yields).
function fx.to_play_spot(card, seconds)
  local v = card_visual(card)
  local x0, y0, r0, s0 = v.x, v.y, v.rot, v.scale
  sched.animate(seconds, function(k)
    local e = game.ease_out(k)
    v.x, v.y = game.lerp(x0, game.play_pos.x, e), game.lerp(y0, game.play_pos.y, e)
    v.rot, v.scale = game.lerp(r0, 0, e), game.lerp(s0, 1.45, e)
  end)
end

-- A card flies to the discard pile, beside the flow.
function fx.to_discard(card)
  local v = card_visual(card)
  local sprite = { id = card.id, x = v.x, y = v.y, rot = v.rot, scale = v.scale }
  fx.sprites[#fx.sprites + 1] = sprite
  local x0, y0, r0, s0 = v.x, v.y, v.rot, v.scale
  local to = game.discard_pile_pos
  sched.go(function()
    sched.animate(0.32, function(k)
      local e = game.ease_in_out(k)
      sprite.x = game.lerp(x0, to.x, e)
      sprite.y = game.lerp(y0, to.y, e) - math.sin(k * math.pi) * 70
      sprite.rot, sprite.scale = game.lerp(r0, 25, e), game.lerp(s0, 0.4, e)
    end)
    sprite.done = true
    fx.discard_pulse = 1
  end)
end

function fx.refuse(card, index)
  card_visual(card).shake = 1
  local x, y = game.raised_layout(index, #S.hand)
  fx.float(x, y - 150, "Not enough energy", { 255, 120, 100 }, 26)
end

function fx.after_undo()
  fx.sprites = {}
  fx.energy_pulse = 1
end

-- ---- Every frame -------------------------------------------------------

local function decay(x, rate, dt) return math.max(0, x - rate * dt) end

local function hovered()
  if fx.ui.mode ~= "choose" and fx.ui.mode ~= "discard" then return nil end
  local mx, my = game.mouse()
  return game.hand_card_at(mx, my, #S.hand)
end

local function raised(i)
  local ui = fx.ui
  return (ui.mode == "target" and ui.selected == i) or hovered() == i
end

local function update_unit(v, unit, dt)
  v.display_hp = game.damp(v.display_hp, unit.hp, 4, dt)
  v.flash, v.hit_shake = decay(v.flash, 5, dt), decay(v.hit_shake, 3, dt)
  v.intent_pop = decay(v.intent_pop, 3, dt)
  v.death_t = unit.hp > 0 and 0 or math.min(1, v.death_t + dt / 0.7)
end

function fx.update(dt)
  if not S.enemies then return end
  update_unit(fx.player, S.player, dt)
  for slot, e in ipairs(S.enemies) do update_unit(fx.enemies[slot], e, dt) end
  fx.shake = game.damp(fx.shake, 0, 9, dt)
  fx.draw_pulse, fx.discard_pulse = decay(fx.draw_pulse, 4, dt), decay(fx.discard_pulse, 4, dt)
  fx.energy_pulse = decay(fx.energy_pulse, 3, dt)

  local n = #S.hand
  for i, card in ipairs(S.hand) do
    local v = card_visual(card)
    local x, y, rot, scale
    if raised(i) then x, y, rot, scale = game.raised_layout(i, n)
    else x, y, rot = game.hand_layout(i, n); scale = 1 end
    v.x, v.y = game.damp(v.x, x, 14, dt), game.damp(v.y, y, 14, dt)
    v.rot, v.scale = game.damp(v.rot, rot, 14, dt), game.damp(v.scale, scale, 14, dt)
    v.shake = decay(v.shake, 2.5, dt)
  end

  local texts = {}
  for _, t in ipairs(fx.texts) do
    t.age, t.y = t.age + dt, t.y - 45 * dt
    if t.age < t.life then texts[#texts + 1] = t end
  end
  fx.texts = texts
  local sprites = {}
  for _, s in ipairs(fx.sprites) do
    if not s.done then sprites[#sprites + 1] = s end
  end
  fx.sprites = sprites
end

-- ---- Drawing -----------------------------------------------------------

local function affordable(card) return state.card(card).cost <= S.energy end

local function any_affordable()
  for _, card in ipairs(S.hand) do
    if affordable(card) then return true end
  end
  return false
end

local function intent_damage(e)
  local kind = e.intent.kind
  if kind ~= "Attack" and kind ~= "AttackDebuff" then return 0 end
  return game.damage(e.intent.value, e.strength, e.weak > 0, S.player.vulnerable > 0)
end

local function draw_hand(choosing)
  local function draw_one(card)
    local v = card_visual(card)
    game.draw_card(card.id, v.x, v.y, v.rot, v.scale, v.shake, 1, choosing and affordable(card), S.energy)
  end
  local top
  for i, card in ipairs(S.hand) do
    if raised(i) then top = card else draw_one(card) end
  end
  if top then draw_one(top) end
end

function fx.draw(debug_text)
  local ui = fx.ui
  local mx, my = game.mouse()
  local choosing = ui.mode == "choose"
  local aimed = ui.mode == "target" and state.enemy_at(mx, my) or nil

  game.begin_world(fx.shake)
  game.draw_background()
  if S.enemies then
    local p, pv = S.player, fx.player
    game.draw_player(p.hp, p.max_hp, pv.display_hp, p.block, p.strength, p.weak, p.vulnerable,
      pv.flash, pv.hit_shake, pv.lunge_t)
    for slot, e in ipairs(S.enemies) do
      local v = fx.enemies[slot]
      game.draw_enemy(e.id, {
        x = e.x, y = e.y, index = slot, hp = e.hp, max_hp = e.max_hp, display_hp = v.display_hp,
        block = e.block, strength = e.strength, weak = e.weak, vulnerable = e.vulnerable,
        intent_kind = e.intent.kind, intent_value = e.intent.value, intent_hits = e.intent.hits,
        intent_damage = intent_damage(e), intent_pop = v.intent_pop,
        flash = v.flash, hit_shake = v.hit_shake, lunge_t = v.lunge_t, spawn_t = v.spawn_t,
        death_t = v.death_t, dead = e.hp <= 0, targeted = aimed == e,
      })
    end
    game.draw_piles(#S.draw, #S.discard, fx.draw_pulse, fx.discard_pulse)
    game.draw_energy(S.energy, S.max_energy, fx.energy_pulse)
    local b = game.end_turn_button
    local over = mx >= b.x and mx <= b.x + b.w and my >= b.y and my <= b.y + b.h
    game.draw_end_turn_button(choosing, choosing and over, choosing and not any_affordable())
    draw_hand(choosing)
    if ui.playing then
      local v = card_visual(ui.playing)
      game.draw_card(ui.playing.id, v.x, v.y, v.rot, v.scale, 0, 1, true, S.energy)
    end
    for _, s in ipairs(fx.sprites) do
      game.draw_card(s.id, s.x, s.y, s.rot, s.scale, 0, 1, false, S.energy)
    end
    if ui.mode == "target" then
      local x, y, _, scale = game.raised_layout(ui.selected, #S.hand)
      game.draw_targeting_arrow(x, y - game.card_h * scale / 2, mx, my, aimed ~= nil)
    end
    for _, t in ipairs(fx.texts) do
      game.draw_floating_text(t.x, t.y, t.text, t.r, t.g, t.b, t.size, t.age, t.life)
    end
  end
  game.end_world()

  game.begin_screen()
  if S.enemies then
    game.draw_top_info(S.combat, S.turn, #S.deck, ui.mode == "target")
    if ui.mode == "discard" then
      game.draw_text("Choose a card to discard", 640, 470, 20, 230, 220, 230, 255)
    end
  end
  game.draw_debug_line(debug_text)
  if fx.banner_text then
    local progress = (sched.clock - fx.banner_start) / fx.banner_life
    if progress < 1 then game.draw_banner(fx.banner_text, progress) else fx.banner_text = nil end
  end
  if fx.end_screen then
    game.draw_end_screen(fx.end_screen.win, sched.clock - fx.end_screen.start)
  end
  game.draw_fade(fx.fade)
  game.end_screen()
end

return fx
