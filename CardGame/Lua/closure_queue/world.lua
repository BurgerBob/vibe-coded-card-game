-- Shared state of the style, reached by every module.
--   W.S    the combat state (rules data). Snapshotted whole for undo, so it
--          holds the random generator's seed too.
--   W.V    visual-only state (floating texts, flying cards, banner, fade...).
--   W.Q    the action queue.
--   W.undo snapshots of W.S, one per card played this turn.
local W = { S = nil, V = nil, Q = nil, undo = {} }

-- ---- Random numbers (xorshift64, its state lives in S) ----------------------

function W.rand(n) -- integer in 1..n
  local s = W.S.seed
  s = s ~ (s << 13)
  s = s ~ (s >> 7)
  s = s ~ (s << 17)
  W.S.seed = s
  return (s >> 1) % n + 1
end

function W.shuffle(t)
  for i = #t, 2, -1 do
    local j = W.rand(i)
    t[i], t[j] = t[j], t[i]
  end
end

-- ---- Snapshots ---------------------------------------------------------------

local function copy(v, seen)
  if type(v) ~= "table" then return v end
  if seen[v] then return seen[v] end
  local t = {}
  seen[v] = t
  for k, x in pairs(v) do t[copy(k, seen)] = copy(x, seen) end
  return t
end

function W.snapshot()
  return copy(W.S, {})
end

-- ---- Queries -------------------------------------------------------------------

function W.living()
  local out = {}
  for _, e in ipairs(W.S.enemies) do
    if not e.dead then out[#out + 1] = e end
  end
  return out
end

function W.enemy_at(mx, my)
  for _, e in ipairs(W.S.enemies) do
    if not e.dead and game.enemy_hit_test(mx, my, e.x, e.y) then return e end
  end
end

function W.over_end_turn_button(mx, my)
  local b = game.end_turn_button
  return mx >= b.x and mx <= b.x + b.w and my >= b.y and my <= b.y + b.h
end

function W.card_info(card)
  return game.cards[card.id]
end

-- ---- Visual helpers ------------------------------------------------------------

function W.reset_visuals()
  W.V = {
    floaters = {}, flying = {}, shake = 0, fade = 1,
    energy_pulse = 0, draw_pulse = 0, discard_pulse = 0,
    banner = nil, end_screen = nil,
    mode = nil, selected = nil, hovered = nil, -- set each frame by the waiting action
  }
end

function W.float(x, y, text, color, size)
  table.insert(W.V.floaters, { x = x, y = y, text = text, color = color, size = size or 30, age = 0 })
end

-- Floating text above a fighter (player or enemy).
function W.float_on(who, text, color)
  W.float(who.x + math.random(-12, 12), who.y - 70, text, color)
end

function W.banner(text)
  W.V.banner = { text = text, t = 0, life = 1.3 }
end

-- A card leaving the table for the discard pile: only a sprite, the card is
-- already in S.discard (the counter shows it when it lands).
function W.fly_to_discard(card)
  table.insert(W.V.flying, { id = card.id, x = card.x, y = card.y, rot = card.rot, scale = card.scale, t = 0 })
end

W.colors = {
  damage = { 255, 90, 80 }, blocked = { 200, 200, 210 }, block = { 120, 170, 255 },
  energy = { 255, 190, 70 }, info = { 240, 230, 220 }, thorns = { 120, 200, 90 },
  strength = { 230, 90, 80 }, weak = { 170, 130, 230 }, vulnerable = { 240, 150, 60 },
}

return W
