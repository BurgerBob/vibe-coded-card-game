-- The combat flow as one behavior tree (SPEC.md sections 1 to 5 and 10).
-- Leaves call the rules in world.lua; cards and intents plug in their own
-- trees (cards.lua, intents.lua) through subtree nodes.
local bt = require("bt")
local W = require("world")
local CARDS = require("cards")
local INTENTS = require("intents")

local RUNNING, SUCCESS, FAILURE = bt.RUNNING, bt.SUCCESS, bt.FAILURE

-- One sequence per card, built once from its effect list.
local CARD_TREES = {}
for name, effects in pairs(CARDS) do
  CARD_TREES[name] = bt.seq{ name = name, table.unpack(effects) }
end

-- ---- Input helpers (bb.input is this frame's input; taking a click
-- consumes it, so a leaf entered on the same tick does not see it again) -----

local function take(bb, key)
  if bb.input[key] then bb.input[key] = false return true end
  return false
end

local function over_end_turn(bb) return W.over_end_turn(bb.input.x, bb.input.y) end

local function enemy_under_mouse(bb)
  for _, i in ipairs(W.living(bb.S)) do
    local e = bb.S.enemies[i]
    if game.enemy_hit_test(bb.input.x, bb.input.y, e.x, e.y) then return i end
  end
end

-- ---- Leaves that wait for the player -------------------------------------------

-- The choice: running until the player picks something, written to bb.pick.
local await_choice = bt.leaf("Await choice", function(bb)
  local S = bb.S
  if #bb.undo > 0 and take(bb, "Z") then bb.pick = { kind = "undo" } return SUCCESS end
  if take(bb, "E") then bb.pick = { kind = "end_turn" } return SUCCESS end
  if bb.input.left then
    if over_end_turn(bb) then
      take(bb, "left")
      bb.pick = { kind = "end_turn" }
      return SUCCESS
    end
    local i = game.hand_card_at(bb.input.x, bb.input.y, #S.hand)
    if i then
      take(bb, "left")
      local card = W.CARD[S.hand[i].id]
      bb.pick = { kind = card.cost > S.energy and "too_poor" or "card", index = i }
      return SUCCESS
    end
  end
  bb.ui.awaiting = true -- shown only while still running
  return RUNNING
end)

-- Targeting: succeeds with bb.target on a click on a living enemy, fails
-- on a cancel (right click, Escape, click anywhere else).
local choose_target = bt.leaf("Choose target", function(bb)
  if take(bb, "right") or take(bb, "Escape") then return FAILURE end
  if take(bb, "left") then
    bb.target = enemy_under_mouse(bb)
    return bb.target and SUCCESS or FAILURE
  end
  bb.ui.targeting = bb.pick.index -- shown only while still running
  return RUNNING
end)

local wait_click = bt.leaf("Wait for a click", function(bb)
  return take(bb, "left") and SUCCESS or RUNNING
end)

-- Black fade from `from` to `to`.
local function fade(from, to, seconds)
  return bt.leaf("Fade", function(bb, m)
    m.t = (m.t or -bb.dt) + bb.dt
    local k = math.min(1, m.t / seconds)
    bb.view.fade = from + (to - from) * k
    return k >= 1 and SUCCESS or RUNNING
  end)
end

-- ---- Small helpers -------------------------------------------------------------------

local function picked(kind)
  return bt.cond(nil, function(bb) return bb.pick.kind == kind end)
end

local function needs_target(bb)
  return W.CARD[bb.S.hand[bb.pick.index].id].target == "Enemy"
end

local function banner(text, life)
  return bt.act("Banner", function(bb)
    bb.view.banner = { text = bt.value(text, bb), t = 0, life = life }
  end)
end

local function playing_name(bb) return W.CARD[bb.S.playing.id].name end

-- ---- The tree ----------------------------------------------------------------------------

local play_card = bt.seq{ name = "Play card",
  bt.act("Pay", W.begin_play),
  bt.wait(0.22, "To the middle"),
  bt.subtree("Effects", function(bb) return CARD_TREES[playing_name(bb)] end),
  bt.act("To the discard pile", W.finish_play),
}

local choice = bt.seq{ name = "Choice",
  await_choice,
  bt.sel{
    bt.seq{ picked("end_turn"), bt.act(nil, function(bb) bb.turn_over = true end) },
    bt.seq{ picked("undo"), bt.act("Undo", W.undo) },
    bt.seq{ picked("too_poor"), bt.act("Not enough energy", W.too_poor) },
    bt.seq{ picked("card"), bt.sel{
      bt.seq{ bt.cond(nil, needs_target), choose_target, play_card },
      bt.seq{ bt.invert(bt.cond(nil, needs_target)), play_card },
    } },
  },
}

local player_turn = bt.seq{ name = "Player turn",
  bt.act("Start", function(bb) W.start_player_turn(bb) bb.turn_over = false end),
  bt.wait(0.6),
  bt.times(game.rules.hand_size, bt.seq{ name = "Draw", bt.act(nil, W.draw_card), bt.wait(0.12) }),
  bt.repeat_until(function(bb) return bb.turn_over end, choice, "Choices"),
  bt.act("End", W.end_player_turn),
  bt.repeat_until(function(bb) return #bb.S.hand == 0 end,
    bt.seq{ name = "Discard hand", bt.act(nil, W.discard_rightmost), bt.wait(0.06) }),
}

local enemy_turn = bt.seq{ name = "Enemy turn",
  bt.act("Start", W.start_enemy_turn),
  bt.wait(0.9),
  bt.for_each(nil, function(bb) return W.living(bb.S) end, "actor",
    bt.optional(bt.seq{ name = function(bb) return bb.S.enemies[bb.actor].name .. " " .. bb.actor end,
      bt.cond(nil, function(bb) return not bb.S.enemies[bb.actor].dead end),
      bt.act("Lunge", function(bb) bb.S.enemies[bb.actor].lunge_t = 0.01 end),
      bt.wait(0.2),
      bt.subtree("Intent", function(bb) return INTENTS[bb.S.enemies[bb.actor].intent.kind] end),
    })),
  bt.act("Next intents", W.end_enemy_turn),
  bt.wait(0.4),
}

local intro = bt.parallel{ name = "Intro",
  bt.seq{ fade(1, 0, 0.5),
          banner(function(bb) return "Combat " .. bb.S.combat end, 1.3), bt.wait(1.3, "Banner") },
  bt.seq{ bt.wait(0.15),
          bt.for_each("Drop enemies", function(bb) return W.living(bb.S) end, "actor", bt.seq{
            bt.act(nil, function(bb) bb.S.enemies[bb.actor].dropping = true end), bt.wait(0.2) }) },
}

local combat = bt.seq{ name = "Combat",
  bt.act("Start combat", W.start_combat),
  intro,
  bt.forever(bt.seq{ name = "Round", player_turn, enemy_turn }),
}

-- Highest priority: as soon as the combat is over, it aborts "Combat".
local combat_over = bt.seq{ name = "Combat over",
  bt.cond(nil, function(bb) return W.outcome(bb.S) ~= nil end),
  bt.act("End screen", function(bb)
    bb.view.end_screen = { win = W.outcome(bb.S) == "victory", t = 0 }
  end),
  bt.wait(1.0),
  wait_click,
  fade(0, 1, 0.5),
  bt.act("Next", function(bb)
    if not bb.view.end_screen.win then bb.S = W.new_run(bb.S.rng) end
    bb.S.enemies, bb.S.playing = {}, nil
    bb.view.end_screen = nil
  end),
}

return bt.forever(bt.reactive{ name = "Run", combat_over, combat })
