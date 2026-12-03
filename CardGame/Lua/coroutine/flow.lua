-- The combat flow as straight-line code: a run is a loop of combats, a
-- combat a loop of turns, and anything that takes time yields (wait,
-- animate, waiting for a click). `run` is the one coroutine resumed each
-- frame; each `step` names where it is for the debug line.
local sched = require("sched")
local state = require("state")
local fx = require("fx")
local E = require("effects")
local cards = require("cards")
local intents = require("intents")
local S = state.S
local wait, step, frame = sched.wait, sched.step, sched.frame

local function clicked_end_turn()
  if game.key_pressed("E") then return true end
  if not game.left_pressed() then return false end
  local mx, my = game.mouse()
  local b = game.end_turn_button
  return mx >= b.x and mx <= b.x + b.w and my >= b.y and my <= b.y + b.h
end

-- ---- Player turn (SPEC.md section 2) -----------------------------------

-- Waits for a living enemy to be clicked: returns it, or nil if cancelled.
local function choose_target(index)
  fx.ui.mode, fx.ui.selected = "target", index
  local enemy
  repeat
    frame()
    if game.left_pressed() then enemy = state.enemy_at(game.mouse()) end
  until game.left_pressed() or game.right_pressed() or game.key_pressed("Escape")
  fx.ui.mode, fx.ui.selected = "busy", nil
  return enemy
end

local function play_card(index, target)
  fx.ui.mode = "busy"
  local card = table.remove(S.hand, index)
  S.energy = S.energy - state.card(card).cost
  fx.energy_pulse = 1
  fx.ui.playing = card
  fx.to_play_spot(card, 0.22)
  cards[state.card(card).name](target)
  fx.ui.playing = nil
  S.discard[#S.discard + 1] = card
  fx.to_discard(card)
end

-- A click on hand card `index`: refused, aimed then played, or played.
-- A snapshot of the state taken just before is pushed on `undo`.
local function click_card(index, undo)
  local card = S.hand[index]
  local info = state.card(card)
  if info.cost > S.energy then return fx.refuse(card, index) end
  local target
  if info.target == "Enemy" then
    target = step("choose target", choose_target, index)
    if not target then return end
  end
  undo[#undo + 1] = state.snapshot()
  step("play " .. info.name, play_card, index, target)
end

-- The player's choices, until End Turn. Z restores the last snapshot.
local function choose()
  local undo = {}
  while true do
    fx.ui.mode = "choose"
    frame()
    if game.key_pressed("Z") then
      if #undo > 0 then
        state.restore(table.remove(undo))
        fx.after_undo()
      end
    elseif clicked_end_turn() then
      fx.ui.mode = "busy"
      return
    elseif game.left_pressed() then
      local mx, my = game.mouse()
      local index = game.hand_card_at(mx, my, #S.hand)
      if index then click_card(index, undo) end
    end
  end
end

local function discard_hand()
  while #S.hand > 0 do
    local card = table.remove(S.hand)
    S.discard[#S.discard + 1] = card
    fx.to_discard(card)
    wait(0.06)
  end
end

local function player_turn()
  local p = S.player
  S.turn = S.turn + 1
  p.block = 0
  S.energy = S.max_energy
  fx.energy_pulse = 1
  fx.banner("Your Turn", 1.2)
  wait(0.6)
  step("draw " .. game.rules.hand_size, function()
    for _ = 1, game.rules.hand_size do E.draw() end
  end)
  step("choose", choose)
  p.weak, p.vulnerable = math.max(0, p.weak - 1), math.max(0, p.vulnerable - 1)
  step("discard hand", discard_hand)
end

-- ---- Enemy turn (SPEC.md section 3) ------------------------------------

local function act(enemy)
  local intent = enemy.intent
  local attack = intent.kind == "Attack" or intent.kind == "AttackDebuff"
  fx.lunge(enemy, attack and 0.45 or 0.4)
  wait(0.2)
  step(intent.kind, intents[intent.kind], enemy, intent.value, intent.hits)
end

local function enemy_turn()
  fx.banner("Enemy Turn", 1.2)
  for _, e in ipairs(S.enemies) do e.block = 0 end
  wait(0.9)
  for _, e in ipairs(S.enemies) do
    if e.hp > 0 then step(e.name .. " " .. e.slot .. " acts", act, e) end
  end
  for _, e in ipairs(state.living()) do
    e.weak, e.vulnerable = math.max(0, e.weak - 1), math.max(0, e.vulnerable - 1)
    e.turn = e.turn + 1
    state.roll_intent(e)
    fx.pop_intent(e)
  end
  wait(0.4)
end

-- ---- Combat (SPEC.md sections 1 and 5) ---------------------------------

local function intro()
  sched.animate(0.5, function(k) fx.fade = 1 - k end)
  local banner = 1.3
  fx.banner("Combat " .. S.combat, banner)
  wait(0.15)
  for i, e in ipairs(S.enemies) do
    if i > 1 then wait(0.2) end
    fx.drop_in(e)
  end
  wait(banner - 0.15 - 0.2 * (#S.enemies - 1))
end

local function end_screen(win)
  fx.ui = { mode = "busy" }
  fx.end_screen = { win = win, start = sched.clock }
  wait(1)
  step("wait for a click", function() repeat frame() until game.left_pressed() end)
  sched.animate(0.5, function(k) fx.fade = k end)
end

-- Returns true on victory.
local function combat()
  state.new_combat()
  fx.reset()
  step("intro", intro)
  -- The turns run as a child coroutine, dropped the moment the combat is
  -- over: whatever card or intent was resolving never resumes.
  sched.run_until(state.combat_over, function()
    while true do
      step("player turn " .. S.turn + 1, player_turn)
      step("enemy turn " .. S.turn, enemy_turn)
    end
  end)
  local win = S.player.hp > 0
  step(win and "victory" or "defeat", end_screen, win)
  return win
end

local function run()
  while true do
    state.new_run()
    repeat until not step("combat " .. S.combat + 1, combat)
  end
end

return { run = function() step("run", run) end }
