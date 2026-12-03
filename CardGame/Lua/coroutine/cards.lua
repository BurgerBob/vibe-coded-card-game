-- What each card does (SPEC.md section 6), by name. A card is a function
-- of its target (nil for untargeted cards); every effect yields its pause.
local E = require("effects")
local state = require("state")
local S = state.S

return {
  ["Strike"]       = function(target) E.deal(target, 6) end,
  ["Guard"]        = function() E.block(S.player, 5) end,
  ["Ringing Blow"] = function(target) E.deal(target, 8); E.apply(target, "vulnerable", 2) end,
  ["Sweep"]        = function() E.deal_all(8) end,
  ["Shield Bash"]  = function(target) E.block(S.player, 5); E.deal(target, 5) end,
  ["Hilt Strike"]  = function(target) E.deal(target, 9); E.draw() end,
  ["Twin Cut"]     = function(target) E.deal(target, 5); E.deal(target, 5) end,
  ["Bulwark"]      = function() E.block(S.player, 12) end,
  ["Focus"]        = function() E.draw(); E.draw() end,
  ["Quick Breath"] = function() E.gain_energy(1); E.draw() end,
  ["Hamstring"]    = function(target) E.deal(target, 4); E.apply(target, "weak", 2) end,
  ["Heavy Blow"]   = function(target) E.deal(target, 14) end,
  ["Warm Up"]      = function() E.apply(S.player, "strength", 2) end,
  ["Blood Price"]  = function() E.lose_hp(3); E.gain_energy(2) end,
  ["Volley"]       = function() for _ = 1, 3 do E.deal_random(3) end end,
  ["Fling"]        = function(target)
    local card = E.choose_discard()
    E.deal(target, card and 5 * state.card(card).cost or 0)
  end,
}
