-- The world: what the combat is made of (model) and what it looks like
-- (visual feedback), plus the rule operations the states call. No control
-- flow here: the states decide when things happen.

local W = {}
local R = game.rules

-- Model: everything the undo snapshots (RNG included, so replays match).
local S = {}
W.S = S
-- Visual feedback only (floating texts, flying cards, pulses, banner).
local fx = {}
W.fx = fx

W.card_by_id = {}
for _, c in ipairs(game.cards) do W.card_by_id[c.id] = c end

-- ---- Random numbers (in the model, so undo replays them) --------------------

function W.rand(n)
  S.seed = S.seed * 6364136223846793005 + 1442695040888963407
  return ((S.seed >> 33) % n) + 1
end

local function shuffle(list)
  for i = #list, 2, -1 do
    local j = W.rand(i)
    list[i], list[j] = list[j], list[i]
  end
end

-- ---- Undo snapshots ------------------------------------------------------------

local function copy(v)
  if type(v) ~= "table" then return v end
  local t = {}
  for k, x in pairs(v) do t[k] = copy(x) end
  return t
end

function W.snapshot() return copy(S) end

function W.restore(snap)
  for k in pairs(S) do S[k] = nil end
  for k, v in pairs(copy(snap)) do S[k] = v end
end

-- ---- Run and combat setup ----------------------------------------------------

local function fighter(hp, max_hp)
  return { hp = hp, max_hp = max_hp, display_hp = hp, block = 0, strength = 0, weak = 0, vulnerable = 0,
           flash = 0, hit_shake = 0, lunge_t = 0 }
end

function W.reset_fx()
  fx.floats, fx.fliers = {}, {}
  fx.shake, fx.energy_pulse, fx.draw_pulse, fx.discard_pulse = 0, 0, 0, 0
  fx.banner = nil
end

