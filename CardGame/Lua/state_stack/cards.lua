-- What each card does (SPEC section 6), by card name: its effects, in order.
-- Playing a card pushes one Action state per effect (or the step's own state,
-- like Fling's choice).

local E = require("effects")

return {
  ["Strike"]       = { E.deal(6) },
  ["Guard"]        = { E.block(5) },
  ["Ringing Blow"] = { E.deal(8), E.apply("vulnerable", 2) },
  ["Sweep"]        = { E.deal_all(8) },
  ["Shield Bash"]  = { E.block(5), E.deal(5) },
  ["Hilt Strike"]  = { E.deal(9), E.draw },
  ["Twin Cut"]     = { E.deal(5), E.deal(5) },
  ["Bulwark"]      = { E.block(12) },
  ["Focus"]        = { E.draw, E.draw },
  ["Quick Breath"] = { E.energy(1), E.draw },
  ["Hamstring"]    = { E.deal(4), E.apply("weak", 2) },
  ["Heavy Blow"]   = { E.deal(14) },
  ["Warm Up"]      = { E.strength(2) },
  ["Blood Price"]  = { E.lose_hp(3), E.energy(2) },
  ["Volley"]       = { E.deal_random(3), E.deal_random(3), E.deal_random(3) },
  ["Fling"]        = { E.choose_discard, E.deal_chosen_cost(5) },
}
