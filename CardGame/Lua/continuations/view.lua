-- Per-frame smoothing (decays, damping, hand layout) and drawing
-- (SPEC.md sections 4 and 8). Reads the state, never drives the flow.

local S = require("world")

local V = {}

local function decay(v, speed, dt) return game.damp(v, 0, speed, dt) end

-- Index of the hand card that is raised: the one aimed with, or the hovered one.
local function raised_index()
  if S.ui.targeting then return S.ui.targeting end
  if S.ui.choosing or S.ui.discarding then
    local mx, my = game.mouse()
    return game.hand_card_at(mx, my, #S.hand)
  end
end

local function smooth_fighter(f, dt)
  f.display_hp = game.damp(f.display_hp, f.hp, 4, dt)
  f.flash = decay(f.flash, 10, dt)
  f.hit_shake = decay(f.hit_shake, 8, dt)
end

function V.update(dt)
  local vis = S.vis
  vis.shake = decay(vis.shake, 10, dt)
  vis.energy_pulse = decay(vis.energy_pulse, 8, dt)
  vis.draw_pulse = decay(vis.draw_pulse, 8, dt)
  vis.discard_pulse = decay(vis.discard_pulse, 8, dt)
  if S.result then S.result.t = S.result.t + dt end

  if S.player then smooth_fighter(S.player, dt) end
  for _, e in ipairs(S.enemies) do
    smooth_fighter(e, dt)
    e.intent_pop = decay(e.intent_pop, 8, dt)
    if e.dead then e.death_t = math.min(1, e.death_t + dt / 0.7) end
  end

  local n, raised = #S.hand, raised_index()
  for i, c in ipairs(S.hand) do
    local x, y, rot, scale
    if i == raised then
      x, y, rot, scale = game.raised_layout(i, n)
    else
      x, y, rot = game.hand_layout(i, n)
      scale = 1
    end
    c.x, c.y = game.damp(c.x, x, 14, dt), game.damp(c.y, y, 14, dt)
    c.rot, c.scale = game.damp(c.rot, rot, 14, dt), game.damp(c.scale, scale, 14, dt)
    c.shake = decay(c.shake, 5, dt)
  end

  for i = #S.texts, 1, -1 do
    local t = S.texts[i]
    t.age, t.y = t.age + dt, t.y - 45 * dt
    if t.age >= 1.1 then table.remove(S.texts, i) end
  end
end

local function debug_line()
  local pending = S.timeline:count() + S.app:count()
  local s = "continuations: " .. S.where .. "   [" .. pending .. " callback(s) pending"
  if S.input_handler then s = s .. ", input handler registered" end
  if #S.undo > 0 then s = s .. ", undo " .. #S.undo end
  return s .. "]"
end

local function draw_enemy(e, i, aimed)
  local p = S.player
  local it = e.intent
  game.draw_enemy(e.id, {
    x = e.x, y = e.y, index = i,
    hp = e.hp, max_hp = e.max_hp, display_hp = e.display_hp, block = e.block,
    strength = e.strength, weak = e.weak, vulnerable = e.vulnerable,
    intent_kind = it.kind, intent_value = it.value, intent_hits = it.hits,
    intent_damage = game.damage(it.value, e.strength, e.weak > 0, p.vulnerable > 0),
    intent_pop = e.intent_pop, flash = e.flash, hit_shake = e.hit_shake, lunge_t = e.lunge_t,
    spawn_t = e.spawn_t, death_t = e.death_t, dead = e.dead, targeted = e == aimed,
  })
end

function V.draw()
  local p = S.player
  local mx, my = game.mouse()
  local aimed = S.ui.targeting and S.enemy_at(mx, my)

  game.begin_world(S.vis.shake)
  game.draw_background()
  game.draw_player(p.hp, p.max_hp, p.display_hp, p.block, p.strength, p.weak, p.vulnerable,
                   p.flash, p.hit_shake, p.lunge_t)
  for i, e in ipairs(S.enemies) do draw_enemy(e, i, aimed) end
  game.draw_piles(#S.draw, #S.discard, S.vis.draw_pulse, S.vis.discard_pulse)
  game.draw_energy(S.energy, S.max_energy, S.vis.energy_pulse)

  local b = game.end_turn_button
  local bx, by, bw, bh = b.x or b[1], b.y or b[2], b.w or b[3], b.h or b[4]
  local over_button = mx >= bx and mx <= bx + bw and my >= by and my <= by + bh
  local affordable = false
  for _, c in ipairs(S.hand) do
    if S.card_info(c).cost <= S.energy then affordable = true end
  end
  game.draw_end_turn_button(S.ui.choosing, S.ui.choosing and over_button, S.ui.choosing and not affordable)

  -- Hand, raised card on top
  local raised = raised_index()
  local function draw_hand_card(c)
    local info = S.card_info(c)
    local glow = (S.ui.choosing and info.cost <= S.energy) or S.ui.discarding
      or S.ui.targeting ~= nil and c == S.hand[S.ui.targeting]
    game.draw_card(info.id, c.x, c.y, c.rot, c.scale, c.shake, 1, glow, S.energy)
  end
  for i, c in ipairs(S.hand) do
    if i ~= raised then draw_hand_card(c) end
  end
  if raised and S.hand[raised] then draw_hand_card(S.hand[raised]) end

  for _, g in ipairs(S.ghosts) do
    game.draw_card(S.catalog[g.ci].id, g.x, g.y, g.rot, g.scale, 0, 1, false, 99)
  end
  if S.playing then
    local c = S.playing
    game.draw_card(S.card_info(c).id, c.x, c.y, c.rot, c.scale, 0, 1, true, 99)
  end

  if S.ui.targeting and S.hand[S.ui.targeting] then
    local c = S.hand[S.ui.targeting]
    game.draw_targeting_arrow(c.x, c.y - game.card_h * c.scale / 2, mx, my, aimed ~= nil)
  end

  for _, t in ipairs(S.texts) do
    game.draw_floating_text(t.x, t.y, t.text, t.r, t.g, t.b, t.size, t.age, 1.1)
  end
  game.end_world()

  game.begin_screen()
  game.draw_top_info(S.combat_no, S.turn, #S.deck, S.ui.targeting ~= nil)
  game.draw_debug_line(debug_line())
  if S.ui.discarding then game.draw_text("Choose a card to discard", 640, 470, 20, 230, 220, 230, 255) end
  if S.banner then game.draw_banner(S.banner.text, S.banner.progress) end
  if S.result then game.draw_end_screen(S.result.win, S.result.t) end
  game.draw_fade(S.vis.fade)
  game.end_screen()
end

return V
