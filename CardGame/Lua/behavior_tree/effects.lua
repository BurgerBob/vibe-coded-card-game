-- Effect nodes: the leaves cards and intents are made of (SPEC.md section 4).
-- Each effect is a small sequence: guard (skip without pause if its target
-- or source is dead), action, pause, then for player hits the reactions
-- they caused (thorns). Values are numbers or functions of bb.
local bt = require("bt")
local W = require("world")

local E = {}
local value = bt.value

-- Who is who on the blackboard.
local function player(bb) return bb.S.player end
local function target(bb) return bb.S.enemies[bb.target] end -- chosen by the player
local function actor(bb) return bb.S.enemies[bb.actor] end   -- the enemy acting
E.actor = actor

local function target_alive(bb) return not target(bb).dead end
local function actor_alive(bb) return not actor(bb).dead end

-- Reactions to the player's hits (SPEC.md section 11), one tree per kind,
-- run for bb.reaction = { kind, enemy, value } queued by W.hit.
local REACTIONS = {
  thorns = bt.seq{ name = "Thorns",
    bt.act(nil, function(bb) W.thorns(bb, bb.reaction.value) end),
    bt.wait(0.2) },
}

-- Runs, one after the other, the reactions the last hits queued.
local function reactions()
  return bt.for_each(nil, W.take_reactions, "reaction",
    bt.subtree("Reaction", function(bb) return REACTIONS[bb.reaction.kind] end))
end

-- guard -> action -> pause [-> reactions], skipped as a whole if the guard fails.
local function effect(name, guard, action, pause, react)
  local seq = bt.seq{ name = name, bt.act(nil, action), bt.wait(pause), react and reactions() or nil }
  if guard then table.insert(seq, 1, bt.cond(nil, guard)) end
  return bt.optional(seq)
end

-- ---- Player effects (cards) --------------------------------------------------

-- n: a number, or a function of bb (then `name` says what it is).
function E.deal(n, name)
  return effect(name or ("Deal " .. n), target_alive,
    function(bb) W.hit(bb, player(bb), target(bb), value(n, bb)) end, 0.25, true)
end

function E.deal_all(n)
  return effect("Deal " .. n .. " to all", nil, function(bb)
    for _, i in ipairs(W.living(bb.S)) do W.hit(bb, player(bb), bb.S.enemies[i], n) end
  end, 0.3, true)
end

function E.deal_random(n)
  return effect("Deal " .. n .. " to a random enemy", nil, function(bb)
    local living = W.living(bb.S)
    if #living == 0 then return end
    W.hit(bb, player(bb), bb.S.enemies[living[W.random_int(bb.S, 1, #living)]], n)
  end, 0.2, true)
end

-- Fling's choice: the player picks a hand card (no cancel), it is
-- discarded and its cost is kept in bb.flung_cost. Empty hand: cost 0.
local choose_card = bt.leaf("Choose a card to discard", function(bb)
  bb.flung = nil
  if #bb.S.hand == 0 then return bt.SUCCESS end
  if bb.input.left then
    local i = game.hand_card_at(bb.input.x, bb.input.y, #bb.S.hand)
    if i then
      bb.input.left = false
      bb.flung = i
      return bt.SUCCESS
    end
  end
  bb.ui.discarding = true -- shown only while still running
  return bt.RUNNING
end)

function E.discard_chosen()
  return bt.seq{ name = "Discard a card",
    choose_card,
    bt.act(nil, function(bb) bb.flung_cost = bb.flung and W.CARD[bb.S.hand[bb.flung].id].cost or 0 end),
    bt.optional(bt.seq{ bt.cond(nil, function(bb) return bb.flung ~= nil end),
      bt.act(nil, function(bb) W.discard_from_hand(bb, bb.flung) end),
      bt.wait(0.15) }),
  }
end

function E.apply(status, n)
  return effect("Apply " .. n .. " " .. status, target_alive,
    function(bb) W.apply_status(bb, target(bb), status, n) end, 0.15)
end

function E.block(n)
  return effect("Gain " .. n .. " Block", nil, function(bb) W.gain_block(bb, player(bb), n) end, 0.15)
end

function E.gain(status, n)
  return effect("Gain " .. n .. " " .. status, nil, function(bb) W.apply_status(bb, player(bb), status, n) end, 0.15)
end

function E.draw()
  return effect("Draw 1", nil, W.draw_card, 0.12)
end

function E.energy(n)
  return effect("Gain " .. n .. " Energy", nil, function(bb) W.gain_energy(bb, n) end, 0.15)
end

function E.lose_hp(n)
  return effect("Lose " .. n .. " HP", nil, function(bb) W.lose_hp(bb, n) end, 0.2)
end

function E.times(n, child)
  return bt.times(n, child, type(n) == "number" and (n .. " times") or "times")
end

-- ---- Enemy effects (intents); v is usually the intent's value ------------------------

function E.hit_player(v)
  return effect("Hit the player", actor_alive,
    function(bb) W.hit(bb, actor(bb), player(bb), value(v, bb)) end, 0.3)
end

function E.weaken_player(n)
  return effect("Apply " .. n .. " weak", actor_alive,
    function(bb) W.apply_status(bb, player(bb), "weak", n) end, 0.15)
end

function E.defend(v)
  return effect("Defend", actor_alive, function(bb) W.gain_block(bb, actor(bb), value(v, bb)) end, 0.25)
end

function E.buff_all(v)
  return effect("Buff all", actor_alive, function(bb)
    for _, i in ipairs(W.living(bb.S)) do W.apply_status(bb, bb.S.enemies[i], "strength", value(v, bb)) end
  end, 0.3)
end

function E.shout(text)
  return effect("Shout", actor_alive, function(bb) W.shout(bb, actor(bb), text) end, 0.4)
end

return E
