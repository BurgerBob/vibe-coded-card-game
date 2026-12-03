-- Lua implementation "continuations" of SPEC.md: timers and callbacks.
-- Sequencing is done by passing "what comes next" as a function:
--   timer.lua   the timer / tween scheduler and flow helpers (times, each, all)
--   world.lua   the run's state and small helpers
--   actions.lua effects, each taking a `done` continuation
--   cards.lua   what the cards do;  intents.lua  what the enemy intents do
--   combat.lua  run, combats, turns, input handlers, undo
--   view.lua    per-frame smoothing and drawing
local C = require("combat")
local V = require("view")

local M = {}

function M.init() C.new_run() end

function M.update(dt)
  C.update(dt)
  V.update(dt)
end

function M.draw() V.draw() end

return M
