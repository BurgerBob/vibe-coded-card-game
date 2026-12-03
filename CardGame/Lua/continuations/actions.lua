-- Effects (SPEC.md section 4). Each one takes a `done` continuation as its
-- last argument and calls it after its pause. An effect aimed at or coming
-- from a dead fighter calls done() at once. When an effect ends the combat,
-- done is never called: the rest of the card or intent is dropped.

local S = require("world")

local A = {}

local STATUS_NAME = { strength = "Strength", weak = "Weak", vulnerable = "Vulnerable" }
local STATUS_COLOR = { strength = { 230, 110, 90 }, weak = { 170, 140, 230 }, vulnerable = { 240, 160, 70 } }

local function lunge(who)
  S.fx:tween(0.3, function(k) who.lunge_t = k end, function() who.lunge_t = 0 end)
end

-- Applies `dmg` to dst: Block first, then HP. Feedback, death.
local function take_damage(dst, dmg)
  local absorbed = math.min(dst.block, dmg)
  dst.block = dst.block - absorbed
  local lost = math.min(dst.hp, dmg - absorbed)
  dst.hp = dst.hp - lost
  dst.flash, dst.hit_shake = 1, 1
  local x, y = S.head(dst)
  if lost > 0 then
    local r, g, b = 255, 235, 120
    if dst.is_player then r, g, b = 255, 90, 80 end
    S.float(x, y, tostring(lost), r, g, b, 34 + math.min(lost, 20))
  else
    S.float(x, y, "Blocked", 140, 190, 255, 28)
  end
  S.vis.shake = math.max(S.vis.shake, math.min(3 + lost * 0.6, 16))
  if dst.hp <= 0 and not dst.is_player then dst.dead = true end
end

local function damage(src, dst, base)
  return game.damage(base, src.strength, src.weak > 0, dst.vulnerable > 0)
end

-- One hit of `base` damage.
function A.hit(src, dst, base, done, pause)
  if src.dead or dst.dead then return done() end
  if src.is_player then lunge(src) end
  take_damage(dst, damage(src, dst, base))
  if S.check_end() then return end
  S.wait(pause or (dst.is_player and 0.3 or 0.25), done)
end

-- One hit on every living enemy, all at once.
function A.hit_all(src, base, done)
  if src.dead then return done() end
  lunge(src)
  for _, e in ipairs(S.living()) do take_damage(e, damage(src, e, base)) end
  if S.check_end() then return end
  S.wait(0.3, done)
end

-- One hit on a living enemy picked at random now.
function A.hit_random(src, base, done)
  local living = S.living()
  if #living == 0 then return done() end
  A.hit(src, living[S.rng:int(1, #living)], base, done, 0.2)
end

function A.gain_block(who, n, done)
  if who.dead then return done() end
  who.block = who.block + n
  local x, y = S.head(who)
  S.float(x, y, "+" .. n .. " Block", 130, 180, 255)
  S.wait(who.is_player and 0.15 or 0.25, done)
end

local function add_status(who, kind, n)
  who[kind] = who[kind] + n
  local x, y = S.head(who)
  local c = STATUS_COLOR[kind]
  S.float(x, y, "+" .. n .. " " .. STATUS_NAME[kind], c[1], c[2], c[3])
  if not who.is_player then who.intent_pop = 1 end
end

function A.status(who, kind, n, done)
  if who.dead then return done() end
  add_status(who, kind, n)
  S.wait(0.15, done)
end

function A.status_all_enemies(kind, n, done)
  for _, e in ipairs(S.living()) do add_status(e, kind, n) end
  S.wait(0.3, done)
end

function A.draw(done)
  local dx, dy = S.xy(game.draw_pile_pos)
  if #S.hand >= game.rules.max_hand then
    S.float(640, 470, "Hand is full", 255, 200, 120)
    return S.wait(0.12, done)
  end
  if #S.draw == 0 then
    if #S.discard == 0 then return done() end
    S.draw, S.discard = S.discard, {}
    S.rng:shuffle(S.draw)
    S.float(dx + 40, dy - 90, "Shuffle!", 220, 220, 255)
    S.vis.discard_pulse = 1 -- the drawn card below pulses the draw pile
  end
  local card = table.remove(S.draw)
  card.x, card.y, card.rot, card.scale, card.shake = dx, dy, 0, 0.35, 0
  table.insert(S.hand, card)
  S.vis.draw_pulse = 1
  S.wait(0.12, done)
end

function A.gain_energy(n, done)
  S.energy = S.energy + n
  S.vis.energy_pulse = 1
  local x, y = S.xy(game.energy_pos)
  S.float(x, y - 60, "+" .. n .. " Energy", 255, 190, 80)
  S.wait(0.15, done)
end

-- Not a hit: Block does not absorb it.
function A.lose_hp(who, n, done)
  local lost = math.min(who.hp, n)
  who.hp = who.hp - lost
  who.flash = 1
  local x, y = S.head(who)
  S.float(x, y, "-" .. lost, 255, 90, 80)
  if S.check_end() then return end
  S.wait(0.2, done)
end

function A.shout(who, text, done)
  if who.dead then return done() end
  local x, y = S.head(who)
  S.float(x, y - 10, text, 255, 220, 120, 30)
  S.wait(0.4, done)
end

return A
