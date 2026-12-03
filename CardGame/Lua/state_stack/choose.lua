-- ChooseDiscard: a choice in the middle of a card (Fling, SPEC section 11).
-- Pushed by the card like any effect; it waits for a click on a hand card
-- (no cancel), discards it, records it in ctx.chosen, then waits a moment.

local State = require("stack").State
local flow = require("flow")
local W = require("world")
local S = W.S

local ChooseDiscard = State.extend("ChooseDiscard")
ChooseDiscard.choosing_card = true -- the view raises and lights every hand card

function ChooseDiscard:init(ctx) self.ctx = ctx end

function ChooseDiscard:enter()
  if #S.hand == 0 then return self:pop() end -- nothing to choose
end

function ChooseDiscard:update()
  if not game.left_pressed() then return end
  local mx, my = game.mouse()
  local i = game.hand_card_at(mx, my, #S.hand)
  if not i then return end
  local item = table.remove(S.hand, i)
  self.ctx.chosen = W.card_by_id[item.id]
  W.discard(item)
  self:replace(flow.Wait.new(0.15, "Discarded " .. self.ctx.chosen.name))
end

function ChooseDiscard:draw_screen()
  game.draw_text("Choose a card to discard", 640, 470, 22, 230, 220, 230, 255)
end

return ChooseDiscard
