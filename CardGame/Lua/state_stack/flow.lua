-- Generic leaf states: waiting, running one effect, fading the screen.

local State = require("stack").State
local W = require("world")

local F = {}

-- Wait: does nothing for a while, then pops.
local Wait = State.extend("Wait")
F.Wait = Wait

function Wait:init(duration, label)
  self.left, self.text = duration, label
end

function Wait:label()
  return self.text or string.format("Wait %.2fs", math.max(0, self.left))
end

function Wait:update(dt)
  self.left = self.left - dt
  if self.left <= 0 then self:pop() end
end

-- Action: runs one effect (effects.lua) when it reaches the top, then waits
-- the pause it returned. Skipped effects pop at once. If the effect ended
-- the combat, everything above the combat is dropped (SPEC section 5).
local Action = State.extend("Action", Wait)
F.Action = Action

function Action:init(effect, ctx)
  self.effect, self.ctx = effect, ctx or {}
end

function Action:label() return self.effect.label end

function Action:enter()
  local source = self.ctx.source
  local pause = not (source and source.dead) and self.effect.run(self.ctx) or nil
  local outcome = W.outcome()
  if outcome then
    self.stack:unwind_to("Combat"):finish(outcome)
  elseif not pause then
    self:pop()
  else
    self.left = pause
  end
end

-- Fade: black overlay from one alpha to another, then pops.
local Fade = State.extend("Fade")
F.Fade = Fade

function Fade:init(from, to, duration)
  self.from, self.to, self.duration, self.t = from, to, duration, 0
end

function Fade:label() return self.to > self.from and "FadeOut" or "FadeIn" end

function Fade:update(dt)
  self.t = self.t + dt
  if self.t >= self.duration then self:pop() end
end

function Fade:draw_screen()
  game.draw_fade(game.lerp(self.from, self.to, math.min(1, self.t / self.duration)))
end

return F
