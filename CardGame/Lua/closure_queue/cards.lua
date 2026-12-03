-- What each card does (SPEC.md section 6), by card name: a function that
-- returns the card's effects as a list of queue actions, run in order.
-- t is the target enemy (cards with Target == Enemy), else nil.
local function times(n, make)
  local list = {}
  for i = 1, n do list[i] = make() end
  return list
end

return {
  ["Strike"]       = function(fx, t) return { fx.deal(t, 6) } end,
  ["Guard"]        = function(fx)    return { fx.block(5) } end,
  ["Ringing Blow"] = function(fx, t) return { fx.deal(t, 8), fx.apply(t, "vulnerable", 2) } end,
  ["Sweep"]        = function(fx)    return { fx.deal_all(8) } end,
  ["Shield Bash"]  = function(fx, t) return { fx.block(5), fx.deal(t, 5) } end,
  ["Hilt Strike"]  = function(fx, t) return { fx.deal(t, 9), fx.draw() } end,
  ["Twin Cut"]     = function(fx, t) return { fx.deal(t, 5), fx.deal(t, 5) } end,
  ["Bulwark"]      = function(fx)    return { fx.block(12) } end,
  ["Focus"]        = function(fx)    return { fx.draw(), fx.draw() } end,
  ["Quick Breath"] = function(fx)    return { fx.gain_energy(1), fx.draw() } end,
  ["Hamstring"]    = function(fx, t) return { fx.deal(t, 4), fx.apply(t, "weak", 2) } end,
  ["Heavy Blow"]   = function(fx, t) return { fx.deal(t, 14) } end,
  ["Warm Up"]      = function(fx)    return { fx.gain_strength(2) } end,
  ["Blood Price"]  = function(fx)    return { fx.lose_hp(3), fx.gain_energy(2) } end,
  ["Volley"]       = function(fx)    return times(3, function() return fx.deal_random(3) end) end,
  ["Fling"]        = function(fx, t)
    return { fx.discard_chosen(function(cost) return { fx.deal(t, 5 * cost) } end) }
  end,
}
