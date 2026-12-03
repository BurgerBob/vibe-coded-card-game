-- Lua implementation "closure_queue" of SPEC.md: a queue of closures.
-- Everything the combat does is an action in one queue (queue.lua), run in
-- order, one or more per frame. Phases push the actions that follow them
-- (combat.lua); cards and intents are lists of effect actions (cards.lua,
-- intents.lua, effects.lua). view.lua animates and draws what they set.
-- See ../API.md for the `game` table.
local W = require("world")
local Queue = require("queue")
local combat = require("combat")
local view = require("view")

local M = {}

function M.init()
  W.reset_visuals()
  W.Q = Queue.new(combat.check_end)
  combat.new_run()
end

function M.update(dt)
  W.V.mode, W.V.selected = nil, nil -- set again by the action waiting for the player, if any
  W.Q:update(dt)
  view.animate(dt)
end

function M.draw()
  view.draw()
end

return M
