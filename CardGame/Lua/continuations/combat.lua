-- The run, combats and turns (SPEC.md sections 1, 2, 3, 5, 10), written in
-- continuation-passing style: every step takes "what comes next" as a
-- function, waiting is S.wait(seconds, next), and waiting for the player
-- registers a handler that is called once with the next input event.

local S = require("world")
local Rng = require("rng")
local Timer = require("timer").Timer
local flow = require("timer").flow
local A = require("actions")
local CARDS = require("cards")
local INTENTS = require("intents")

local C = {}
local rules = game.rules

-- ---- Input -----------------------------------------------------------------

-- handler(event) is called once, at the next frame with a click or a key.
local function on_input(handler)
  S.input_handler = handler
end

function C.update(dt)
  local ev = { left = game.left_pressed(), right = game.right_pressed(),
               e = game.key_pressed("E"), esc = game.key_pressed("Escape"), z = game.key_pressed("Z") }
  ev.x, ev.y = game.mouse()
  local handler = S.input_handler
  if handler and (ev.left or ev.right or ev.e or ev.esc or ev.z) then
    S.input_handler = nil
    handler(ev)
  end
  S.app:update(dt)
  S.timeline:update(dt)
  S.fx:update(dt)
end

local function over_end_turn(x, y)
  local b = game.end_turn_button
  local bx, by, bw, bh = b.x or b[1], b.y or b[2], b.w or b[3], b.h or b[4]
  return x >= bx and x <= bx + bw and y >= by and y <= by + bh
end

-- ---- Small sequences -----------------------------------------------------

-- Shows a banner for `duration`; done() (optional) when it is gone.
local function banner(text, duration, done)
  local b = { text = text, progress = 0 }
  S.banner = b
  S.timeline:tween(duration, function(k) b.progress = k end, function()
    if S.banner == b then S.banner = nil end
    if done then done() end
  end)
end

-- A card flies to the discard pile (it is counted there at once).
local function to_discard(card)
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

local function roll_intent(e)
  local kind, value, hits = game.next_intent(e.id, e.turn, S.rng:int(1, 1000000000))
  e.intent = { kind = kind, value = value or 0, hits = hits or 1 }
  e.intent_pop = 1
end

-- ---- Run and combat --------------------------------------------------------

