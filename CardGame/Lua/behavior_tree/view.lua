-- Animation and drawing. The tree changes bb.S and asks for feedback in
-- bb.view; this module only lets things move towards where they belong
-- (cards to their pile or slot, bars, flashes, timers) and draws a frame.
local W = require("world")

local V = {}

function V.new()
  return { cards = {}, floats = {}, banner = nil, end_screen = nil, fade = 1, shake = 0,
           energy_pulse = 0, draw_pulse = 0, discard_pulse = 0 }
end

local function decay(x, speed, dt) return math.max(0, x - speed * dt) end

local function animate_fighter(f, dt)
  f.display_hp = game.damp(f.display_hp, f.hp, 4, dt)
  f.flash = decay(f.flash, 4, dt)
  f.hit_shake = decay(f.hit_shake, 3, dt)
  if f.lunge_t > 0 then
    f.lunge_t = f.lunge_t + dt / 0.35
    if f.lunge_t >= 1 then f.lunge_t = 0 end
  end
end

-- The hand card under the mouse, while a choice (or Fling's choice) is awaited.
local function hovered(bb)
  if not (bb.ui.awaiting or bb.ui.discarding) then return nil end
  return game.hand_card_at(bb.input.x, bb.input.y, #bb.S.hand)
end

-- Where each card belongs: hand slot (raised if hovered or targeting), the
-- middle of the screen, or a pile.
local function card_targets(bb)
  local S, out = bb.S, {}
  local n, raised = #S.hand, bb.ui.targeting or hovered(bb)
  for i, c in ipairs(S.hand) do
    local x, y, rot, scale
    if i == raised then
      x, y, rot, scale = game.raised_layout(i, n)
    else
      x, y, rot = game.hand_layout(i, n)
      scale = 1
    end
    out[c.uid] = { x = x, y = y, rot = rot, scale = scale }
  end
  if S.playing then
    out[S.playing.uid] = { x = game.play_pos.x, y = game.play_pos.y, rot = 0, scale = 1.3 }
  end
  for _, pile in ipairs({ { S.draw, game.draw_pile_pos }, { S.discard, game.discard_pile_pos } }) do
    for _, c in ipairs(pile[1]) do
      out[c.uid] = { x = pile[2].x, y = pile[2].y, rot = 0, scale = 0.35, pile = true }
    end
  end
  return out
end

function V.update(bb, dt)
  local S, view = bb.S, bb.view
  view.shake = game.damp(view.shake, 0, 10, dt)
  view.energy_pulse = decay(view.energy_pulse, 4, dt)
  view.draw_pulse = decay(view.draw_pulse, 4, dt)
  view.discard_pulse = decay(view.discard_pulse, 4, dt)
  if view.banner then
    view.banner.t = view.banner.t + dt
    if view.banner.t >= view.banner.life then view.banner = nil end
  end
  if view.end_screen then view.end_screen.t = view.end_screen.t + dt end
  for i = #view.floats, 1, -1 do
    local f = view.floats[i]
    f.age = f.age + dt
    f.y = f.y - 45 * dt
    if f.age >= 1.1 then table.remove(view.floats, i) end
  end

  animate_fighter(S.player, dt)
  for _, e in ipairs(S.enemies) do
    animate_fighter(e, dt)
    e.intent_pop = decay(e.intent_pop, 3, dt)
    if e.dropping then e.spawn_t = math.min(1, e.spawn_t + dt / 0.4) end
    if e.dead then e.death_t = math.min(1, e.death_t + dt / 0.7) end
  end

  local targets = card_targets(bb)
  for uid, t in pairs(targets) do
    local v = view.cards[uid]
    if not v then
      v = { x = game.draw_pile_pos.x, y = game.draw_pile_pos.y, rot = 0, scale = 0.35, shake = 0 }
      view.cards[uid] = v
    end
    v.x, v.y = game.damp(v.x, t.x, 14, dt), game.damp(v.y, t.y, 14, dt)
    v.rot, v.scale = game.damp(v.rot, t.rot, 14, dt), game.damp(v.scale, t.scale, 14, dt)
    v.shake = decay(v.shake, 2.5, dt)
    v.flying = t.pile and math.abs(v.x - t.x) + math.abs(v.y - t.y) > 12
  end
end

-- ---- Drawing --------------------------------------------------------------------

local function intent_damage(S, e)
  local k = e.intent.kind
  if k ~= "Attack" and k ~= "AttackDebuff" then return 0 end
  return game.damage(e.intent.value, e.strength, e.weak > 0, S.player.vulnerable > 0)
end

local function draw_enemies(bb, target_index)
  local S = bb.S
  for i, e in ipairs(S.enemies) do
    game.draw_enemy(e.id, {
      x = e.x, y = e.y, index = i, hp = e.hp, max_hp = e.max_hp, display_hp = e.display_hp,
      block = e.block, strength = e.strength, weak = e.weak, vulnerable = e.vulnerable,
      intent_kind = e.intent.kind, intent_value = e.intent.value, intent_hits = e.intent.hits,
      intent_damage = intent_damage(S, e), intent_pop = e.intent_pop,
      flash = e.flash, hit_shake = e.hit_shake, lunge_t = e.lunge_t, spawn_t = e.spawn_t,
      death_t = e.death_t, dead = e.dead, targeted = i == target_index,
    })
  end
end

local function draw_card(bb, c, glow)
  local v = bb.view.cards[c.uid]
  if v then game.draw_card(c.id, v.x, v.y, v.rot, v.scale, v.shake, 1, glow == true, bb.S.energy) end
end

local function draw_cards(bb)
  local S = bb.S
  -- cards still flying to a pile
  for _, pile in ipairs({ S.draw, S.discard }) do
    for _, c in ipairs(pile) do
      local v = bb.view.cards[c.uid]
      if v and v.flying then draw_card(bb, c, false) end
    end
  end
  -- the hand, the raised card on top
  local raised = bb.ui.targeting or hovered(bb)
  for i, c in ipairs(S.hand) do
    local glow = bb.ui.awaiting and W.CARD[c.id].cost <= S.energy
    if i ~= raised then draw_card(bb, c, glow) end
  end
  if raised and S.hand[raised] then
    local c = S.hand[raised]
    draw_card(bb, c, bb.ui.awaiting and W.CARD[c.id].cost <= S.energy or bb.ui.targeting ~= nil)
  end
  if S.playing then draw_card(bb, S.playing, true) end
end

local function draw_arrow(bb, target_index)
  local i = bb.ui.targeting
  if not i then return end
  local v = bb.view.cards[bb.S.hand[i].uid]
  if not v then return end
  local sx, sy = v.x, v.y - game.card_h * v.scale / 2
  game.draw_targeting_arrow(sx, sy, bb.input.x, bb.input.y, target_index ~= nil)
end

function V.draw(bb, where)
  local S, view, ui = bb.S, bb.view, bb.ui

  local target_index
  if ui.targeting then
    for _, i in ipairs(W.living(S)) do
      local e = S.enemies[i]
      if game.enemy_hit_test(bb.input.x, bb.input.y, e.x, e.y) then target_index = i break end
    end
  end

  game.begin_world(view.shake)
  game.draw_background()
  local p = S.player
  game.draw_player(p.hp, p.max_hp, p.display_hp, p.block, p.strength, p.weak, p.vulnerable,
                   p.flash, p.hit_shake, p.lunge_t)
  draw_enemies(bb, target_index)
  game.draw_piles(#S.draw, #S.discard, view.draw_pulse, view.discard_pulse)
  game.draw_energy(S.energy, S.max_energy, view.energy_pulse)
  local can_play = false
  for _, c in ipairs(S.hand) do
    if W.CARD[c.id].cost <= S.energy then can_play = true end
  end
  local over = W.over_end_turn(bb.input.x, bb.input.y)
  game.draw_end_turn_button(ui.awaiting == true, ui.awaiting == true and over, ui.awaiting == true and not can_play)
  draw_cards(bb)
  draw_arrow(bb, target_index)
  for _, f in ipairs(view.floats) do
    game.draw_floating_text(f.x, f.y, f.text, f.r, f.g, f.b, f.size, f.age, 1.1)
  end
  game.end_world()

  game.begin_screen()
  game.draw_top_info(S.combat, S.turn, #S.deck, ui.targeting ~= nil)
  if ui.discarding then game.draw_text("Choose a card to discard", 640, 470, 20, 230, 220, 230, 255) end
  game.draw_debug_line("BT: " .. (where or "-"))
  if view.banner then game.draw_banner(view.banner.text, view.banner.t / view.banner.life) end
  if view.end_screen then game.draw_end_screen(view.end_screen.win, view.end_screen.t) end
  game.draw_fade(view.fade)
  game.end_screen()
end

return V
