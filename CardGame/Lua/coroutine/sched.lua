-- The coroutine runtime: everything that waits does so by yielding.
--
-- One coroutine (the flow) is resumed once per frame by `tick`; it may run
-- child coroutines of its own with `run_until` (that is how a combat is
-- cancelled the moment it ends). Fire-and-forget visual tasks (`go`) run
-- beside it. Every coroutine keeps a stack of labels (`step`), which the
-- debug line shows: where the flow is suspended, in its own words.
local sched = { clock = 0 }

local tasks = {}      -- background coroutines started with `go`
local labels = {}     -- coroutine -> stack of labels
local child = {}      -- coroutine -> the child it is driving (run_until)
local flow            -- the main coroutine

local function resume(co)
  local ok, err = coroutine.resume(co)
  if not ok then error(debug.traceback(co, err), 0) end
  return coroutine.status(co) ~= "dead"
end

local function stack_of(co)
  local s = labels[co]
  if not s then s = {}; labels[co] = s end
  return s
end

-- Runs fn(...) under a label shown on the debug line.
function sched.step(label, fn, ...)
  local s = stack_of(coroutine.running())
  local depth = #s
  s[depth + 1] = label
  local result = table.pack(fn(...))
  for i = #s, depth + 1, -1 do s[i] = nil end
  return table.unpack(result, 1, result.n)
end

-- Suspends the calling coroutine until the next frame.
function sched.frame()
  coroutine.yield()
end

function sched.wait(seconds)
  local s = stack_of(coroutine.running())
  s[#s + 1] = string.format("wait %.2fs", seconds)
  local done = sched.clock + seconds
  repeat coroutine.yield() until sched.clock >= done
  s[#s] = nil
end

-- Calls fn(k) every frame with k going from 0 to 1 over `seconds`.
function sched.animate(seconds, fn)
  local start = sched.clock
  repeat
    fn(math.min(1, (sched.clock - start) / seconds))
    if sched.clock - start >= seconds then return end
    coroutine.yield()
  until false
end

-- Starts fn as a background task (visuals running beside the flow).
function sched.go(fn)
  tasks[#tasks + 1] = coroutine.create(fn)
end

-- Runs fn as a child coroutine, one resume per frame, until it returns
-- (true) or `stop()` becomes true after one of its yields (false): the child
-- is then dropped wherever it was, its remaining code never runs.
function sched.run_until(stop, fn)
  local me = coroutine.running()
  local co = coroutine.create(fn)
  child[me] = co
  local finished = false
  while true do
    if not resume(co) then finished = true; break end
    if stop() then break end
    coroutine.yield()
  end
  child[me] = nil
  labels[co] = nil
  coroutine.close(co)
  return finished
end

-- "run > combat 2 > player turn 3 > play Twin Cut > deal 5 > wait 0.25s"
function sched.where()
  local parts, co = {}, flow
  while co do
    for _, label in ipairs(labels[co] or {}) do parts[#parts + 1] = label end
    co = child[co]
  end
  return table.concat(parts, " > ")
end

function sched.start(fn)
  sched.clock = 0
  tasks, child = {}, {}
  labels = setmetatable({}, { __mode = "k" }) -- finished tasks are forgotten
  flow = coroutine.create(fn)
end

function sched.tick(dt)
  sched.clock = sched.clock + dt
  resume(flow)
  -- ipairs also reaches the tasks started during this loop: they run at once.
  local alive = {}
  for _, co in ipairs(tasks) do
    if resume(co) then alive[#alive + 1] = co end
  end
  tasks = alive
end

return sched
