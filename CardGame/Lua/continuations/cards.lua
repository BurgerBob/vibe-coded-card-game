-- What each card does (SPEC.md section 6), by card name.
-- A card is function(me, target, done): its effects chain through their
-- continuations, and the last one hands over `done`.

local S = require("world")
local A = require("actions")
local flow = require("timer").flow

return {
  ["Strike"] = function(me, target, done)
    A.hit(me, target, 6, done)
  end,

  ["Guard"] = function(me, _, done)
    A.gain_block(me, 5, done)
  end,

  ["Ringing Blow"] = function(me, target, done)
    A.hit(me, target, 8, function()
      A.status(target, "vulnerable", 2, done) end)
  end,

  ["Sweep"] = function(me, _, done)
    A.hit_all(me, 8, done)
  end,

  ["Shield Bash"] = function(me, target, done)
    A.gain_block(me, 5, function()
      A.hit(me, target, 5, done) end)
  end,

  ["Hilt Strike"] = function(me, target, done)
    A.hit(me, target, 9, function()
      A.draw(done) end)
  end,

  ["Twin Cut"] = function(me, target, done)
    A.hit(me, target, 5, function()
      A.hit(me, target, 5, done) end)
  end,

  ["Bulwark"] = function(me, _, done)
    A.gain_block(me, 12, done)
  end,

  ["Focus"] = function(_, _, done)
    A.draw(function()
      A.draw(done) end)
  end,

  ["Quick Breath"] = function(_, _, done)
    A.gain_energy(1, function()
      A.draw(done) end)
  end,

  ["Hamstring"] = function(me, target, done)
    A.hit(me, target, 4, function()
      A.status(target, "weak", 2, done) end)
  end,

  ["Heavy Blow"] = function(me, target, done)
    A.hit(me, target, 14, done)
  end,

  ["Warm Up"] = function(me, _, done)
    A.status(me, "strength", 2, done)
  end,

  ["Blood Price"] = function(me, _, done)
    A.lose_hp(me, 3, function()
      A.gain_energy(2, done) end)
  end,

  ["Volley"] = function(me, _, done)
    flow.times(3, function(_, again) A.hit_random(me, 3, again) end, done)
  end,

  ["Fling"] = function(me, target, done)
    A.choose_hand_card(function(card)
      A.discard(card, function()
        A.hit(me, target, card and 5 * S.card_info(card).cost or 0, done) end) end)
  end,
}
