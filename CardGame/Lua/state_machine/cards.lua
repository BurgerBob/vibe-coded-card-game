-- What each card does (SPEC.md section 6), as data. Keyed by card name.
-- Each effect is { op, amount }, resolved one at a time, in order, by the
-- effect states of main.lua (see run_effect there for what each op does).
--   deal N         hit the target for N
--   deal_all N     hit every living enemy for N, all at once
--   deal_random N  hit a living enemy picked at random at that moment
--   block N        the player gains N Block
--   vulnerable N   apply N Vulnerable to the target
--   weak N         apply N Weak to the target
--   strength N     the player gains N Strength
--   draw N         draw N cards
--   energy N       the player gains N Energy
--   lose_hp N      the player loses N HP (Block does not absorb it)
--   choose_discard the player picks a hand card and discards it (state CARD_CHOICE)
--   deal_chosen N  hit the target for N x the cost of the card picked above
-- A hit on an enemy with thorns inserts { "thorns", N } right after the current effect.
return {
  ["Strike"]       = { { "deal", 6 } },
  ["Guard"]        = { { "block", 5 } },
  ["Ringing Blow"] = { { "deal", 8 }, { "vulnerable", 2 } },
  ["Sweep"]        = { { "deal_all", 8 } },
  ["Shield Bash"]  = { { "block", 5 }, { "deal", 5 } },
  ["Hilt Strike"]  = { { "deal", 9 }, { "draw", 1 } },
  ["Twin Cut"]     = { { "deal", 5 }, { "deal", 5 } },
  ["Bulwark"]      = { { "block", 12 } },
  ["Focus"]        = { { "draw", 1 }, { "draw", 1 } },
  ["Quick Breath"] = { { "energy", 1 }, { "draw", 1 } },
  ["Hamstring"]    = { { "deal", 4 }, { "weak", 2 } },
  ["Heavy Blow"]   = { { "deal", 14 } },
  ["Warm Up"]      = { { "strength", 2 } },
  ["Blood Price"]  = { { "lose_hp", 3 }, { "energy", 2 } },
  ["Volley"]       = { { "deal_random", 3 }, { "deal_random", 3 }, { "deal_random", 3 } },
  ["Fling"]        = { { "choose_discard" }, { "deal_chosen", 5 } },
}
