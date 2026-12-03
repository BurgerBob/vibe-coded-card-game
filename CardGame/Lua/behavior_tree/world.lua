-- The game state (bb.S) and the rules that change it, with their feedback
-- (bb.view). Plain functions, called by the leaves of the trees.
--
-- bb.S holds everything undo restores, random generator included, and
-- nothing else; it is plain data (no functions, no shared references) so a
-- deep copy is a snapshot. Enemies and target are referred to by index.
local W = {}

local CARD, ENEMY = {}, {}
for _, c in ipairs(game.cards) do CARD[c.id] = c end
for _, e in ipairs(game.enemies) do ENEMY[e.id] = e end
W.CARD, W.ENEMY = CARD, ENEMY

-- ---- Random (xorshift64, its state lives in S so undo replays it) ---------

local function next_random(S)
  local x = S.rng
  x = x ~ (x << 13)
  x = x ~ (x >> 7)
  x = x ~ (x << 17)
  S.rng = x
  return x
end

function W.random_int(S, lo, hi)
  return lo + (next_random(S) >> 1) % (hi - lo + 1)
end

local function shuffle(S, list)
  for i = #list, 2, -1 do
    local j = W.random_int(S, 1, i)
    list[i], list[j] = list[j], list[i]
  end
end

function W.copy(t)
  if type(t) ~= "table" then return t end
  local c = {}
  for k, v in pairs(t) do c[k] = W.copy(v) end
  return c
end

-- ---- Feedback ------------------------------------------------------------------

