-- Lua implementation "state_stack" of SPEC.md: a pushdown automaton.
-- Every phase of the combat (turn, choice, targeting, card, effect, wait)
-- is a state object on a stack; only the top one runs. See stack.lua.
--   stack.lua    the stack and the State base class
--   turns.lua    Run, Combat, Intro, PlayerTurn, EnemyTurn, EnemyAct, EndScreen
--   player.lua   Choice (with undo), Targeting, PlayCard; choose.lua ChooseDiscard
--   flow.lua     Wait, Action (one effect), Fade
--   effects.lua  the effect vocabulary; cards.lua and intents.lua use it
--   world.lua    model, rules and feedback; view.lua animates and draws it

local Stack = require("stack")
local W = require("world")
local View = require("view")
local Run = require("turns").Run

local M = {}
local stack

function M.init()
  W.reset_fx()
  stack = Stack.new()
  stack:push(Run.new())
  stack:settle()
end

function M.update(dt)
  View.animate(dt, stack:top())
  stack:update(dt)
end

function M.draw()
  game.begin_world(W.fx.shake)
  stack:draw("draw_world")
  game.end_world()
  game.begin_screen()
  game.draw_debug_line(stack:describe())
  stack:draw("draw_screen")
  game.end_screen()
end

return M
