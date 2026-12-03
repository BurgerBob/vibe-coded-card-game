-- What each enemy intent does when it executes (SPEC.md section 7), as
-- data: one tree per intent kind, run for bb.actor (an enemy index).
local bt = require("bt")
local E = require("effects")

local function value(bb) return E.actor(bb).intent.value end
local function hits(bb) return E.actor(bb).intent.hits end

return {
  Attack       = bt.seq{ name = "Attack", E.times(hits, E.hit_player(value)) },
  AttackDebuff = bt.seq{ name = "Attack + Weak", E.hit_player(value), E.weaken_player(1) },
  Defend       = bt.seq{ name = "Defend", E.defend(value) },
  Buff         = bt.seq{ name = "Buff", E.buff_all(value) },
  Charge       = bt.seq{ name = "Charge", E.shout("Grrr...") },
}
