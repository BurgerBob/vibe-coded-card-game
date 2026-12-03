-- Effect helpers (SPEC.md section 4). Each one changes the state, kicks its
-- feedback, then yields for its pause, so cards and intents read as plain
-- sequences: `deal(target, 5); deal(target, 5)`. An effect aimed at, or
-- coming from, a dead enemy returns at once, without a pause.
local sched = require("sched")
local state = require("state")
local fx = require("fx")
local S = state.S
local wait = sched.wait

local E = {}

local function dead(unit) return unit.hp <= 0 end

local STATUS_NAME = { strength = "Strength", weak = "Weak", vulnerable = "Vulnerable" }

-- Damage taken, Block first, without pause.
local function take(defender, damage)
  local blocked = math.min(defender.block, damage)
  defender.block = defender.block - blocked
  local lost = math.min(defender.hp, damage - blocked)
  defender.hp = defender.hp - lost
  fx.hit(defender, lost)
end

-- One hit, without pause.
local function hit(attacker, defender, base)
  take(defender, game.damage(base, attacker.strength, attacker.weak > 0, defender.vulnerable > 0))
end

-- The reaction of an enemy the player just hit, even dead (SPEC.md 11).
local function thorns(enemy)
  if enemy.thorns == 0 then return end
  take(S.player, enemy.thorns)
  fx.float(game.player_home.x, game.player_home.y - 115, "Thorns", { 120, 200, 90 }, 28)
  wait(0.2)
end

-- ---- Player effects ----------------------------------------------------

function E.deal(target, base)
  if dead(target) then return end
  fx.lunge(S.player, 0.3)
  hit(S.player, target, base)
  thorns(target)
  wait(0.25)
end

-- All the hits at once, then each Bramble's thorns in turn.
function E.deal_all(base)
  local targets = state.living()
  if #targets == 0 then return end
  fx.lunge(S.player, 0.3)
  for _, e in ipairs(targets) do hit(S.player, e, base) end
  for _, e in ipairs(targets) do thorns(e) end
  wait(0.3)
end

function E.deal_random(base)
  local targets = state.living()
  if #targets == 0 then return end
  fx.lunge(S.player, 0.25)
  local target = targets[state.random(#targets)]
  hit(S.player, target, base)
  thorns(target)
  wait(0.2)
end

-- Asks the player for a hand card (no cancel) and discards it. Returns the
-- card, or nil when the hand is empty.
function E.choose_discard()
  if #S.hand == 0 then return nil end
  local index = sched.step("choose a card to discard", function()
    fx.ui.mode = "discard"
    local picked
    repeat
      sched.frame()
      if game.left_pressed() then
        local mx, my = game.mouse()
        picked = game.hand_card_at(mx, my, #S.hand)
      end
    until picked
    fx.ui.mode = "busy"
    return picked
  end)
  local card = table.remove(S.hand, index)
  S.discard[#S.discard + 1] = card
  fx.to_discard(card)
  wait(0.15)
  return card
end

function E.draw()
  if #S.hand >= game.rules.max_hand then
    fx.float(640, 470, "Hand is full", { 255, 200, 120 }, 30)
  else
    if #S.draw == 0 then
      if #S.discard == 0 then return end
      S.draw, S.discard = S.discard, {}
      state.shuffle(S.draw)
      fx.float(game.draw_pile_pos.x + 40, game.draw_pile_pos.y - 80, "Shuffle!", { 160, 200, 255 }, 30)
    end
    local card = table.remove(S.draw)
    S.hand[#S.hand + 1] = card
    fx.card_drawn(card)
  end
  wait(0.12)
end

function E.gain_energy(n)
  S.energy = S.energy + n
  fx.energy_pulse = 1
  fx.float(game.energy_pos.x, game.energy_pos.y - 60, "+" .. n .. " Energy", { 255, 190, 80 })
  wait(0.15)
end

function E.lose_hp(n)
  local p = S.player
  local lost = math.min(p.hp, n)
  p.hp = p.hp - lost
  fx.player.flash = 1
  fx.float_on(p, "-" .. lost, { 255, 80, 70 }, 36)
  wait(0.2)
end

-- ---- Anyone ------------------------------------------------------------

function E.block(unit, n)
  if dead(unit) then return end
  unit.block = unit.block + n
  fx.float_on(unit, "+" .. n .. " Block", { 130, 180, 255 })
  wait(unit == S.player and 0.15 or 0.25)
end

local function give(unit, status, n)
  unit[status] = unit[status] + n
  fx.float_on(unit, "+" .. n .. " " .. STATUS_NAME[status], fx.status_color(status), 28)
  if unit ~= S.player then fx.pop_intent(unit) end
end

function E.apply(unit, status, n)
  if dead(unit) then return end
  give(unit, status, n)
  wait(0.15)
end

-- Every living enemy (an enemy's Buff: skipped if `source` died).
function E.apply_all_enemies(source, status, n)
  if dead(source) then return end
  for _, e in ipairs(state.living()) do give(e, status, n) end
  wait(0.3)
end

-- ---- Enemy effects -----------------------------------------------------

function E.strike(enemy, base)
  if dead(enemy) then return end
  hit(enemy, S.player, base)
  wait(0.3)
end

function E.shout(enemy, text)
  if dead(enemy) then return end
  fx.float_on(enemy, text, { 255, 220, 120 }, 34)
  wait(0.4)
end

return E
