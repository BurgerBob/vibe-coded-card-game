-- The pushdown automaton: a stack of state objects. Only the top state is
-- updated. A state is entered lazily, the first time it reaches the top,
-- so pushing several states at once lays out an agenda (the last pushed
-- runs first). Popping a state resumes the one below with the popped state
-- and an optional result, like a function returning to its caller.

local Stack = {}
Stack.__index = Stack

-- ---- Base class of every state ---------------------------------------------

local State = {}
State.__index = State
State.name = "State"

-- Defines a state class: `local Wait = State.extend("Wait")`, then
-- `Wait.new(...)` calls `Wait:init(...)`.
function State.extend(name, base)
  base = base or State
  local class = setmetatable({ name = name }, base)
  class.__index = class
  class.new = function(...)
    local s = setmetatable({}, class)
    s:init(...)
    return s
  end
  return class
end

function State:init() end
function State:enter() end            -- reached the top for the first time
function State:exit() end             -- removed from the stack (popped or unwound)
function State:update(dt) end         -- only while on top
function State:resume(child, result)  -- the state above popped: by default,
  self:pop()                          -- the children were the whole job
end
function State:draw_world() end       -- every state, bottom to top
function State:draw_screen() end
function State:label() return self.name end

-- Shortcuts so a state reads `self:push(Wait.new(0.2))`.
function State:push(s) self.stack:push(s) end
function State:push_all(list) self.stack:push_all(list) end
function State:pop(result) self.stack:pop(result) end
function State:replace(s) self.stack:replace(s) end
-- Pushes the children that make up this state's job; with none, it is done.
function State:push_sequence(list)
  if #list == 0 then self:pop() else self.stack:push_all(list) end
end

Stack.State = State

-- ---- Stack ------------------------------------------------------------------

function Stack.new()
  return setmetatable({ items = {} }, Stack)
end

function Stack:top() return self.items[#self.items] end

function Stack:push(s)
  s.stack = self
  self.items[#self.items + 1] = s
end

-- Pushes a sequence so that list[1] runs first, then list[2]...
function Stack:push_all(list)
  for i = #list, 1, -1 do self:push(list[i]) end
end

local function remove_top(self)
  local s = table.remove(self.items)
  if s.entered then s:exit() end
  return s
end

function Stack:pop(result)
  local s = remove_top(self)
  local below = self:top()
  if below and below.entered then below:resume(s, result) end
end

function Stack:replace(s)
  remove_top(self)
  self:push(s)
end

-- Drops every state above the first one named `name` (without resuming
-- anything) and returns that state.
function Stack:unwind_to(name)
  while self:top().name ~= name do remove_top(self) end
  return self:top()
end

-- Enters the top state until the top is a state already entered.
function Stack:settle()
  local top = self:top()
  while top and not top.entered do
    top.entered = true
    top:enter()
    top = self:top()
  end
end

function Stack:update(dt)
  self:settle()
  local top = self:top()
  if top then top:update(dt) end
  self:settle()
end

function Stack:draw(pass)
  for _, s in ipairs(self.items) do
    if s.entered then s[pass](s) end
  end
end

-- "Run > Combat 1 > PlayerTurn 2 > Choice  (+1 queued)"
function Stack:describe()
  local names, queued = {}, 0
  for _, s in ipairs(self.items) do
    if s.entered then names[#names + 1] = s:label() else queued = queued + 1 end
  end
  local text = table.concat(names, " > ")
  if queued > 0 then text = text .. "   (+" .. queued .. " queued)" end
  return text
end

return Stack