function C.new_run()
  S.reset()
  S.rng = Rng.new(math.random(1, 1 << 30))
  S.deck = {}
  for i = 1, rules.deck_size do S.deck[i] = S.rng:int(1, #S.catalog) end
  S.player = { is_player = true, hp = rules.start_hp, max_hp = rules.start_hp, display_hp = rules.start_hp,
               block = 0, strength = 0, weak = 0, vulnerable = 0, flash = 0, hit_shake = 0, lunge_t = 0 }
  S.combat_no = 0
  C.start_combat()
end

function C.start_combat()
  S.timeline = Timer.new()
  S.over, S.result, S.banner, S.playing = false, nil, nil, nil
  S.combat_no = S.combat_no + 1
  S.turn, S.undo, S.ghosts = 0, {}, {}
  local p = S.player
  p.block, p.strength, p.weak, p.vulnerable = 0, 0, 0, 0
  S.max_energy, S.energy = rules.max_energy, rules.max_energy

  S.draw, S.hand, S.discard = {}, {}, {}
  for i, ci in ipairs(S.deck) do S.draw[i] = { ci = ci, x = 0, y = 0, rot = 0, scale = 1, shake = 0 } end
  S.rng:shuffle(S.draw)

  local count = S.rng:int(2, 3)
  local homes = { game.enemy_homes(count) }
  S.enemies = {}
  for i = 1, count do
    local kind = S.enemy_kinds[S.rng:int(1, #S.enemy_kinds)]
    local hp = S.rng:int(kind.min_hp, kind.max_hp)
    local e = { id = kind.id, name = kind.name, x = homes[2 * i - 1], y = homes[2 * i],
                hp = hp, max_hp = hp, display_hp = hp, block = 0, strength = 0, weak = 0, vulnerable = 0,
                turn = 0, flash = 0, hit_shake = 0, lunge_t = 0, spawn_t = 0, death_t = 0, intent_pop = 0 }
    roll_intent(e)
    S.enemies[i] = e
  end

  C.intro(C.next_turn)
end

-- Fade in, then the banner while the enemies drop in one after the other.
function C.intro(done)
  S.where = "intro: fading in"
  S.timeline:tween(0.5, function(k) S.vis.fade = 1 - k end, function()
    S.where = "intro: banner, enemies dropping in"
    flow.all({
      function(k) banner("Combat " .. S.combat_no, 1.3, k) end,
      function(k)
        flow.each(S.enemies, function(e, _, next)
          S.timeline:tween(0.15, function(t) e.spawn_t = t end, function() S.wait(0.05, next) end)
        end, k)
      end,
    }, done)
  end)
end

-- Turns alternate until check_end() kills the timeline.
function C.next_turn()
  C.player_turn(function()
    C.enemy_turn(C.next_turn) end)
end

-- Called after every HP change: ends the combat at once if it is over.
function S.check_end()
  if S.over then return true end
  if S.player.hp <= 0 then C.finish(false) return true end
  if #S.living() == 0 then C.finish(true) return true end
  return false
end

function C.finish(win)
  S.over = true
  S.timeline:kill() -- every continuation of this combat is dropped here
  on_input(nil)
  S.ui.choosing, S.ui.targeting, S.banner, S.undo = false, nil, nil, {}
  if S.playing then to_discard(S.playing) S.playing = nil end
  S.result = { win = win, t = 0 }
  S.where = (win and "victory" or "defeat") .. ": end screen"
  S.app:after(1.0, function()
    S.where = (win and "victory" or "defeat") .. ": waiting for a click"
    local function wait_click(ev)
      if not ev.left then return on_input(wait_click) end
      S.where = "fading out"
      S.app:tween(0.5, function(k) S.vis.fade = k end, function()
        if win then C.start_combat() else C.new_run() end
      end)
    end
    on_input(wait_click)
  end)
end

-- ---- Player turn -----------------------------------------------------------

function C.player_turn(done)
  S.turn = S.turn + 1
  S.where = "player turn " .. S.turn .. ": start"
  S.player.block = 0
  S.energy = S.max_energy
  S.vis.energy_pulse = 1
  S.undo = {}
  banner("Your Turn", 1.0)
  S.wait(0.6, function()
    S.where = "player turn " .. S.turn .. ": drawing"
    flow.times(rules.hand_size, function(_, again) A.draw(again) end, function()
      C.choose(function() C.end_player_turn(done) end)
    end)
  end)
end

-- Waits for one choice; `end_turn` is what follows the End Turn choice.
function C.choose(end_turn)
  S.where = "player turn " .. S.turn .. ": waiting for a choice"
  S.ui.choosing = true
  on_input(function(ev)
    S.ui.choosing = false
    local function again() C.choose(end_turn) end
    if ev.z then C.undo() return again() end
    if ev.e or (ev.left and over_end_turn(ev.x, ev.y)) then return end_turn() end
    local i = ev.left and game.hand_card_at(ev.x, ev.y, #S.hand)
    if not i then return again() end
    local card, info = S.hand[i], S.card_info(S.hand[i])
    if info.cost > S.energy then
      card.shake = 1
      S.float(card.x, card.y - 150, "Not enough energy", 255, 120, 120, 26)
      return again()
    end
    if info.target == "Enemy" then
      C.pick_target(i, function(enemy) C.play(i, enemy, again) end, again)
    else
      C.play(i, nil, again)
    end
  end)
end

-- Waits for an enemy: on_enemy(enemy), or on_cancel().
function C.pick_target(i, on_enemy, on_cancel)
  S.where = "player turn " .. S.turn .. ": waiting for a target"
  S.ui.targeting = i
  on_input(function(ev)
    S.ui.targeting = nil
    local enemy = ev.left and S.enemy_at(ev.x, ev.y)
    if enemy then return on_enemy(enemy) end
    if ev.left or ev.right or ev.esc then return on_cancel() end
    C.pick_target(i, on_enemy, on_cancel) -- E or Z: still aiming
  end)
end

function C.play(i, target, done)
  table.insert(S.undo, S.deep_copy({ player = S.player, enemies = S.enemies, hand = S.hand, draw = S.draw,
                                     discard = S.discard, energy = S.energy, rng = S.rng.state }))
  local card = table.remove(S.hand, i)
  local info = S.card_info(card)
  S.energy = S.energy - info.cost
  S.vis.energy_pulse = 1
  S.playing = card
  S.where = "playing " .. info.name .. ": to the middle"
  local x0, y0, r0, s0 = card.x, card.y, card.rot, card.scale
  local px, py = S.xy(game.play_pos)
  S.timeline:tween(0.22, function(k)
    local e = game.ease_out(k)
    card.x, card.y = game.lerp(x0, px, e), game.lerp(y0, py, e)
    card.rot, card.scale = game.lerp(r0, 0, e), game.lerp(s0, 1.4, e)
  end, function()
    S.where = "playing " .. info.name .. ": effects resolving"
    CARDS[info.name](S.player, target, function()
      S.playing = nil
      to_discard(card)
      done()
    end)
  end)
end

-- Section 10: back to just before the last card played this turn.
function C.undo()
  local snap = table.remove(S.undo)
  if not snap then return end
  S.player, S.enemies, S.hand, S.draw, S.discard = snap.player, snap.enemies, snap.hand, snap.draw, snap.discard
  S.energy, S.rng.state = snap.energy, snap.rng
  S.ghosts = {}
  S.vis.energy_pulse = 1
  S.float(640, 470, "Undo", 200, 220, 255)
end

function C.end_player_turn(done)
  S.where = "player turn " .. S.turn .. ": discarding the hand"
  S.undo = {}
  local p = S.player
  p.weak, p.vulnerable = math.max(0, p.weak - 1), math.max(0, p.vulnerable - 1)
  flow.times(#S.hand, function(_, again)
    to_discard(table.remove(S.hand))
    S.wait(0.06, again)
  end, done)
end

-- ---- Enemy turn ------------------------------------------------------------

function C.enemy_turn(done)
  S.where = "enemy turn: start"
  banner("Enemy Turn", 1.0)
  for _, e in ipairs(S.enemies) do e.block = 0 end
  S.wait(0.9, function()
    flow.each(S.enemies, C.enemy_acts, function()
      for _, e in ipairs(S.living()) do
        e.weak, e.vulnerable = math.max(0, e.weak - 1), math.max(0, e.vulnerable - 1)
        e.turn = e.turn + 1
        roll_intent(e)
      end
      S.where = "enemy turn: end"
      S.wait(0.4, done)
    end)
  end)
end

function C.enemy_acts(e, i, done)
  if e.dead then return done() end
  S.where = ("enemy turn: %s #%d lunges"):format(e.name, i)
  S.fx:tween(0.4, function(k) e.lunge_t = k end, function() e.lunge_t = 0 end)
  S.wait(0.2, function()
    S.where = ("enemy turn: %s #%d %s"):format(e.name, i, e.intent.kind)
    INTENTS[e.intent.kind](e, S.player, done)
  end)
end

return C
