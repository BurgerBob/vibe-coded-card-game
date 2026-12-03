-- What each card does (SPEC.md sections 6 and 11), as data: the list of its effect
-- nodes, run in order by the "Play card" tree. Keyed by catalog name.
local E = require("effects")

return {
  ["Strike"]       = { E.deal(6) },
  ["Guard"]        = { E.block(5) },
  ["Ringing Blow"] = { E.deal(8), E.apply("vulnerable", 2) },
  ["Sweep"]        = { E.deal_all(8) },
  ["Shield Bash"]  = { E.block(5), E.deal(5) },
  ["Hilt Strike"]  = { E.deal(9), E.draw() },
  ["Twin Cut"]     = { E.deal(5), E.deal(5) },
  ["Bulwark"]      = { E.block(12) },
  ["Focus"]        = { E.draw(), E.draw() },
  ["Quick Breath"] = { E.energy(1), E.draw() },
  ["Hamstring"]    = { E.deal(4), E.apply("weak", 2) },
  ["Heavy Blow"]   = { E.deal(14) },
  ["Warm Up"]      = { E.gain("strength", 2) },
  ["Blood Price"]  = { E.lose_hp(3), E.energy(2) },
  ["Volley"]       = { E.times(3, E.deal_random(3)) },
  ["Fling"]        = { E.discard_chosen(), E.deal(function(bb) return 5 * bb.flung_cost end, "Deal 5 x its cost") },
}