function W.float(bb, x, y, text, r, g, b, size)
  local f = bb.view.floats
  f[#f + 1] = { x = x, y = y, text = text, r = r, g = g, b = b, size = size or 28, age = 0 }
end

local function pos_of(fighter)
  if fighter.is_player then return game.player_home.x, game.player_home.y end
  return fighter.x, fighter.y
end

function W.over_end_turn(x, y)
  local b = game.end_turn_button
  return x >= b.x and x <= b.x + b.w and y >= b.y and y <= b.y + b.h
end

-- ---- Run, combat, turns ------------------------------------------------------

function W.new_run(seed)
  local S = {
    rng = seed, combat = 0, turn = 0, deck = {}, next_uid = 0,
    player = { is_player = true, hp = game.rules.start_hp, max_hp = game.rules.start_hp,
               display_hp = game.rules.start_hp, block = 0, strength = 0, weak = 0, vulnerable = 0,
               flash = 0, hit_shake = 0, lunge_t = 0 },
    energy = 0, max_energy = game.rules.max_energy,
    draw = {}, hand = {}, discard = {}, playing = nil, enemies = {},
  }
  for i = 1, game.rules.deck_size do
    S.deck[i] = game.cards[W.random_int(S, 1, #game.cards)].id
  end
  return S
end

function W.start_combat(bb)
  local S, p = bb.S, bb.S.player
  S.combat, S.turn = S.combat + 1, 0
  p.block, p.strength, p.weak, p.vulnerable = 0, 0, 0, 0
  S.max_energy, S.energy = game.rules.max_energy, 0
  S.draw, S.hand, S.discard, S.playing = {}, {}, {}, nil
  for i, id in ipairs(S.deck) do
    S.next_uid = S.next_uid + 1
    S.draw[i] = { uid = S.next_uid, id = id }
  end
  shuffle(S, S.draw)
  S.enemies = {}
  local count = W.random_int(S, 2, 3)
  local homes = { game.enemy_homes(count) }
  for i = 1, count do
    local kind = game.enemies[W.random_int(S, 1, #game.enemies)]
    local hp = W.random_int(S, kind.min_hp, kind.max_hp)
    local e = { id = kind.id, name = kind.name, index = i, x = homes[2 * i - 1], y = homes[2 * i],
                hp = hp, max_hp = hp, display_hp = hp, block = 0, strength = 0, weak = 0, vulnerable = 0,
                thorns = kind.thorns, turn = 0, dead = false, flash = 0, hit_shake = 0, lunge_t = 0, spawn_t = 0, death_t = 0,
                dropping = false, intent_pop = 0 }
    e.intent = W.roll_intent(S, e)
    S.enemies[i] = e
  end
  bb.undo = {}
  bb.view.cards = {}
  bb.reactions = {}
end

function W.roll_intent(S, e)
  local kind, value, hits = game.next_intent(e.id, e.turn, W.random_int(S, 1, 1000000000))
  return { kind = kind, value = value, hits = hits }
end

function W.living(S)
  local list = {}
  for i, e in ipairs(S.enemies) do
    if not e.dead then list[#list + 1] = i end
  end
  return list
end

function W.outcome(S)
  if S.player.hp <= 0 then return "defeat" end
  if #S.enemies > 0 and #W.living(S) == 0 then return "victory" end
  return nil
end

function W.start_player_turn(bb)
  local S = bb.S
  S.turn = S.turn + 1
  S.player.block = 0
  S.energy = S.max_energy
  bb.view.energy_pulse = 1
  bb.view.banner = { text = "Your Turn", t = 0, life = 1.2 }
  bb.undo = {}
end

function W.end_player_turn(bb)
  local p = bb.S.player
  p.weak, p.vulnerable = math.max(0, p.weak - 1), math.max(0, p.vulnerable - 1)
  bb.undo = {}
end

function W.start_enemy_turn(bb)
  bb.view.banner = { text = "Enemy Turn", t = 0, life = 1.2 }
  for _, e in ipairs(bb.S.enemies) do e.block = 0 end
end

function W.end_enemy_turn(bb)
  local S = bb.S
  for _, i in ipairs(W.living(S)) do
    local e = S.enemies[i]
    e.weak, e.vulnerable = math.max(0, e.weak - 1), math.max(0, e.vulnerable - 1)
    e.turn = e.turn + 1
    e.intent = W.roll_intent(S, e)
    e.intent_pop = 1
  end
end

-- ---- Cards -------------------------------------------------------------------------

function W.draw_card(bb)
  local S, view = bb.S, bb.view
  if #S.hand >= game.rules.max_hand then
    W.float(bb, 640, 470, "Hand is full", 255, 200, 120, 26)
    return
  end
  if #S.draw == 0 then
    if #S.discard == 0 then return end
    S.draw, S.discard = S.discard, {}
    shuffle(S, S.draw)
    for _, c in ipairs(S.draw) do view.cards[c.uid] = nil end -- back on the pile at once
    W.float(bb, game.draw_pile_pos.x + 110, game.draw_pile_pos.y - 30, "Shuffle!", 200, 220, 255, 26)
    view.discard_pulse = 1
  end
  S.hand[#S.hand + 1] = table.remove(S.draw)
  view.draw_pulse = 1
end

-- Hand card i (default: the rightmost) to the discard pile.
function W.discard_from_hand(bb, i)
  local S = bb.S
  S.discard[#S.discard + 1] = table.remove(S.hand, i)
end

-- Snapshot for undo, then pay and move the card to the middle.
function W.begin_play(bb)
  local S = bb.S
  bb.undo[#bb.undo + 1] = W.copy(S)
  local card = table.remove(S.hand, bb.pick.index)
  S.energy = S.energy - CARD[card.id].cost
  S.playing = card
  bb.view.energy_pulse = 1
end

function W.finish_play(bb)
  local S = bb.S
  S.discard[#S.discard + 1] = S.playing
  S.playing = nil
end

function W.undo(bb)
  bb.S = table.remove(bb.undo)
  bb.view.energy_pulse = 1
end

function W.too_poor(bb)
  local S, card = bb.S, bb.S.hand[bb.pick.index]
  local v = bb.view.cards[card.uid]
  if v then v.shake = 1 end
  local x, y = game.hand_layout(bb.pick.index, #S.hand)
  W.float(bb, x, y - 150, "Not enough energy", 255, 120, 110, 24)
end

-- ---- Effects ---------------------------------------------------------------------------

-- Damage already computed: Block first, then HP; hit feedback.
local function take_damage(bb, defender, dmg)
  local blocked = math.min(defender.block, dmg)
  defender.block = defender.block - blocked
  local lost = math.min(defender.hp, dmg - blocked)
  defender.hp = defender.hp - lost
  defender.flash, defender.hit_shake = 1, 1
  local x, y = pos_of(defender)
  if lost > 0 then
    W.float(bb, x, y - 60, tostring(lost), 255, 80, 70, 34 + math.min(lost, 20))
  else
    W.float(bb, x, y - 60, "Blocked", 150, 190, 255, 28)
  end
  bb.view.shake = math.max(bb.view.shake, 3 + math.min(lost, 20) * 0.6)
  if not defender.is_player and defender.hp <= 0 then defender.dead = true end
end

-- One hit: Rules.Damage, then Block and HP. A player's hit on an enemy
-- with thorns queues a reaction, run by the effect right after it.
function W.hit(bb, attacker, defender, base)
  take_damage(bb, defender, game.damage(base, attacker.strength, attacker.weak > 0, defender.vulnerable > 0))
  if attacker.is_player then
    attacker.lunge_t = 0.01
    if defender.thorns > 0 then
      bb.reactions[#bb.reactions + 1] = { kind = "thorns", enemy = defender.index, value = defender.thorns }
    end
  end
end

-- The queued reactions, emptied.
function W.take_reactions(bb)
  local list = bb.reactions
  bb.reactions = {}
  return list
end

-- Thorns: a plain hit on the player (no Strength, Weak or Vulnerable).
function W.thorns(bb, n)
  take_damage(bb, bb.S.player, n)
  W.float(bb, game.player_home.x, game.player_home.y - 110, "Thorns", 120, 200, 90, 26)
end

function W.gain_block(bb, who, n)
  who.block = who.block + n
  local x, y = pos_of(who)
  W.float(bb, x, y - 40, "+" .. n .. " Block", 120, 180, 255, 26)
end

local STATUS_NAME = { strength = "Strength", weak = "Weak", vulnerable = "Vulnerable" }
local STATUS_COLOR = { strength = { 230, 90, 80 }, weak = { 170, 140, 230 }, vulnerable = { 240, 160, 70 } }

function W.apply_status(bb, who, status, n)
  who[status] = who[status] + n
  if not who.is_player then who.intent_pop = 0.6 end
  local x, y = pos_of(who)
  local c = STATUS_COLOR[status]
  W.float(bb, x, y - 20, "+" .. n .. " " .. STATUS_NAME[status], c[1], c[2], c[3], 24)
end

function W.gain_energy(bb, n)
  bb.S.energy = bb.S.energy + n
  bb.view.energy_pulse = 1
  W.float(bb, game.energy_pos.x, game.energy_pos.y - 60, "+" .. n .. " Energy", 255, 200, 90, 26)
end

function W.lose_hp(bb, n)
  local p = bb.S.player
  local lost = math.min(p.hp, n)
  p.hp = p.hp - lost
  p.flash = 1
  W.float(bb, game.player_home.x, game.player_home.y - 60, "-" .. lost, 255, 80, 70, 32)
end

function W.shout(bb, who, text)
  W.float(bb, who.x, who.y - 170, text, 255, 210, 90, 30)
end

return W
