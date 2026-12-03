-- The action queue: the whole combat is a list of closures run in order.
--
-- An action is a table { label = "what it does", run = function(dt) -> done }.
-- The head of the queue is called every frame until it returns true, then
-- it is removed and the next one starts in the same frame (with dt = 0), so
-- instant actions chain without losing frames.
--
-- While an action runs, `queue:next(action)` inserts right after it, in call
-- order: a card pushes its effects that way, so they run before anything
-- that was already waiting. `queue:push(action)` appends at the back.

local Queue = {}
Queue.__index = Queue

-- after_each: called after every action step (the combat checks there whether
-- it is over, and may clear the queue).
function Queue.new(after_each)
  return setmetatable({ items = {}, cursor = 1, after_each = after_each }, Queue)
end

function Queue:push(action)
  table.insert(self.items, action)
end

function Queue:next(action)
  table.insert(self.items, self.cursor, action)
  self.cursor = self.cursor + 1
end

function Queue:clear()
  self.items = {}
  self.cursor = 1
end

function Queue:update(dt)
  for _ = 1, 10000 do
    local action = self.items[1]
    if not action then return end
    self.cursor = 2
    local done = action.run(dt)
    self.cursor = 1
    if done and self.items[1] == action then table.remove(self.items, 1) end
    if self.after_each then self.after_each() end
    if not done then return end
    dt = 0
  end
  error("action queue: endless chain of instant actions")
end

-- Labels of the first `n` actions, for the debug line.
function Queue:labels(n)
  local out = {}
  for i = 1, math.min(n, #self.items) do out[i] = self.items[i].label end
  return out, #self.items
end

-- ---- Action constructors -----------------------------------------------
-- Each call makes a fresh action (its closure holds its own progress).

local A = {}

function A.new(label, run)
  return { label = label, run = run }
end

-- Runs f once, done at once.
function A.once(label, f)
  return A.new(label, function() f(); return true end)
end

-- Waits t seconds.
function A.wait(t, label)
  local left = t
  return A.new(label or ("wait %.2f s"):format(t), function(dt)
    left = left - dt
    return left <= 0
  end)
end

-- Calls f(k), k going from 0 to 1 over t seconds.
function A.tween(label, t, f)
  local elapsed = 0
  return A.new(label, function(dt)
    elapsed = math.min(elapsed + dt, t)
    f(elapsed / t)
    return elapsed >= t
  end)
end

-- Done when pred() is true.
function A.wait_until(label, pred)
  return A.new(label, function() return pred() end)
end

-- One game effect: runs f once, then pauses so the player can follow.
-- If f returns false the effect was skipped: no pause.
function A.step(label, pause, f)
  local left
  return A.new(label, function(dt)
    if left == nil then
      if f() == false then return true end
      left = pause
      return false
    end
    left = left - dt
    return left <= 0
  end)
end

-- Waits for the player: poll(fresh) every frame until it returns true.
-- fresh is true on the first frame, when the input that started this action
-- (a click) must not be read a second time.
function A.await(label, poll)
  local started = false
  return A.new(label, function()
    local fresh = not started
    started = true
    return poll(fresh)
  end)
end

Queue.actions = A
return Queue
