-- The game state: plain data only (no visuals, no functions), so that a
-- snapshot for undo is a deep copy. `state.S` is the one state table; undo
-- restores it in place, so every module may keep a reference to it.
local state = {}
local S = {}
state.S = S

-- ---- Random numbers ------------------------------------------------------
-- Our own generator, its seed kept in S: a snapshot also rewinds the dice,
-- so a card played again after an undo rolls the same numbers.

local function next_bits()
  S.seed = S.seed * 6364136223846793005 + 1442695040888963407 -- wraps (64-bit)
  return S.seed >> 33                                          -- 31 bits
end

-- An integer between 1 and n.
function state.random(n)
  return next_bits() % n + 1
end

function state.range(lo, hi)
  return lo + state.random(hi - lo + 1) - 1
end

function state.shuffle(list)
  for i = #list, 2, -1 do
    local j = state.random(i)
    list[i], list[j] = list[j], list[i]
  end
end

-- ---- Snapshots (undo) ----------------------------------------------------

local function copy(value, seen)
  if type(value) ~= "table" then return value end
  if seen[value] then return seen[value] end
  local t = {}
  seen[value] = t
  for k, v in pairs(value) do t[k] = copy(v, seen) end
  return t
end

function state.snapshot()
  return copy(S, {})
end

function state.restore(snapshot)
  for k in pairs(S) do S[k] = nil end
  for k, v in pairs(copy(snapshot, {})) do S[k] = v end
end

-- ---- Setup (SPEC.md section 1) -------------------------------------------

local function fighter(hp)
  return { hp = hp, max_hp = hp, block = 0, strength = 0, weak = 0, vulnerable = 0 }
end

function state.new_run()
  state.restore({ seed = math.random(1, 1 << 30), combat = 0, next_uid = 0, deck = {} })
  S.player = fighter(game.rules.start_hp)
  for _ = 1, game.rules.deck_size do
    S.next_uid = S.next_uid + 1
    S.deck[#S.deck + 1] = { uid = S.next_uid, id = state.random(#game.cards) }
  end
end

-- Next intent of an enemy, for its current turn counter.
function state.roll_intent(e)
  local kind, value, hits = game.next_intent(e.id, e.turn, state.random(1000000000))
  e.intent = { kind = kind, value = value, hits = hits }
end

function state.new_combat()
  S.combat = S.combat + 1
  S.turn = 0
  local p = S.player
  p.block, p.strength, p.weak, p.vulnerable = 0, 0, 0, 0
  S.max_energy, S.energy = game.rules.max_energy, 0
  S.draw, S.hand, S.discard = table.move(S.deck, 1, #S.deck, 1, {}), {}, {}
  state.shuffle(S.draw)
  local count = 1 + state.random(2)
  local homes = { game.enemy_homes(count) }
  S.enemies = {}
  for slot = 1, count do
    local id = state.random(#game.enemies)
    local kind = game.enemies[id]
    local e = fighter(state.range(kind.min_hp, kind.max_hp))
    e.id, e.name, e.slot, e.turn, e.thorns = id, kind.name, slot, 0, kind.thorns
    e.x, e.y = homes[slot * 2 - 1], homes[slot * 2]
    state.roll_intent(e)
    S.enemies[slot] = e
  end
end

-- ---- Queries -------------------------------------------------------------

function state.living()
  local list = {}
  for _, e in ipairs(S.enemies) do
    if e.hp > 0 then list[#list + 1] = e end
  end
  return list
end

function state.combat_over()
  return S.player.hp <= 0 or #state.living() == 0
end

function state.card(instance)
  return game.cards[instance.id]
end

-- The living enemy under the mouse, or nil.
function state.enemy_at(mx, my)
  for _, e in ipairs(state.living()) do
    if game.enemy_hit_test(mx, my, e.x, e.y) then return e end
  end
end

return state
