-- Lua implementation "coroutine" of SPEC.md: the combat flow is one
-- coroutine (flow.lua), written as straight-line code that waits by
-- yielding; sched.lua resumes it once per frame.
--   sched.lua    the coroutine runtime (wait, animate, go, run_until, labels)
--   state.lua    the game state as plain data, its dice, snapshots for undo
--   fx.lua       visuals: per-frame animation and all the drawing
--   effects.lua  effect helpers that yield their pause (deal, block, draw...)
--   cards.lua    what each card does;  intents.lua  what each intent does
--   flow.lua     run, combat, turns, choices, end screen
local sched = require("sched")
local fx = require("fx")
local flow = require("flow")

local M = {}

function M.init()
  fx.fade = 1
  fx.reset()
  sched.start(flow.run)
end

function M.update(dt)
  sched.tick(dt)
  fx.update(dt)
end

function M.draw()
  fx.draw("coroutine: " .. sched.where())
end

return M
