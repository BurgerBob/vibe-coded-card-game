-- The player's choices: Choice (awaiting a card or End Turn), Targeting (a
-- card waiting for its enemy) and PlayCard (a card resolving its effects).

local State = require("stack").State
local flow = require("flow")
local W = require("world")
local cards = require("cards")
local S = W.S

local P = {}

local function over_end_turn(mx, my)
  local b = game.end_turn_button
  return mx >= b.x and mx <= b.x + b.w and my >= b.y and my <= b.y + b.h
end
P.over_end_turn = over_end_turn

local function enemy_under_mouse()
  local mx, my = game.mouse()
  for _, e in ipairs(W.living_enemies()) do
    if game.enemy_hit_test(mx, my, e.x, e.y) then return e end
  end
  return nil
end

-- ---- PlayCard: pays, shows the card, then one Action per effect -------------

local PlayCard = State.extend("PlayCard")

function PlayCard:init(index, target)
  self.index, self.target = index, target
end

function PlayCard:label() return "PlayCard " .. self.card.name end

function PlayCard:enter()
  local item = table.remove(S.hand, self.index)
  self.card = W.card_by_id[item.id]
  S.energy = S.energy - self.card.cost
  W.fx.energy_pulse = 1
  S.playing = item
  local ctx = { target = self.target } -- shared by the card's steps (Fling's chosen card)
  local seq = { flow.Wait.new(0.22, "Show card") }
  for _, effect in ipairs(cards[self.card.name]) do
    seq[#seq + 1] = effect.state and effect.state(ctx) or flow.Action.new(effect, ctx)
  end
  self:push_sequence(seq)
end

-- Resolved, or dropped by the end of the combat: the card flies to the discard pile.
function PlayCard:exit()
  if S.playing then
    W.discard(S.playing)
    S.playing = nil
  end
end

-- ---- Targeting: pops with { index, target } or nothing (cancelled) -------------

local Targeting = State.extend("Targeting")

function Targeting:init(index) self.selected = index end

function Targeting:update()
  self.hover_enemy = enemy_under_mouse()
  if game.right_pressed() or game.key_pressed("Escape") then
    self:pop()
  elseif game.left_pressed() then
    if self.hover_enemy then
      self:pop({ index = self.selected, target = self.hover_enemy })
    else
      self:pop()
    end
  end
end

function Targeting:draw_world()
  local x, y, _, scale = game.raised_layout(self.selected, #S.hand)
  local mx, my = game.mouse()
  game.draw_targeting_arrow(x, y - game.card_h * scale / 2, mx, my, self.hover_enemy ~= nil)
end

-- ---- Choice: the heart of the player turn --------------------------------------
-- It owns the undo history of the turn: one snapshot per card played. The
-- history dies with the state, so nothing is undone across an end of turn.

local Choice = State.extend("Choice")
P.Choice = Choice
Choice.awaiting_choice = true

function Choice:init() self.history = {} end

function Choice:label() return "Choice (" .. #self.history .. " to undo)" end

function Choice:update()
  if game.key_pressed("Z") then return self:undo() end
  if game.key_pressed("E") then return self:pop() end
  if not game.left_pressed() then return end
  local mx, my = game.mouse()
  local i = game.hand_card_at(mx, my, #S.hand)
  if i then
    local item = S.hand[i]
    local card = W.card_by_id[item.id]
    if card.cost > S.energy then
      item.shake = 1
      local x, y, _, scale = game.raised_layout(i, #S.hand)
      W.float(x, y - game.card_h * scale / 2 - 24, "Not enough energy", 255, 120, 100, 24)
    elseif card.target == "Enemy" then
      self:push(Targeting.new(i))
    else
      self:play(i, nil)
    end
  elseif over_end_turn(mx, my) then
    self:pop()
  end
end

-- Targeting returns its choice; PlayCard returns nothing: the choice goes on.
function Choice:resume(_, result)
  if result then self:play(result.index, result.target) end
end

function Choice:play(index, target)
  self.history[#self.history + 1] = W.snapshot()
  self:push(PlayCard.new(index, target))
end

function Choice:undo()
  local snap = table.remove(self.history)
  if not snap then return end
  W.restore(snap)
  W.float(640, 440, "Undo", 200, 220, 255, 26)
end

return P
