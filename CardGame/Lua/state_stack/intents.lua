-- What each enemy intent does when it executes (SPEC section 7): its effects,
-- in order. The acting enemy pushes one Action state per effect.

local E = require("effects")

return {
  Attack = function(intent)
    local list = {}
    for i = 1, intent.hits do list[i] = E.hit_player(intent.value) end
    return list
  end,
  AttackDebuff = function(intent) return { E.hit_player(intent.value), E.weaken_player(1) } end,
  Defend = function(intent) return { E.enemy_block(intent.value) } end,
  Buff = function(intent) return { E.buff_all(intent.value) } end,
  Charge = function() return { E.shout("Grrr...") } end,
}
