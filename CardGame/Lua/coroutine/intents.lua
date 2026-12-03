-- What each enemy intent does when it executes (SPEC.md section 7), by
-- kind: a function of the acting enemy and the intent's value and hits.
local E = require("effects")
local S = require("state").S

return {
  Attack       = function(enemy, value, hits) for _ = 1, hits do E.strike(enemy, value) end end,
  AttackDebuff = function(enemy, value) E.strike(enemy, value); E.apply(S.player, "weak", 1) end,
  Defend       = function(enemy, value) E.block(enemy, value) end,
  Buff         = function(enemy, value) E.apply_all_enemies(enemy, "strength", value) end,
  Charge       = function(enemy) E.shout(enemy, "Grrr...") end,
}
