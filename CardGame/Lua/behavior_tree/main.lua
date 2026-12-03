-- Lua implementation "behavior_tree" of SPEC.md.
--
-- The whole combat is one behavior tree (flow.lua), ticked once per frame
-- against a blackboard. Cards (cards.lua) and enemy intents (intents.lua)
-- are trees too, written as data and plugged in by subtree nodes.
--   bt.lua       the node library and the runner
--   world.lua    game state (bb.S) and rules, called by the leaves
--   effects.lua  effect nodes cards and intents are made of
--   view.lua     animation and drawing
-- See ../API.md for the `game` table.
local bt = require("bt")
local W = require("world")
local V = require("view")
local root = require("flow")

local M = {}

-- The blackboard: S = game state (undo snapshots copy it), view = feedback,
-- ui = what the running leaves show this frame, input = this frame's input,
-- plus the working keys of the tree (pick, target, actor, turn_over).
local bb, runner

function M.init()
  bb = { S = W.new_run(math.random(1, 1 << 31)), view = V.new(), undo = {}, reactions = {}, ui = {}, dt = 0 }
  runner = bt.runner(root)
end

function M.update(dt)
  local x, y = game.mouse()
  bb.input = { x = x, y = y, left = game.left_pressed(), right = game.right_pressed(),
               E = game.key_pressed("E"), Escape = game.key_pressed("Escape"), Z = game.key_pressed("Z") }
  bb.dt, bb.ui = dt, {}
  runner:update(bb)
  V.update(bb, dt)
end

function M.draw()
  V.draw(bb, runner.where)
end

return M
