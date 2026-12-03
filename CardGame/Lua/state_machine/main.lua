-- Lua implementation "state_machine" of SPEC.md: a flat finite state machine.
-- One set of states (below), all the variables flat next to them, one
-- update(dt) that is a big if / elseif on the current state, and draw().
-- Waiting is a countdown in `timer`; what a card or an intent does is data
-- (cards.lua, intent_effects) read by the effect states.
-- See ../API.md for the `game` table. This folder belongs to this style only.
local CARD_EFFECTS = require("cards")
local M = {}

-- ===== States ===============================================================
-- "Instant" states do their work and leave on the same frame.
local NEW_RUN           = "NEW_RUN"           -- instant: new deck, full HP
local COMBAT_START      = "COMBAT_START"      -- instant: piles, enemies
local FADE_IN           = "FADE_IN"           -- black fades out
local COMBAT_BANNER     = "COMBAT_BANNER"     -- "Combat N", enemies drop in
local PLAYER_TURN_START = "PLAYER_TURN_START" -- instant: Block 0, Energy, banner
local PLAYER_BANNER     = "PLAYER_BANNER"     -- pause before drawing
local PLAYER_DRAW       = "PLAYER_DRAW"       -- draws the hand, one by one
local CHOOSE            = "CHOOSE"            -- waits for a card or End Turn
local CARD_CHOICE       = "CARD_CHOICE"       -- a card effect waits for a hand card (Fling)
local TARGETING         = "TARGETING"         -- a card waits for its enemy
local CARD_TO_CENTER    = "CARD_TO_CENTER"    -- the played card is shown
local CARD_EFFECTS_RUN  = "CARD_EFFECTS"      -- the card's effects, one by one
local DISCARD_HAND      = "DISCARD_HAND"      -- end of turn, rightmost first
local ENEMY_TURN_START  = "ENEMY_TURN_START"  -- instant: banner, enemy Block 0
local ENEMY_BANNER      = "ENEMY_BANNER"      -- pause before the first enemy
local ENEMY_LUNGE       = "ENEMY_LUNGE"       -- the acting enemy lunges
local ENEMY_EFFECTS     = "ENEMY_EFFECTS"     -- its intent, effect by effect
local ENEMY_TURN_END    = "ENEMY_TURN_END"    -- instant: statuses, next intents
local ENEMY_TURN_WAIT   = "ENEMY_TURN_WAIT"   -- pause before the player's turn
local COMBAT_OVER       = "COMBAT_OVER"       -- VICTORY / DEFEAT, waits for a click
local FADE_OUT          = "FADE_OUT"          -- black fades in

-- ===== Variables ============================================================
local RULES = game.rules
local CARD = {}              -- card catalog by id
for _, c in ipairs(game.cards) do CARD[c.id] = c end

local state, timer = NEW_RUN, 0
local rng_state = 0                  -- our own random generator (undo replays it)

-- run and combat
local combat, turn = 0, 0
local deck = {}                      -- card ids
local draw_pile, discard_pile = {}, {} -- card ids, top of the draw pile = last
local hand = {}                      -- { card, x, y, rot, scale, shake }
local enemies = {}                   -- one flat table of values per enemy

-- player
local hp, max_hp, display_hp = 0, RULES.start_hp, 0
local block, strength, weak, vulnerable = 0, 0, 0, 0
local energy, max_energy = 0, RULES.max_energy

-- choosing and playing
local hovered, selected, aimed = nil, nil, nil -- hand index, hand index, enemy index
local button_hovered = false
local played = nil                   -- card in the middle: { card, x, y, rot, scale }
local effects, effect_i = {}, 1      -- effect list being resolved, next index
local reaction_at = 1                -- where a reaction (thorns) goes in `effects`
local chosen_cost = 0                -- cost of the card picked in CARD_CHOICE
local effect_source, effect_target = 0, nil -- 0 = player, else enemy index; enemy index
local actor = 0                      -- enemy acting in the enemy turn
local draws_left = 0
local undo_stack = {}                -- snapshots taken before each card of the turn
local win, end_t = false, 0

-- feedback
local player_flash, player_shake, player_lunge = 0, 0, 0
local energy_pulse, draw_pulse, discard_pulse = 0, 0, 0
local screen_shake = 0
local floating = {}                  -- { x, y, text, r, g, b, size, age }
local flights = {}                   -- cards flying to the discard pile
local banner_text, banner_t, banner_life = nil, 0, 1
local fade = 1

