-- A small behavior tree library.
--
-- A tree is plain data: nested tables built with the constructors below.
-- A Runner ticks it once per frame against a blackboard `bb`. Every node
-- returns RUNNING, SUCCESS or FAILURE. The trees hold no runtime state: the
-- runner keeps it in `mem`, keyed by node, so one definition (a card, an
-- intent) can be ticked many times. A node's memory is dropped when it
-- finishes, and `reset` drops a whole subtree when a parent aborts it.
--
-- Composites take their children in the array part of their table and
-- options in the hash part: bt.seq{ name = "Turn", child1, child2 }.
-- `name` (a string, or a function of bb) shows in the running path.
local bt = {}

local RUNNING, SUCCESS, FAILURE = "running", "success", "failure"
bt.RUNNING, bt.SUCCESS, bt.FAILURE = RUNNING, SUCCESS, FAILURE

local kinds = {}

-- ---- Runner ------------------------------------------------------------

local Runner = {}
Runner.__index = Runner

function bt.runner(root)
  return setmetatable({ root = root, mem = {}, path = {}, where = nil }, Runner)
end

-- Ticks the whole tree once. Afterwards `where` is the path of named nodes
-- down to the first leaf still running (for the debug line).
function Runner:update(bb)
  self.where = nil
  return self:tick(self.root, bb)
end

