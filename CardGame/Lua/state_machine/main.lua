-- Lua implementation "state_machine" of SPEC.md: nothing yet.
-- See ../API.md for the `game` table. This folder belongs to this style only.
local M = {}

function M.init()
end

function M.update(dt)
end

function M.draw()
  game.begin_world(0)
  game.draw_background()
  game.end_world()
  game.begin_screen()
  game.draw_debug_line("state_machine: nothing yet")
  game.end_screen()
end

return M
