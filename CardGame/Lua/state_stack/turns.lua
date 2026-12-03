-- The combat flow: Run > Combat > PlayerTurn / EnemyTurn > ... > EndScreen.
-- A parent pushes the children that make up its job (an agenda: the first
-- listed runs first); when the last child pops, the parent resumes.

local State = require("stack").State
local flow = require("flow")
local player = require("player")
local W = require("world")
local E = require("effects")
local intents = require("intents")
local View = require("view")
local S, fx = W.S, W.fx

local Wait, Action, Fade = flow.Wait, flow.Action, flow.Fade

local T = {}

-- ---- Intro: banner "Combat N" while the enemies drop in ----------------------

local Intro = State.extend("Intro", Wait)

function Intro:init() Wait.init(self, 1.3) end

function Intro:label() return "Intro" end

function Intro:enter()
  W.banner("Combat " .. S.combat, 1.3)
  for i, e in ipairs(S.enemies) do e.spawn_delay = 0.15 + 0.2 * (i - 1) end
end

-- ---- Player turn ------------------------------------------------------------

local PlayerTurn = State.extend("PlayerTurn")

function PlayerTurn:label() return "PlayerTurn " .. S.turn end

-- End of the player turn: statuses tick, then the hand is discarded card by card.
local EndPlayerTurn = State.extend("EndPlayerTurn")

function EndPlayerTurn:enter()
  W.tick_statuses(S.player)
  local seq = {}
  for i = 1, #S.hand do seq[i] = Action.new(E.discard_rightmost) end
  self:push_sequence(seq)
end

function PlayerTurn:enter()
  S.turn = S.turn + 1
  S.player.block = 0
  S.energy = S.max_energy
  fx.energy_pulse = 1
  W.banner("Your Turn", 1.0)
  local seq = { Wait.new(0.6) }
  for _ = 1, game.rules.hand_size do seq[#seq + 1] = Action.new(E.draw) end
  seq[#seq + 1] = player.Choice.new()
  seq[#seq + 1] = EndPlayerTurn.new()
  self:push_sequence(seq)
end

-- ---- Enemy turn -----------------------------------------------------------------

-- One enemy acts: lunge, then its intent, effect by effect.
local EnemyAct = State.extend("EnemyAct")

function EnemyAct:init(enemy) self.enemy = enemy end

function EnemyAct:label() return "EnemyAct " .. self.enemy.name end

function EnemyAct:enter()
  local e = self.enemy
  if e.dead then return self:pop() end
  W.lunge(e)
  local seq = { Wait.new(0.2, "Lunge") }
  for _, effect in ipairs(intents[e.intent.kind](e.intent)) do
    seq[#seq + 1] = Action.new(effect, { source = e })
  end
  self:push_sequence(seq)
end

local EnemyTurn = State.extend("EnemyTurn")

function EnemyTurn:enter()
  W.banner("Enemy Turn", 1.0)
  for _, e in ipairs(S.enemies) do e.block = 0 end
  local seq = { Wait.new(0.9) }
  for _, e in ipairs(S.enemies) do seq[#seq + 1] = EnemyAct.new(e) end
  seq[#seq + 1] = Action.new(E.enemies_end_turn)
  self:push_sequence(seq)
end

-- ---- End screen ----------------------------------------------------------------

local EndScreen = State.extend("EndScreen")

function EndScreen:init(outcome) self.outcome, self.t = outcome, 0 end

function EndScreen:label() return "EndScreen " .. self.outcome end

function EndScreen:update(dt)
  self.t = self.t + dt
  if self.t >= 1 and game.left_pressed() then self:push(Fade.new(0, 1, 0.5)) end
end

-- The fade out is over: the combat is over.
function EndScreen:resume() self:pop(self.outcome) end

function EndScreen:draw_screen() game.draw_end_screen(self.outcome == "victory", self.t) end

-- ---- Combat: alternates the turns until an effect ends it ---------------------

local Combat = State.extend("Combat")

function Combat:label() return "Combat " .. S.combat end

function Combat:enter()
  W.new_combat()
  self:push_all({ Fade.new(1, 0, 0.5), Intro.new() })
end

function Combat:resume(child, outcome)
  if child.name == "EndScreen" then
    self:pop(outcome)
  elseif child.name == "PlayerTurn" then
    self:push(EnemyTurn.new())
  else -- after the intro or an enemy turn
    self:push(PlayerTurn.new())
  end
end

-- Called by the Action that ended the combat, once the stack is unwound to here.
function Combat:finish(outcome) self:push(EndScreen.new(outcome)) end

function Combat:draw_world() View.draw_world(self.stack:top()) end
function Combat:draw_screen() View.draw_screen(self.stack:top()) end

-- ---- Run: one combat after another; a defeat starts a new run -----------------

local Run = State.extend("Run")
T.Run = Run

function Run:enter()
  W.new_run()
  self:push(Combat.new())
end

function Run:resume(_, outcome)
  if outcome == "defeat" then W.new_run() end
  self:push(Combat.new())
end

return T