function Runner:tick(node, bb)
  local m = self.mem[node]
  if not m then
    m = {}
    self.mem[node] = m
  end
  local name = node.name
  if name then
    self.path[#self.path + 1] = type(name) == "function" and name(bb) or name
  end
  local status = kinds[node.kind](self, node, bb, m)
  if status == RUNNING and node.leaf and not self.where then
    self.where = table.concat(self.path, " > ")
  end
  if name then self.path[#self.path] = nil end
  if status ~= RUNNING then self.mem[node] = nil end
  return status
end

-- Aborts a subtree: forgets the memory of the node and all its descendants.
function Runner:reset(node)
  local m = self.mem[node]
  self.mem[node] = nil
  for _, child in ipairs(node) do self:reset(child) end
  if node.child then self:reset(node.child) end
  if m and m.tree then self:reset(m.tree) end
end

-- A number, or a function of the blackboard.
local function value(x, bb)
  if type(x) == "function" then return x(bb) end
  return x
end
bt.value = value

local function make(kind, def)
  def.kind = kind
  return def
end

-- ---- Composites ----------------------------------------------------------

-- Sequence: children in order; fails as soon as one fails.
function bt.seq(def) return make("seq", def) end
kinds.seq = function(r, node, bb, m)
  local i = m.i or 1
  while i <= #node do
    local status = r:tick(node[i], bb)
    if status == RUNNING then m.i = i return RUNNING end
    if status == FAILURE then return FAILURE end
    i = i + 1
  end
  return SUCCESS
end

-- Selector: children in order; succeeds as soon as one succeeds.
function bt.sel(def) return make("sel", def) end
kinds.sel = function(r, node, bb, m)
  local i = m.i or 1
  while i <= #node do
    local status = r:tick(node[i], bb)
    if status == RUNNING then m.i = i return RUNNING end
    if status == SUCCESS then return SUCCESS end
    i = i + 1
  end
  return FAILURE
end

-- Reactive selector: re-evaluates its children from the first one on every
-- tick; a higher priority child that stops failing aborts the running one.
function bt.reactive(def) return make("reactive", def) end
kinds.reactive = function(r, node, bb, m)
  for i = 1, #node do
    local status = r:tick(node[i], bb)
    if status ~= FAILURE then
      if m.running and m.running ~= i then r:reset(node[m.running]) end
      m.running = status == RUNNING and i or nil
      return status
    end
  end
  return FAILURE
end

-- Parallel: ticks all children; succeeds when all have, fails if one fails.
function bt.parallel(def) return make("parallel", def) end
kinds.parallel = function(r, node, bb, m)
  m.done = m.done or {}
  local all = true
  for i = 1, #node do
    if not m.done[i] then
      local status = r:tick(node[i], bb)
      if status == FAILURE then
        for j = 1, #node do r:reset(node[j]) end
        return FAILURE
      end
      if status == SUCCESS then m.done[i] = true else all = false end
    end
  end
  return all and SUCCESS or RUNNING
end

-- ---- Decorators ------------------------------------------------------------

-- Runs the child n times (n: number or function, read when entered).
function bt.times(n, child, name) return make("times", { n = n, child = child, name = name }) end
kinds.times = function(r, node, bb, m)
  m.n = m.n or value(node.n, bb)
  m.k = m.k or 0
  while m.k < m.n do
    local status = r:tick(node.child, bb)
    if status ~= SUCCESS then return status end
    m.k = m.k + 1
  end
  return SUCCESS
end

-- Runs the child again and again until `pred(bb)` holds (checked when
-- entered and after each run). A run that ends restarts at once, but at
-- most once per tick, so a child that never waits cannot hang the frame.
function bt.repeat_until(pred, child, name)
  return make("repeat_until", { pred = pred, child = child, name = name })
end
kinds.repeat_until = function(r, node, bb, m)
  if not m.started and node.pred(bb) then return SUCCESS end
  m.started = true
  for _ = 1, 2 do
    if r:tick(node.child, bb) == RUNNING then return RUNNING end
    if node.pred(bb) then return SUCCESS end
  end
  return RUNNING
end

-- Runs the child forever (a new run starts on the next tick).
function bt.forever(child, name) return make("forever", { child = child, name = name }) end
kinds.forever = function(r, node, bb)
  r:tick(node.child, bb)
  return RUNNING
end

-- Runs the child once per item of `list(bb)` (read when entered), with
-- bb[key] set to the item. Fails if the child fails.
function bt.for_each(name, list, key, child)
  return make("for_each", { name = name, list = list, key = key, child = child })
end
kinds.for_each = function(r, node, bb, m)
  m.items = m.items or node.list(bb)
  m.i = m.i or 1
  while m.i <= #m.items do
    bb[node.key] = m.items[m.i]
    local status = r:tick(node.child, bb)
    if status ~= SUCCESS then return status end
    m.i = m.i + 1
  end
  return SUCCESS
end

-- Turns success into failure and back.
function bt.invert(child) return make("invert", { child = child }) end
kinds.invert = function(r, node, bb)
  local status = r:tick(node.child, bb)
  if status == RUNNING then return RUNNING end
  return status == SUCCESS and FAILURE or SUCCESS
end

-- Always succeeds once the child is done ("skip if it fails").
function bt.optional(child) return make("optional", { child = child }) end
kinds.optional = function(r, node, bb)
  if r:tick(node.child, bb) == RUNNING then return RUNNING end
  return SUCCESS
end

-- A subtree chosen when entered: `pick(bb)` returns the tree to run.
function bt.subtree(name, pick) return make("subtree", { name = name, pick = pick }) end
kinds.subtree = function(r, node, bb, m)
  m.tree = m.tree or node.pick(bb)
  return r:tick(m.tree, bb)
end

-- ---- Leaves ------------------------------------------------------------------

-- Action: runs fn(bb) once; fails only if it returns false.
function bt.act(name, fn) return make("act", { name = name, fn = fn, leaf = true }) end
kinds.act = function(_, node, bb)
  return node.fn(bb) == false and FAILURE or SUCCESS
end

-- Condition: succeeds if pred(bb) is true.
function bt.cond(name, pred) return make("cond", { name = name, pred = pred, leaf = true }) end
kinds.cond = function(_, node, bb)
  return node.pred(bb) and SUCCESS or FAILURE
end

-- Waits `seconds` (number or function, read when entered).
function bt.wait(seconds, name)
  return make("wait", { seconds = seconds, leaf = true,
    name = name or (type(seconds) == "number" and ("wait " .. seconds .. " s") or "wait") })
end
kinds.wait = function(_, node, bb, m)
  if not m.t then
    m.t, m.d = 0, value(node.seconds, bb)
  else
    m.t = m.t + bb.dt
  end
  return m.t >= m.d and SUCCESS or RUNNING
end

-- Custom leaf: tick(bb, mem) returns a status; mem lives while it runs.
function bt.leaf(name, tick) return make("leaf", { name = name, tick = tick, leaf = true }) end
kinds.leaf = function(_, node, bb, m)
  return node.tick(bb, m)
end

return bt
