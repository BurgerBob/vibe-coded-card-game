-- Effects (SPEC.md section 4): each constructor returns one queue action
-- that applies the effect once, then pauses. An effect aimed at or coming
-- from a dead enemy returns false from its step: skipped without pause.
-- Player and enemies share the same "fighter" fields (hp, block, strength...).
local W = require("world")
local A = require("queue").actions
local C = W.colors

local fx = {}

local function player() return W.S.player end

-- One hit, with its feedback. The caller checks that both sides are alive.
local function hit(attacker, defender, base)
  local damage = game.damage(base, attacker.strength, attacker.weak > 0, defender.vulnerable > 0)
  local absorbed = math.min(defender.block, damage)
  defender.block = defender.block - absorbed
  local lost = math.min(defender.hp, damage - absorbed)
  defender.hp = defender.hp - lost
  defender.flash, defender.shake = 1, 1
  if lost > 0 then
    W.float_on(defender, "-" .. lost, C.damage)
  else
    W.float_on(defender, "Blocked", C.blocked)
  end
  W.V.shake = math.max(W.V.shake, lost >= 12 and 12 or lost > 0 and 6 or 2)
  if defender.hp <= 0 and defender ~= player() then
    defender.dead = true
    defender.death = 0.001 -- starts the fade-out (view)
  end
end

local function name_of(who) return who.name or "player" end

-- ---- Player attacks --------------------------------------------------------

function fx.deal(target, base)
  return A.step(("deal %d to %s"):format(base, target.name), 0.25, function()
    if target.dead then return false end
    player().lunge = 0.001
    hit(player(), target, base)
  end)
end

function fx.deal_all(base)
  return A.step(("deal %d to every enemy"):format(base), 0.3, function()
    local targets = W.living()
    if #targets == 0 then return false end
    player().lunge = 0.001
    for _, e in ipairs(targets) do hit(player(), e, base) end
  end)
end

function fx.deal_random(base)
  return A.step(("deal %d to a random enemy"):format(base), 0.2, function()
    local targets = W.living()
    if #targets == 0 then return false end
    player().lunge = 0.001
    hit(player(), targets[W.rand(#targets)], base)
  end)
end

-- ---- Enemy attacks -----------------------------------------------------------

function fx.hit_player(enemy, base)
  return A.step(("%s hits for %d"):format(enemy.name, base), 0.3, function()
    if enemy.dead then return false end
    hit(enemy, player(), base)
  end)
end

-- ---- Block, statuses, energy, HP -----------------------------------------------

local function gain_block(who, n, pause)
  return A.step(("%s gains %d Block"):format(name_of(who), n), pause, function()
    if who.dead then return false end
    who.block = who.block + n
    W.float_on(who, "+" .. n .. " Block", C.block)
  end)
end

function fx.block(n) return gain_block(player(), n, 0.15) end
function fx.enemy_block(enemy, n) return gain_block(enemy, n, 0.25) end

local status_names = { strength = "Strength", weak = "Weak", vulnerable = "Vulnerable" }

local function add_status(who, kind, n)
  who[kind] = who[kind] + n
  W.float_on(who, ("+%d %s"):format(n, status_names[kind]), C[kind])
  if who.intent then who.intent_pop = 1 end
end

-- kind: "strength", "weak" or "vulnerable". source: the enemy applying it, if any.
function fx.apply(target, kind, n, source)
  return A.step(("apply %d %s to %s"):format(n, kind, name_of(target)), 0.15, function()
    if target.dead or (source and source.dead) then return false end
    add_status(target, kind, n)
  end)
end

function fx.apply_to_player(kind, n, source) return fx.apply(player(), kind, n, source) end
function fx.gain_strength(n) return fx.apply_to_player("strength", n) end

function fx.buff_all(source, n)
  return A.step(("%s: every enemy +%d Strength"):format(source.name, n), 0.3, function()
    if source.dead then return false end
    for _, e in ipairs(W.living()) do add_status(e, "strength", n) end
  end)
end

function fx.gain_energy(n)
  return A.step(("gain %d Energy"):format(n), 0.15, function()
    W.S.energy = W.S.energy + n
    W.V.energy_pulse = 1
    W.float(game.energy_pos.x, game.energy_pos.y - 60, "+" .. n .. " Energy", C.energy)
  end)
end

function fx.lose_hp(n)
  return A.step(("lose %d HP"):format(n), 0.2, function()
    local p = player()
    p.hp = math.max(0, p.hp - n)
    p.flash = 1
    W.float_on(p, "-" .. n, C.damage)
  end)
end

function fx.shout(enemy, text)
  return A.step(("%s shouts"):format(enemy.name), 0.4, function()
    if enemy.dead then return false end
    W.float_on(enemy, text, C.info)
  end)
end

-- ---- Drawing a card (SPEC.md section 2) -------------------------------------------

local function draw_card()
  local S, V = W.S, W.V
  local pile = game.draw_pile_pos
  if #S.hand >= game.rules.max_hand then
    W.float(pile.x + 120, pile.y - 90, "Hand is full", C.info, 26)
    return
  end
  if #S.draw == 0 then
    if #S.discard == 0 then return false end
    S.draw, S.discard = S.discard, {}
    W.shuffle(S.draw)
    V.flying = {} -- their cards are back in the draw pile
    V.draw_pulse, V.discard_pulse = 1, 1
    W.float(pile.x + 40, pile.y - 80, "Shuffle!", C.info, 28)
  end
  local card = table.remove(S.draw)
  card.x, card.y, card.rot, card.scale, card.shake = pile.x, pile.y, 0, 0.4, 0
  table.insert(S.hand, card)
  V.draw_pulse = 1
end

function fx.draw(label)
  return A.step(label or "draw a card", 0.12, draw_card)
end

return fx
