-- Seeded random numbers (xorshift64). Its whole state is one integer, so
-- undo can save it and replay the same draws.

local Rng = {}
Rng.__index = Rng

function Rng.new(seed)
  local r = setmetatable({ state = seed ~= 0 and seed or 0x2545F491 }, Rng)
  for _ = 1, 8 do r:next() end -- warm up small seeds
  return r
end

function Rng:next()
  local x = self.state
  x = x ~ (x << 13)
  x = x ~ (x >> 7)
  x = x ~ (x << 17)
  self.state = x
  return x
end

-- Integer in [a, b].
function Rng:int(a, b)
  return a + (self:next() >> 1) % (b - a + 1)
end

function Rng:shuffle(t)
  for i = #t, 2, -1 do
    local j = self:int(1, i)
    t[i], t[j] = t[j], t[i]
  end
end

return Rng
