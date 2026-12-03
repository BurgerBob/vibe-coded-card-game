-- The state of the run, shared by every module of this style, and small
-- helpers around it. It holds data only: the flow lives in callbacks
-- (combat.lua), not here.

local Timer = require("timer").Timer

local S = {}

-- Three timelines:
--   S.app      end screen and fades, never killed during a run;
--   S.timeline the current combat's flow, killed the moment the combat ends,
--              which drops every continuation still waiting in it;
--   S.fx       cosmetic tweens (lunges, flying cards), never block the flow.
function S.reset()
  S.app, S.timeline, S.fx = Timer.new(), Timer.new(), Timer.new()
  S.input_handler = nil -- called once with the next input event
  S.ui = { choosing = false, targeting = nil, discarding = false }
  S.vis = { shake = 0, energy_pulse = 0, draw_pulse = 0, discard_pulse = 0, fade = 1 }
  S.texts, S.ghosts = {}, {}
  S.banner, S.playing, S.result = nil, nil, nil
  S.enemies, S.hand, S.draw, S.discard = {}, {}, {}, {}
  S.undo = {}
  S.where = "new run"
end

-- Catalog, copied once from `game`.
S.catalog = {}
for i, c in ipairs(game.cards) do
  S.catalog[i] = { id = c.id, name = c.name, cost = c.cost, target = c.target }
end
S.enemy_kinds = {}
for i, e in ipairs(game.enemies) do
  S.enemy_kinds[i] = { id = e.id, name = e.name, min_hp = e.min_hp, max_hp = e.max_hp, thorns = e.thorns or 0 }
end

function S.xy(t) return t.x or t[1], t.y or t[2] end

function S.card_info(card) return S.catalog[card.ci] end

-- Waits on the combat's timeline: dropped if the combat ends meanwhile.
function S.wait(seconds, k) S.timeline:after(seconds, k) end

-- handler(event) is called once, at the next frame with a click or a key.
function S.on_input(handler) S.input_handler = handler end

-- A card flies to the discard pile (it is counted there at once).
function S.to_discard(card)
  table.insert(S.discard, card)
  local ghost = { ci = card.ci, x = card.x, y = card.y, rot = card.rot, scale = card.scale }
  table.insert(S.ghosts, ghost)
  local x0, y0, r0, s0 = ghost.x, ghost.y, ghost.rot, ghost.scale
  local tx, ty = S.xy(game.discard_pile_pos)
  S.fx:tween(0.3, function(k)
    local e = game.ease_in_out(k)
    ghost.x, ghost.y = game.lerp(x0, tx, e), game.lerp(y0, ty, e)
    ghost.rot, ghost.scale = game.lerp(r0, 0, e), game.lerp(s0, 0.35, e)
  end, function()
    for i, g in ipairs(S.ghosts) do
      if g == ghost then table.remove(S.ghosts, i) break end
    end
    S.vis.discard_pulse = 1
  end)
end

function S.float(x, y, text, r, g, b, size)
  table.insert(S.texts, { x = x + math.random(-8, 8), y = y, text = text,
                          r = r, g = g, b = b, size = size or 28, age = 0 })
end

-- Where the floating texts of a fighter appear.
function S.head(who)
  if who.is_player then
    local x, y = S.xy(game.player_home)
    return x, y - 100
  end
  return who.x, who.y - 90
end

function S.living()
  local list = {}
  for _, e in ipairs(S.enemies) do
    if not e.dead then list[#list + 1] = e end
  end
  return list
end

function S.enemy_at(mx, my)
  for _, e in ipairs(S.enemies) do
    if not e.dead and game.enemy_hit_test(mx, my, e.x, e.y) then return e end
  end
end

function S.deep_copy(v)
  if type(v) ~= "table" then return v end
  local t = {}
  for k, x in pairs(v) do t[k] = S.deep_copy(x) end
  return t
end

-- Set by combat.lua: ends the combat if it is over, returns true then.
S.check_end = function() return false end

S.reset()
return S