-- ===== Helpers ==============================================================

local function set_state(s, t)
  state, timer = s, t or 0
end

-- 1..n, from a 64-bit LCG whose state can be saved and restored.
local function rand(n)
  rng_state = rng_state * 6364136223846793005 + 1442695040888963407
  return ((rng_state >> 33) % n) + 1
end

local function shuffle(list)
  for i = #list, 2, -1 do
    local j = rand(i)
    list[i], list[j] = list[j], list[i]
  end
end

local function copy(t)
  local c = {}
  for k, v in pairs(t) do c[k] = v end
  return c
end

local function float_text(x, y, text, r, g, b, size)
  floating[#floating + 1] = { x = x, y = y, text = text, r = r, g = g, b = b, size = size or 28, age = 0 }
end

local function show_banner(text, life)
  banner_text, banner_t, banner_life = text, 0, life
end

local function all_enemies_dead()
  for _, e in ipairs(enemies) do
    if not e.dead then return false end
  end
  return true
end

local function combat_over()
  return hp <= 0 or all_enemies_dead()
end

local function roll_intent(e)
  e.intent_kind, e.intent_value, e.intent_hits = game.next_intent(e.id, e.turn, rand(1000000000))
  e.intent_pop = 1
end

local function affordable(i)
  return CARD[hand[i].card].cost <= energy
end

local function any_affordable()
  for i = 1, #hand do
    if affordable(i) then return true end
  end
  return false
end

-- A card leaves the hand or the middle and flies to the discard pile.
local function send_to_discard(card, x, y, rot, scale)
  discard_pile[#discard_pile + 1] = card
  flights[#flights + 1] = { card = card, sx = x, sy = y, rot = rot, scale = scale, t = 0 }
end

local function draw_one()
  local px, py = game.draw_pile_pos.x, game.draw_pile_pos.y
  if #hand >= RULES.max_hand then
    float_text(640, 450, "Hand is full", 255, 210, 120, 26)
    return
  end
  if #draw_pile == 0 then
    if #discard_pile == 0 then return end
    draw_pile, discard_pile = discard_pile, {}
    shuffle(draw_pile)
    float_text(px, py - 80, "Shuffle!", 200, 220, 255, 26)
  end
  hand[#hand + 1] = { card = table.remove(draw_pile), x = px, y = py, rot = 0, scale = 0.4, shake = 0 }
  draw_pulse = 1
end

local function enemy_float(e, text, r, g, b)
  float_text(e.x, e.y - 70, text, r, g, b)
end

local function player_float(text, r, g, b)
  float_text(game.player_home.x, game.player_home.y - 100, text, r, g, b)
end

local function add_shake(lost)
  screen_shake = math.max(screen_shake, math.min(18, 3 + lost * 0.6))
end

local function hit_enemy(e, base)
  local dmg = game.damage(base, strength, weak > 0, e.vulnerable > 0)
  local absorbed = math.min(e.block, dmg)
  local lost = math.min(e.hp, dmg - absorbed)
  e.block, e.hp = e.block - absorbed, e.hp - lost
  e.flash, e.hit_shake = 1, 1
  enemy_float(e, lost > 0 and tostring(lost) or "Blocked", 255, 240, 200)
  add_shake(lost)
  player_lunge = 0.001
  if e.hp <= 0 then e.dead = true end
  if e.thorns > 0 then -- reaction: resolves right after the current effect
    table.insert(effects, reaction_at, { "thorns", e.thorns })
    reaction_at = reaction_at + 1
  end
end

-- Damage already computed: Block absorbs it, the rest is lost.
local function damage_player(dmg)
  local absorbed = math.min(block, dmg)
  local lost = math.min(hp, dmg - absorbed)
  block, hp = block - absorbed, hp - lost
  player_flash, player_shake = 1, 1
  player_float(lost > 0 and tostring(lost) or "Blocked", 255, 90, 80)
  add_shake(lost)
end

local function hit_player(e, base)
  damage_player(game.damage(base, e.strength, e.weak > 0, vulnerable > 0))
end

local function random_living_enemy()
  local living = {}
  for i, e in ipairs(enemies) do
    if not e.dead then living[#living + 1] = e end
  end
  if #living == 0 then return nil end
  return living[rand(#living)]
end

-- What an intent does (SPEC.md section 7), as an effect list.
local function intent_effects(e)
  local kind, value = e.intent_kind, e.intent_value
  if kind == "Attack" then
    local list = {}
    for _ = 1, math.max(1, e.intent_hits) do list[#list + 1] = { "hit_player", value } end
    return list
  elseif kind == "AttackDebuff" then
    return { { "hit_player", value }, { "weak_player", 1 } }
  elseif kind == "Defend" then
    return { { "enemy_block", value } }
  elseif kind == "Buff" then
    return { { "buff_all", value } }
  else
    return { { "shout" } }
  end
end

-- Effects aimed at the card's target: skipped once that enemy is dead.
local AIMED_AT_TARGET = { deal = true, deal_chosen = true, vulnerable = true, weak = true }

-- Resolves one effect of `effects`; returns its pause, or nil when skipped.
local function run_effect(fx)
  local op, n = fx[1], fx[2]
  local source = effect_source > 0 and enemies[effect_source] or nil
  local target = effect_target and enemies[effect_target] or nil
  if source and source.dead then return nil end
  if AIMED_AT_TARGET[op] and target.dead then return nil end

  if op == "deal" then
    hit_enemy(target, n)
    return 0.25
  elseif op == "deal_all" then
    for _, e in ipairs(enemies) do
      if not e.dead then hit_enemy(e, n) end
    end
    return 0.3
  elseif op == "deal_random" then
    local e = random_living_enemy()
    if not e then return nil end
    hit_enemy(e, n)
    return 0.2
  elseif op == "choose_discard" then
    chosen_cost = 0
    if #hand == 0 then return nil end
    set_state(CARD_CHOICE) -- the choice is a state; the effects resume after it
    return nil
  elseif op == "deal_chosen" then
    hit_enemy(target, n * chosen_cost)
    return 0.25
  elseif op == "thorns" then
    damage_player(n)
    player_float("Thorns", 120, 220, 110)
    return 0.2
  elseif op == "block" then
    block = block + n
    player_float("+" .. n .. " Block", 120, 180, 255)
    return 0.15
  elseif op == "vulnerable" or op == "weak" then
    target[op] = target[op] + n
    target.intent_pop = 1
    enemy_float(target, "+" .. n .. (op == "weak" and " Weak" or " Vulnerable"), 230, 160, 255)
    return 0.15
  elseif op == "strength" then
    strength = strength + n
    player_float("+" .. n .. " Strength", 255, 120, 100)
    return 0.15
  elseif op == "draw" then
    for _ = 1, n do draw_one() end
    return 0.12
  elseif op == "energy" then
    energy = energy + n
    energy_pulse = 1
    float_text(game.energy_pos.x, game.energy_pos.y - 60, "+" .. n .. " Energy", 255, 190, 80)
    return 0.15
  elseif op == "lose_hp" then
    hp = math.max(0, hp - n)
    player_flash = 1
    player_float("-" .. n, 255, 90, 80)
    return 0.2
  elseif op == "hit_player" then
    source.lunge_t = math.max(source.lunge_t, 0.001)
    hit_player(source, n)
    return 0.3
  elseif op == "weak_player" then
    weak = weak + n
    player_float("+" .. n .. " Weak", 200, 160, 255)
    return 0.15
  elseif op == "enemy_block" then
    source.block = source.block + n
    enemy_float(source, "+" .. n .. " Block", 120, 180, 255)
    return 0.25
  elseif op == "buff_all" then
    for _, e in ipairs(enemies) do
      if not e.dead then
        e.strength = e.strength + n
        e.intent_pop = 1
        enemy_float(e, "+" .. n .. " Strength", 255, 120, 100)
      end
    end
    return 0.3
  elseif op == "shout" then
    enemy_float(source, "Grrr...", 255, 210, 80)
    return 0.4
  end
  error("unknown effect " .. tostring(op))
end

-- Resolves effects while no pause is running and no effect changed the
-- state; true once the list is done.
local function step_effects()
  local running = state
  while timer <= 0 and state == running do
    if effect_i > #effects then return true end
    local fx = effects[effect_i]
    effect_i = effect_i + 1
    reaction_at = effect_i
    local pause = run_effect(fx)
    if pause then timer = pause end
  end
  return false
end

-- Undo (SPEC.md section 10): everything a card can change, and the random generator.
local function snapshot()
  local s = {
    hand = {}, draw_pile = copy(draw_pile), discard_pile = copy(discard_pile), enemies = {},
    energy = energy, hp = hp, block = block, strength = strength, weak = weak,
    vulnerable = vulnerable, rng_state = rng_state,
  }
  for i, c in ipairs(hand) do s.hand[i] = copy(c) end
  for i, e in ipairs(enemies) do s.enemies[i] = copy(e) end
  return s
end

local function restore(s)
  hand, draw_pile, discard_pile, enemies = s.hand, s.draw_pile, s.discard_pile, s.enemies
  energy, hp, block, strength = s.energy, s.hp, s.block, s.strength
  weak, vulnerable, rng_state = s.weak, s.vulnerable, s.rng_state
  for _, e in ipairs(enemies) do
    e.flash, e.hit_shake, e.lunge_t = 0, 0, 0
    e.death_t = e.dead and 1 or 0
  end
  flights = {}
  energy_pulse = 1
end

-- The player clicked hand card i (on enemy `target`, or none): it starts being played.
local function play_card(i, target)
  undo_stack[#undo_stack + 1] = snapshot()
  local c = table.remove(hand, i)
  local card = CARD[c.card]
  energy = energy - card.cost
  energy_pulse = 1
  played = { card = c.card, x = c.x, y = c.y, rot = c.rot, scale = c.scale }
  effects, effect_i = copy(CARD_EFFECTS[card.name]), 1 -- a copy: reactions get inserted
  effect_source, effect_target = 0, target
  selected, hovered = nil, nil
  set_state(CARD_TO_CENTER, 0.22)
end

local function enemy_under_mouse(mx, my)
  for i, e in ipairs(enemies) do
    if not e.dead and game.enemy_hit_test(mx, my, e.x, e.y) then return i end
  end
  return nil
end

local function mouse_on_button(mx, my)
  local b = game.end_turn_button
  return mx >= b.x and mx <= b.x + b.w and my >= b.y and my <= b.y + b.h
end

-- Next living enemy after `actor`, or the end of the enemy turn.
local function next_actor()
  for i = actor + 1, #enemies do
    if not enemies[i].dead then
      actor = i
      enemies[i].lunge_t = 0.001
      set_state(ENEMY_LUNGE, 0.2)
      return
    end
  end
  set_state(ENEMY_TURN_END)
end

local function end_combat()
  win = hp > 0
  end_t = 0
  played, selected, aimed, banner_text = nil, nil, nil, nil
  undo_stack = {}
  set_state(COMBAT_OVER)
end

-- ===== Animation (runs every frame, whatever the state) =====================

local function animate(dt)
  display_hp = game.damp(display_hp, hp, 4, dt)
  player_flash = math.max(0, player_flash - dt * 4)
  player_shake = math.max(0, player_shake - dt * 3)
  if player_lunge > 0 then
    player_lunge = player_lunge + dt / 0.35
    if player_lunge >= 1 then player_lunge = 0 end
  end
  energy_pulse = math.max(0, energy_pulse - dt * 4)
  draw_pulse = math.max(0, draw_pulse - dt * 4)
  discard_pulse = math.max(0, discard_pulse - dt * 4)
  screen_shake = math.max(0, screen_shake - dt * 40)
  banner_t = banner_t + dt

  for _, e in ipairs(enemies) do
    e.display_hp = game.damp(e.display_hp, e.hp, 4, dt)
    e.flash = math.max(0, e.flash - dt * 4)
    e.hit_shake = math.max(0, e.hit_shake - dt * 3)
    e.intent_pop = math.max(0, e.intent_pop - dt * 3)
    if e.lunge_t > 0 then
      e.lunge_t = e.lunge_t + dt / 0.45
      if e.lunge_t >= 1 then e.lunge_t = 0 end
    end
    if e.dropping and e.spawn_t < 1 then
      e.spawn_delay = e.spawn_delay - dt
      if e.spawn_delay <= 0 then e.spawn_t = math.min(1, e.spawn_t + dt / 0.15) end
    end
    if e.dead then e.death_t = math.min(1, e.death_t + dt / 0.7) end
  end

  for i, c in ipairs(hand) do
    local x, y, rot, scale
    if i == hovered or i == selected then
      x, y, rot, scale = game.raised_layout(i, #hand)
    else
      x, y, rot = game.hand_layout(i, #hand)
      scale = 1
    end
    c.x, c.y = game.damp(c.x, x, 14, dt), game.damp(c.y, y, 14, dt)
    c.rot, c.scale = game.damp(c.rot, rot, 14, dt), game.damp(c.scale, scale, 14, dt)
    c.shake = math.max(0, c.shake - dt * 2.5)
  end

  if played then
    played.x = game.damp(played.x, game.play_pos.x, 16, dt)
    played.y = game.damp(played.y, game.play_pos.y, 16, dt)
    played.rot = game.damp(played.rot, 0, 16, dt)
    played.scale = game.damp(played.scale, 1.35, 16, dt)
  end

  for i = #flights, 1, -1 do
    local f = flights[i]
    f.t = f.t + dt / 0.3
    if f.t >= 1 then
      table.remove(flights, i)
      discard_pulse = 1
    end
  end

  for i = #floating, 1, -1 do
    local f = floating[i]
    f.age = f.age + dt
    if f.age >= 1.1 then table.remove(floating, i) end
  end
end

-- ===== The state machine ====================================================

function M.init()
  rng_state = math.random(1, 1 << 40)
  hand, enemies, floating, flights, undo_stack = {}, {}, {}, {}, {}
  played, hovered, selected, aimed, banner_text = nil, nil, nil, nil, nil
  fade = 1
  set_state(NEW_RUN)
end

function M.update(dt)
  timer = timer - dt
  local mx, my = game.mouse()
  local click = game.left_pressed()
  hovered, aimed, button_hovered = nil, nil, false

  if state == NEW_RUN then
    hp, combat = max_hp, 0
    deck = {}
    for i = 1, RULES.deck_size do deck[i] = game.cards[rand(#game.cards)].id end
    set_state(COMBAT_START)

  elseif state == COMBAT_START then
    combat, turn = combat + 1, 0
    block, strength, weak, vulnerable = 0, 0, 0, 0
    energy, max_energy = 0, RULES.max_energy
    draw_pile, discard_pile, hand = copy(deck), {}, {}
    shuffle(draw_pile)
    enemies = {}
    local count = rand(2) + 1
    local homes = { game.enemy_homes(count) }
    for i = 1, count do
      local kind = game.enemies[rand(#game.enemies)]
      local mhp = kind.min_hp + rand(kind.max_hp - kind.min_hp + 1) - 1
      local e = {
        id = kind.id, name = kind.name, x = homes[2 * i - 1], y = homes[2 * i],
        hp = mhp, max_hp = mhp, display_hp = mhp, block = 0, strength = 0, weak = 0, vulnerable = 0,
        turn = 0, intent_pop = 0, flash = 0, hit_shake = 0, lunge_t = 0,
        thorns = kind.thorns, spawn_t = 0, spawn_delay = (i - 1) * 0.2, dropping = false, death_t = 0, dead = false,
      }
      roll_intent(e)
      enemies[i] = e
    end
    display_hp = hp
    undo_stack, floating, flights, played = {}, {}, {}, nil
    fade = 1
    set_state(FADE_IN, 0.5)

  elseif state == FADE_IN then
    fade = math.max(0, timer / 0.5)
    if timer <= 0 then
      show_banner("Combat " .. combat, 1.3)
      for _, e in ipairs(enemies) do e.dropping = true end
      set_state(COMBAT_BANNER, 1.3)
    end

  elseif state == COMBAT_BANNER then
    if timer <= 0 then set_state(PLAYER_TURN_START) end

  elseif state == PLAYER_TURN_START then
    turn = turn + 1
    block = 0
    energy = max_energy
    energy_pulse = 1
    undo_stack = {}
    show_banner("Your Turn", 1.0)
    set_state(PLAYER_BANNER, 0.6)

  elseif state == PLAYER_BANNER then
    if timer <= 0 then
      draws_left = RULES.hand_size
      set_state(PLAYER_DRAW)
    end

  elseif state == PLAYER_DRAW then
    if timer <= 0 then
      if draws_left == 0 then
        set_state(CHOOSE)
      else
        draw_one()
        draws_left = draws_left - 1
        timer = 0.12
      end
    end

  elseif state == CHOOSE then
    hovered = game.hand_card_at(mx, my, #hand)
    button_hovered = mouse_on_button(mx, my)
    if game.key_pressed("Z") and #undo_stack > 0 then
      restore(table.remove(undo_stack))
      hovered = nil
      player_float("Undo", 220, 220, 220)
    elseif game.key_pressed("E") or (click and button_hovered) then
      weak, vulnerable = math.max(0, weak - 1), math.max(0, vulnerable - 1)
      undo_stack = {}
      hovered = nil
      set_state(DISCARD_HAND)
    elseif click and hovered then
      local c = hand[hovered]
      if not affordable(hovered) then
        c.shake = 1
        float_text(c.x, c.y - 150, "Not enough energy", 255, 120, 110, 24)
      elseif CARD[c.card].target == "Enemy" then
        selected = hovered
        set_state(TARGETING)
      else
        play_card(hovered, nil)
      end
    end

  elseif state == TARGETING then
    aimed = enemy_under_mouse(mx, my)
    if click and aimed then
      play_card(selected, aimed)
    elseif click or game.right_pressed() or game.key_pressed("Escape") then
      selected = nil
      set_state(CHOOSE)
    end

  elseif state == CARD_TO_CENTER then
    if timer <= 0 then set_state(CARD_EFFECTS_RUN) end

  elseif state == CARD_EFFECTS_RUN then
    local done = step_effects()
    if combat_over() then
      end_combat()
    elseif done then
      send_to_discard(played.card, played.x, played.y, played.rot, played.scale)
      played = nil
      set_state(CHOOSE)
    end

  elseif state == CARD_CHOICE then -- no cancel: only a click on a hand card counts
    hovered = game.hand_card_at(mx, my, #hand)
    if click and hovered then
      local c = table.remove(hand, hovered)
      chosen_cost = CARD[c.card].cost
      send_to_discard(c.card, c.x, c.y, c.rot, c.scale)
      hovered = nil
      set_state(CARD_EFFECTS_RUN, 0.15)
    end

  elseif state == DISCARD_HAND then
    if timer <= 0 then
      if #hand == 0 then
        set_state(ENEMY_TURN_START)
      else
        local c = table.remove(hand)
        send_to_discard(c.card, c.x, c.y, c.rot, c.scale)
        timer = 0.06
      end
    end

  elseif state == ENEMY_TURN_START then
    show_banner("Enemy Turn", 1.0)
    for _, e in ipairs(enemies) do e.block = 0 end
    set_state(ENEMY_BANNER, 0.9)

  elseif state == ENEMY_BANNER then
    if timer <= 0 then
      actor = 0
      next_actor()
    end

  elseif state == ENEMY_LUNGE then
    if timer <= 0 then
      effects, effect_i = intent_effects(enemies[actor]), 1
      effect_source, effect_target = actor, nil
      set_state(ENEMY_EFFECTS)
    end

  elseif state == ENEMY_EFFECTS then
    local done = step_effects()
    if combat_over() then
      end_combat()
    elseif done then
      next_actor()
    end

  elseif state == ENEMY_TURN_END then
    for _, e in ipairs(enemies) do
      if not e.dead then
        e.weak, e.vulnerable = math.max(0, e.weak - 1), math.max(0, e.vulnerable - 1)
        e.turn = e.turn + 1
        roll_intent(e)
      end
    end
    set_state(ENEMY_TURN_WAIT, 0.4)

  elseif state == ENEMY_TURN_WAIT then
    if timer <= 0 then set_state(PLAYER_TURN_START) end

  elseif state == COMBAT_OVER then
    end_t = end_t + dt
    if end_t >= 1 and click then set_state(FADE_OUT, 0.5) end

  elseif state == FADE_OUT then
    end_t = end_t + dt
    fade = 1 - math.max(0, timer / 0.5)
    if timer <= 0 then set_state(win and COMBAT_START or NEW_RUN) end
  end

  animate(dt)
end

-- ===== Drawing ==============================================================

local function debug_text()
  local s = "state " .. state
  if state == PLAYER_DRAW then
    s = s .. string.format("   %d to draw", draws_left)
  elseif state == CHOOSE then
    s = s .. string.format("   undo %d", #undo_stack)
  elseif state == TARGETING then
    s = s .. "   card " .. CARD[hand[selected].card].name .. (aimed and ("  ->  enemy " .. aimed) or "")
  elseif state == CARD_EFFECTS_RUN or state == ENEMY_EFFECTS then
    local who = effect_source > 0 and enemies[effect_source].name or CARD[played.card].name
    local fx = effects[effect_i - 1]
    s = s .. string.format("   %s  effect %d/%d %s", who, effect_i - 1, #effects, fx and fx[1] or "")
  elseif state == CARD_CHOICE then
    s = s .. "   " .. CARD[played.card].name .. " waits for a card to discard"
  elseif state == ENEMY_LUNGE then
    s = s .. "   enemy " .. actor .. " " .. enemies[actor].name
  end
  if timer > 0 then s = s .. string.format("   timer %.2f", timer) end
  return s
end

local function draw_hand_card(i)
  local c = hand[i]
  local glow = (state == CHOOSE and affordable(i)) or state == CARD_CHOICE or i == selected
  game.draw_card(c.card, c.x, c.y, c.rot, c.scale, c.shake, 1, glow, energy)
end

function M.draw()
  game.begin_world(screen_shake)
  game.draw_background()
  game.draw_player(hp, max_hp, display_hp, block, strength, weak, vulnerable,
                   player_flash, player_shake, player_lunge)

  for i, e in ipairs(enemies) do
    local damage = 0
    if e.intent_kind == "Attack" or e.intent_kind == "AttackDebuff" then
      damage = game.damage(e.intent_value, e.strength, e.weak > 0, vulnerable > 0)
    end
    game.draw_enemy(e.id, {
      x = e.x, y = e.y, index = i, hp = e.hp, max_hp = e.max_hp, display_hp = e.display_hp,
      block = e.block, strength = e.strength, weak = e.weak, vulnerable = e.vulnerable,
      intent_kind = e.intent_kind, intent_value = e.intent_value, intent_hits = e.intent_hits,
      intent_damage = damage, intent_pop = e.intent_pop,
      flash = e.flash, hit_shake = e.hit_shake, lunge_t = e.lunge_t, spawn_t = e.spawn_t,
      death_t = e.death_t, dead = e.dead, targeted = (i == aimed),
    })
  end

  game.draw_piles(#draw_pile, #discard_pile - #flights, draw_pulse, discard_pulse) -- flying cards land later
  game.draw_energy(energy, max_energy, energy_pulse)
  local choosing = state == CHOOSE
  game.draw_end_turn_button(choosing, choosing and button_hovered, choosing and not any_affordable())

  for i = 1, #hand do
    if i ~= hovered and i ~= selected then draw_hand_card(i) end
  end
  if hovered then draw_hand_card(hovered) end
  if selected then draw_hand_card(selected) end

  local dx, dy = game.discard_pile_pos.x, game.discard_pile_pos.y
  for _, f in ipairs(flights) do
    local t = game.ease_in_out(f.t)
    game.draw_card(f.card, game.lerp(f.sx, dx, t), game.lerp(f.sy, dy, t), game.lerp(f.rot, 0, t),
                   game.lerp(f.scale, 0.35, t), 0, 1, false, 99)
  end
  if played then
    game.draw_card(played.card, played.x, played.y, played.rot, played.scale, 0, 1, true, 99)
  end

  if state == TARGETING then
    local c = hand[selected]
    local mx, my = game.mouse()
    game.draw_targeting_arrow(c.x, c.y - game.card_h * c.scale / 2, mx, my, aimed ~= nil)
  end

  for _, f in ipairs(floating) do
    game.draw_floating_text(f.x, f.y - 45 * f.age, f.text, f.r, f.g, f.b, f.size, f.age, 1.1)
  end
  game.end_world()

  game.begin_screen()
  game.draw_top_info(combat, turn, #deck, state == TARGETING)
  game.draw_debug_line(debug_text())
  if state == CARD_CHOICE then game.draw_text("Choose a card to discard", 640, 470, 22, 230, 220, 230, 255) end
  if banner_text then game.draw_banner(banner_text, banner_t / banner_life) end
  if state == COMBAT_OVER or state == FADE_OUT then game.draw_end_screen(win, end_t) end
  game.draw_fade(fade)
  game.end_screen()
end

return M
