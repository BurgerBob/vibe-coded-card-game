-- What each enemy intent does (SPEC.md section 7), by intent kind: a
-- function that returns the intent's effects as a list of queue actions.
-- e is the acting enemy, it its intent { kind, value, hits }.
return {
  Attack = function(fx, e, it)
    local list = {}
    for i = 1, math.max(1, it.hits) do list[i] = fx.hit_player(e, it.value) end
    return list
  end,
  AttackDebuff = function(fx, e, it)
    return { fx.hit_player(e, it.value), fx.apply_to_player("weak", 1, e) }
  end,
  Defend = function(fx, e, it) return { fx.enemy_block(e, it.value) } end,
  Buff   = function(fx, e, it) return { fx.buff_all(e, it.value) } end,
  Charge = function(fx, e)     return { fx.shout(e, "Grrr...") } end,
}