function W.new_run()
  for k in pairs(S) do S[k] = nil end
  S.seed = math.random(1, 1 << 40)
  S.player = fighter(R.start_hp, R.start_hp)
  S.deck = {}
  for i = 1, R.deck_size do S.deck[i] = game.cards[W.rand(#game.cards)].id end
  S.combat = 0
end

function W.new_combat()
  S.combat = S.combat + 1
  S.turn = 0
  local p = S.player
  p.block, p.strength, p.weak, p.vulnerable = 0, 0, 0, 0
  S.max_energy, S.energy = R.max_energy, 0
  S.draw, S.discard, S.hand, S.playing = {}, {}, {}, nil
  for i, id in ipairs(S.deck) do S.draw[i] = id end
  shuffle(S.draw)
  S.enemies = {}
  local count = 1 + W.rand(2)
  local homes = { game.enemy_homes(count) }
  for i = 1, count do
    local kind = game.enemies[W.rand(#game.enemies)]
    local hp = kind.min_hp + W.rand(kind.max_hp - kind.min_hp + 1) - 1
    local e = fighter(hp, hp)
    e.id, e.name, e.index, e.thorns = kind.id, kind.name, i, kind.thorns
    e.x, e.y = homes[2 * i - 1], homes[2 * i]
    e.turn, e.dead, e.death_t, e.spawn_t, e.spawn_delay, e.intent_pop = 0, false, 0, 0, nil, 0
    W.roll_intent(e)
    S.enemies[i] = e
  end
  W.reset_fx()
end

function W.roll_intent(e)
  local kind, value, hits = game.next_intent(e.id, e.turn, W.rand(1000000000))
  e.intent = { kind = kind, value = value, hits = hits }
  e.intent_pop = 1
end

function W.living_enemies()
  local list = {}
  for _, e in ipairs(S.enemies) do if not e.dead then list[#list + 1] = e end end
  return list
end

-- "victory", "defeat" or nil.
function W.outcome()
  if S.player.hp <= 0 then return "defeat" end
  if #W.living_enemies() == 0 then return "victory" end
  return nil
end

-- ---- Feedback --------------------------------------------------------------

function W.float(x, y, text, r, g, b, size)
  fx.floats[#fx.floats + 1] = { x = x, y = y, text = text, r = r, g = g, b = b, size = size or 30, age = 0 }
end

local function pos_of(f)
  if f == S.player then return game.player_home.x, game.player_home.y end
  return f.x, f.y
end

local function float_over(f, text, r, g, b)
  local x, y = pos_of(f)
  W.float(x, y - 110, text, r, g, b)
end

function W.banner(text, duration) fx.banner = { text = text, t = 0, duration = duration } end

function W.lunge(f) f.lunge_t = 0.001 end

-- ---- Rule operations (each one is one effect of SPEC section 4) --------------

-- Reactions to the hits of the current effect (Brambles whose thorns fire):
-- the Action state that ran the effect pushes them right after it.
W.reactions = {}

-- One hit: Rules.Damage, then the damage lands.
function W.hit(attacker, defender, base)
  local dmg = game.damage(base, attacker.strength, attacker.weak > 0, defender.vulnerable > 0)
  W.take_damage(defender, dmg)
  if attacker == S.player then
    W.lunge(S.player)
    if defender.thorns > 0 then W.reactions[#W.reactions + 1] = defender end
  end
end

-- Damage landing: Block first, then HP, with the hit feedback.
function W.take_damage(defender, dmg)
  local absorbed = math.min(defender.block, dmg)
  defender.block = defender.block - absorbed
  local lost = math.min(defender.hp, dmg - absorbed)
  defender.hp = defender.hp - lost
  defender.flash, defender.hit_shake = 1, 1
  if lost > 0 then float_over(defender, tostring(lost), 255, 90, 80)
  else float_over(defender, "Blocked", 150, 190, 255) end
  fx.shake = math.max(fx.shake, dmg >= 12 and 12 or 5)
  if defender ~= S.player and defender.hp <= 0 then defender.dead = true end
end

function W.gain_block(f, n)
  f.block = f.block + n
  float_over(f, "+" .. n .. " Block", 120, 180, 255)
end

local status_names = { strength = "Strength", weak = "Weak", vulnerable = "Vulnerable" }

function W.add_status(f, status, n)
  f[status] = f[status] + n
  float_over(f, "+" .. n .. " " .. status_names[status], 230, 200, 120)
  if f ~= S.player then f.intent_pop = 1 end
end

function W.gain_energy(n)
  S.energy = S.energy + n
  fx.energy_pulse = 1
  W.float(game.energy_pos.x, game.energy_pos.y - 60, "+" .. n .. " Energy", 255, 190, 80)
end

function W.lose_hp(n)
  local p = S.player
  local lost = math.min(p.hp, n)
  p.hp = p.hp - lost
  p.flash = 1
  float_over(p, "-" .. lost, 255, 90, 80)
end

function W.shout(f, text) float_over(f, text, 240, 220, 160) end

function W.tick_statuses(f)
  f.weak = math.max(0, f.weak - 1)
  f.vulnerable = math.max(0, f.vulnerable - 1)
end

-- Draws one card. Returns false when nothing could be drawn.
function W.draw_card()
  if #S.hand >= R.max_hand then
    W.float(640, 440, "Hand is full", 255, 120, 100)
    return true
  end
  if #S.draw == 0 then
    if #S.discard == 0 then return false end
    S.draw, S.discard = S.discard, {}
    shuffle(S.draw)
    fx.draw_pulse, fx.discard_pulse = 1, 1
    W.float(game.draw_pile_pos.x, game.draw_pile_pos.y - 80, "Shuffle!", 200, 220, 255)
  end
  local id = table.remove(S.draw)
  local p = game.draw_pile_pos
  S.hand[#S.hand + 1] = { id = id, x = p.x, y = p.y, rot = 0, scale = 0.4, shake = 0 }
  fx.draw_pulse = 1
  return true
end

-- A card (hand item) flies to the discard pile.
function W.discard(item)
  S.discard[#S.discard + 1] = item.id
  fx.fliers[#fx.fliers + 1] = { id = item.id, x = item.x, y = item.y, rot = item.rot, scale = item.scale, t = 0 }
  fx.discard_pulse = 1
end

return W
