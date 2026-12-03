-- A tiny timer / tween scheduler in the spirit of hump.timer, plus three
-- helpers to sequence continuations. Everything that happens "later" in
-- this style is a callback handed to after() or tween().

local Timer = {}
Timer.__index = Timer

function Timer.new()
  return setmetatable({ items = {}, dead = false }, Timer)
end

-- Calls fn() after `delay` seconds.
function Timer:after(delay, fn)
  if self.dead then return end
  table.insert(self.items, { t = 0, d = delay, done = fn })
end

-- Calls step(k) every frame, k going from 0 to 1 over `duration`, then done().
function Timer:tween(duration, step, done)
  if self.dead then return end
  step(0)
  table.insert(self.items, { t = 0, d = duration, step = step, done = done })
end

-- Drops every pending callback; later after() / tween() calls are ignored.
function Timer:kill()
  self.dead = true
  self.items = {}
end

function Timer:count()
  return #self.items
end

function Timer:update(dt)
  if self.dead then return end
  local running = self.items
  self.items = {} -- callbacks scheduled during this update land here
  local keep = {}
  for _, it in ipairs(running) do
    it.t = it.t + dt
    local k = it.d > 0 and math.min(it.t / it.d, 1) or 1
    if it.step then it.step(k) end
    if k >= 1 then
      if it.done then it.done() end
    else
      keep[#keep + 1] = it
    end
    if self.dead then return end -- a callback killed this timer
  end
  for _, it in ipairs(self.items) do keep[#keep + 1] = it end
  self.items = keep
end

-- ---- Sequencing continuations -------------------------------------------

local flow = {}

-- body(i, again) for i = 1..n, each one started when the previous calls again().
function flow.times(n, body, done)
  local i = 0
  local function again()
    i = i + 1
    if i > n then return done() end
    body(i, again)
  end
  again()
end

-- body(item, i, again) for each item of list, in order.
function flow.each(list, body, done)
  flow.times(#list, function(i, again) body(list[i], i, again) end, done)
end

-- Starts every task(k) at once; done() when all of them have called k().
function flow.all(tasks, done)
  local left = #tasks
  if left == 0 then return done() end
  for _, task in ipairs(tasks) do
    task(function()
      left = left - 1
      if left == 0 then done() end
    end)
  end
end

return { Timer = Timer, flow = flow }
