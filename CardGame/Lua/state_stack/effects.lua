-- The effect vocabulary. An effect is data: a label and a `run(ctx)` that
-- applies it at once and returns the pause that follows it (SPEC section 4),
-- or nil when it is skipped (no pause). The `Action` state (flow.lua) runs one
-- effect then waits its pause: each effect is one state on the stack.
-- ctx.target: the targeted enemy; ctx.source: the acting enemy (enemy turn).

local W = require("world")
local S = W.S

local E = {}

local function effect(label, run) return { label = label, run = run } end

-- ---- Player side --------------------------------------------------------------

function E.deal(n)
  return effect("Deal " .. n, function(ctx)
    if ctx.target.dead then return nil end
    W.hit(S.player, ctx.target, n)
    return 0.25
  end)
end

function E.deal_all(n)
  return effect("Deal " .. n .. " to all", function()
    local living = W.living_enemies()
    if #living == 0 then return nil end
    for _, e in ipairs(living) do W.hit(S.player, e, n) end
    return 0.3
  end)
end

function E.deal_random(n)
  return effect("Deal " .. n .. " to a random enemy", function()
    local living = W.living_enemies()
    if #living == 0 then return nil end
    W.hit(S.player, living[W.rand(#living)], n)
    return 0.2
  end)
end

function E.apply(status, n)
  return effect("Apply " .. n .. " " .. status, function(ctx)
    if ctx.target.dead then return nil end
    W.add_status(ctx.target, status, n)
    return 0.15
  end)
end

function E.block(n)
  return effect("Gain " .. n .. " Block", function()
    W.gain_block(S.player, n)
    return 0.15
  end)
end

function E.strength(n)
  return effect("Gain " .. n .. " Strength", function()
    W.add_status(S.player, "strength", n)
    return 0.15
  end)
end

function E.energy(n)
  return effect("Gain " .. n .. " Energy", function()
    W.gain_energy(n)
    return 0.15
  end)
end

function E.lose_hp(n)
  return effect("Lose " .. n .. " HP", function()
    W.lose_hp(n)
    return 0.2
  end)
end

-- A step that is a whole state, not a one-shot effect: the card pushes it as is.
E.choose_discard = { label = "Choose a card to discard", state = require("choose").new }

-- Deal mult x the cost of the card chosen earlier in the same card (0 if none).
function E.deal_chosen_cost(mult)
  return effect("Deal " .. mult .. " x its cost", function(ctx)
    if ctx.target.dead then return nil end
    W.hit(S.player, ctx.target, ctx.chosen and mult * ctx.chosen.cost or 0)
    return 0.25
  end)
end

-- Reaction of a Bramble hit by the player: it fires even if the hit killed it.
function E.thorns(n)
  return effect("Thorns " .. n, function()
    W.take_damage(S.player, n)
    W.float(game.player_home.x, game.player_home.y - 150, "Thorns", 120, 220, 110, 26)
    return 0.2
  end)
end

E.draw = effect("Draw 1", function()
  return W.draw_card() and 0.12 or nil
end)

-- End of the player turn: the rightmost hand card goes to the discard pile.
E.discard_rightmost = effect("Discard 1", function()
  local item = table.remove(S.hand)
  if not item then return nil end
  W.discard(item)
  return 0.06
end)

-- ---- Enemy side (ctx.source is the acting enemy) -------------------------------

function E.hit_player(n)
  return effect("Hit player for " .. n, function(ctx)
    W.hit(ctx.source, S.player, n)
    return 0.3
  end)
end

function E.weaken_player(n)
  return effect("Apply " .. n .. " weak", function()
    W.add_status(S.player, "weak", n)
    return 0.15
  end)
end

function E.enemy_block(n)
  return effect("Gain " .. n .. " Block", function(ctx)
    W.gain_block(ctx.source, n)
    return 0.25
  end)
end

function E.buff_all(n)
  return effect("All gain " .. n .. " Strength", function()
    for _, e in ipairs(W.living_enemies()) do W.add_status(e, "strength", n) end
    return 0.3
  end)
end

function E.shout(text)
  return effect("Shout", function(ctx)
    W.shout(ctx.source, text)
    return 0.4
  end)
end

-- End of the enemy turn (SPEC 3.3), then about 0.4 s before the next turn.
E.enemies_end_turn = effect("Enemies end turn", function()
  for _, e in ipairs(W.living_enemies()) do
    W.tick_statuses(e)
    e.turn = e.turn + 1
    W.roll_intent(e)
  end
  return 0.4
end)

return E
