-- What each enemy intent does when it executes (SPEC.md section 7), by kind.
-- An intent is function(enemy, player, done), like a card.

local A = require("actions")
local flow = require("timer").flow

return {
  Attack = function(e, player, done)
    flow.times(e.intent.hits, function(_, again)
      A.hit(e, player, e.intent.value, again) end, done)
  end,

  AttackDebuff = function(e, player, done)
    A.hit(e, player, e.intent.value, function()
      A.status(player, "weak", 1, done) end)
  end,

  Defend = function(e, _, done)
    A.gain_block(e, e.intent.value, done)
  end,

  Buff = function(e, _, done)
    A.status_all_enemies("strength", e.intent.value, done)
  end,

  Charge = function(e, _, done)
    A.shout(e, "Grrr...", done)
  end,
}
