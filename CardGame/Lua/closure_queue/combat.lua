-- The combat flow (SPEC.md sections 1, 2, 3, 5, 10) as queue actions.
-- Each phase is an action that, when it runs, pushes the next steps right
-- after itself: a player turn pushes its draws and a "choose" action, a card
-- pushes its effects then a new "choose", the end of turn pushes the enemy
-- turn, which ends by pushing the next player turn.
local W = require("world")
local A = require("queue").actions
local fx = require("effects")
local cards = require("cards")
local intents = require("intents")
local R = game.rules

local C = {}

local function fighter(hp, max_hp, x, y)
  return { hp = hp, max_hp = max_hp, display_hp = hp, block = 0, strength = 0, weak = 0, vulnerable = 0,
           x = x, y = y, flash = 0, shake = 0, lunge = 0 }
end

local function roll_intent(e)
  local kind, value, hits = game.next_intent(e.id, e.turn, W.rand(1000000000))
  e.intent = { kind = kind, value = value, hits = hits }
end

local function decrease_statuses(f)
  f.weak = math.max(0, f.weak - 1)
  f.vulnerable = math.max(0, f.vulnerable - 1)
end

-- ---- Run and combat start -----------------------------------------------------

function C.new_run()
  local home = game.player_home
  W.S = { seed = math.random(1, 2 ^ 31 - 1), combat = 0, deck = {},
          player = fighter(R.start_hp, R.start_hp, home.x, home.y) }
  for i = 1, R.deck_size do W.S.deck[i] = W.rand(#game.cards) end
  C.start_combat()
end

function C.start_combat()
  local old = W.S
  local p = old.player
  local S = { seed = old.seed, deck = old.deck, combat = old.combat + 1, turn = 0,
              player = fighter(p.hp, p.max_hp, p.x, p.y),
              energy = 0, max_energy = R.max_energy,
              draw = {}, hand = {}, discard = {}, enemies = {}, playing = nil }
  W.S = S
  for i, id in ipairs(S.deck) do S.draw[i] = { id = id } end
  W.shuffle(S.draw)

  local count = W.rand(2) + 1
  local homes = { game.enemy_homes(count) }
  for i = 1, count do
    local kind = game.enemies[W.rand(#game.enemies)]
    local hp = kind.min_hp + W.rand(kind.max_hp - kind.min_hp + 1) - 1
    local e = fighter(hp, hp, homes[2 * i - 1], homes[2 * i])
    e.id, e.name, e.index, e.turn, e.thorns = kind.id, kind.name, i, 0, kind.thorns
    e.spawn, e.death, e.dead, e.intent_pop = 0, 0, false, 0
    roll_intent(e)
    S.enemies[i] = e
  end

  W.undo = {}
  W.reset_visuals()
  local Q, V = W.Q, W.V
  Q:clear()
  Q:push(A.tween("fade in", 0.5, function(k) V.fade = 1 - k end))
  Q:push(A.once("banner: Combat " .. S.combat, function() W.banner("Combat " .. S.combat) end))
  for i, e in ipairs(S.enemies) do
    Q:push(A.step("drop in " .. e.name, i == 1 and 0.15 or 0.2, function() e.spawn = 0.001 end))
  end
  Q:push(A.wait_until("banner: Combat " .. S.combat, function() return V.banner == nil end))
  Q:push(C.player_turn())
end

-- ---- Player turn -------------------------------------------------------------------

function C.player_turn()
  return A.once("start of player turn", function()
    local S = W.S
    S.turn = S.turn + 1
    S.player.block = 0
    S.energy = S.max_energy
    W.V.energy_pulse = 1
    W.banner("Your Turn")
    W.undo = {}
    W.Q:next(A.wait(0.6, "banner: Your Turn"))
    for i = 1, R.hand_size do W.Q:next(fx.draw(("draw %d/%d"):format(i, R.hand_size))) end
    W.Q:next(C.choose())
  end)
end

local function undo()
  local snapshot = table.remove(W.undo)
  if not snapshot then return end
  W.S = snapshot
  W.V.flying = {}
  W.V.energy_pulse = 1
end

-- Waits for the player's choice: a card, End Turn, or Z (undo).
function C.choose()
  return A.await("choose: waiting for the player", function(fresh)
    local S, V = W.S, W.V
    V.mode = "choose"
    if fresh then return false end
    local mx, my = game.mouse()
    if game.key_pressed("Z") then
      undo()
      return false
    end
    if game.key_pressed("E") or (game.left_pressed() and W.over_end_turn_button(mx, my)) then
      W.Q:next(C.end_turn())
      return true
    end
    if not game.left_pressed() then return false end
    local i = game.hand_card_at(mx, my, #S.hand)
    if not i then return false end
    local card = S.hand[i]
    local info = W.card_info(card)
    if info.cost > S.energy then
      card.shake = 1
      W.float(card.x, card.y - 170, "Not enough energy", W.colors.damage, 24)
      return false
    end
    W.Q:next(info.target == "Enemy" and C.target(card) or C.play(card, nil))
    return true
  end)
end

-- Waits for the player to pick the card's target.
function C.target(card)
  return A.await("target: " .. W.card_info(card).name .. " (pick an enemy)", function(fresh)
    local V = W.V
    V.mode, V.selected = "target", card
    if fresh then return false end
    if game.right_pressed() or game.key_pressed("Escape") then
      W.Q:next(C.choose())
      return true
    end
    if not game.left_pressed() then return false end
    local enemy = W.enemy_at(game.mouse())
    W.Q:next(enemy and C.play(card, enemy) or C.choose())
    return true
  end)
end

function C.play(card, target)
  local info = W.card_info(card)
  return A.once("play " .. info.name, function()
    local S, Q = W.S, W.Q
    table.insert(W.undo, W.snapshot())
    S.energy = S.energy - info.cost
    W.V.energy_pulse = 1
    for i, c in ipairs(S.hand) do
      if c == card then table.remove(S.hand, i) break end
    end
    S.playing = card
    Q:next(A.wait(0.22, info.name .. ": shown"))
    for _, effect in ipairs(cards[info.name](fx, target)) do
      effect.label = info.name .. ": " .. effect.label
      Q:next(effect)
    end
    Q:next(A.once(info.name .. ": to the discard pile", function()
      S.playing = nil
      table.insert(S.discard, card)
      W.fly_to_discard(card)
    end))
    Q:next(C.choose())
  end)
end

-- ---- End of the player turn, enemy turn ----------------------------------------------

local function discard_hand()
  local wait = 0
  return A.new("discard the hand", function(dt)
    local S = W.S
    wait = wait - dt
    if wait > 0 then return false end
    if #S.hand == 0 then return true end
    local card = table.remove(S.hand) -- rightmost first
    table.insert(S.discard, card)
    W.fly_to_discard(card)
    wait = 0.06
    return false
  end)
end

function C.end_turn()
  return A.once("end of player turn", function()
    W.undo = {}
    decrease_statuses(W.S.player)
    W.Q:next(discard_hand())
    W.Q:next(C.enemy_turn())
  end)
end

local function enemy_acts(e)
  return A.once(e.name .. " acts", function()
    if e.dead then return end
    e.lunge = 0.001
    W.Q:next(A.wait(0.2, e.name .. " lunges"))
    for _, effect in ipairs(intents[e.intent.kind](fx, e, e.intent)) do W.Q:next(effect) end
  end)
end

function C.enemy_turn()
  return A.once("start of enemy turn", function()
    local S, Q = W.S, W.Q
    W.banner("Enemy Turn")
    for _, e in ipairs(S.enemies) do e.block = 0 end
    Q:next(A.wait(0.9, "banner: Enemy Turn"))
    for _, e in ipairs(S.enemies) do Q:next(enemy_acts(e)) end
    Q:next(A.once("enemies: statuses and next intents", function()
      for _, e in ipairs(W.living()) do
        decrease_statuses(e)
        e.turn = e.turn + 1
        roll_intent(e)
        e.intent_pop = 1
      end
    end))
    Q:next(A.wait(0.4, "end of enemy turn"))
    Q:next(C.player_turn())
  end)
end

-- ---- End of combat (SPEC.md section 5) --------------------------------------------------

local function end_screen(win)
  local V = W.V
  return A.once(win and "victory" or "defeat", function()
    V.end_screen = { win = win, t = 0 }
    W.Q:next(A.wait_until("end screen: waiting for a click", function()
      return V.end_screen.t >= 1 and game.left_pressed()
    end))
    W.Q:next(A.tween("fade out", 0.5, function(k) V.fade = k end))
    W.Q:next(A.once(win and "next combat" or "new run", win and C.start_combat or C.new_run))
  end)
end

-- Called by the queue after every action step: the combat ends as soon as
-- one side is down, dropping whatever was still queued.
function C.check_end()
  local S = W.S
  if S.over then return end
  local lost = S.player.hp <= 0
  local won = #W.living() == 0
  if not (lost or won) then return end
  S.over = true
  W.undo = {}
  if S.playing then
    W.fly_to_discard(S.playing)
    S.playing = nil
  end
  W.Q:clear()
  W.Q:push(end_screen(won and not lost))
end

return C
