-- combat: initiative order and turns (agent/plugins.md, step 4).
--
-- the DM types each pawn's initiative (the combat panel from the plugin bar,
-- or the pawn menu). turns go from the highest initiative down; pawns with
-- the same initiative and the same side share one turn. when a turn ends its
-- pawns' timed statuses count down one. everyone sees the order in a strip
-- under the toolbar; the current turn's pawns glow. players end the turn of
-- their own heroes; the DM can undo that like anything else.
-- hidden (DM only) pawns are not in combat.
--
-- map data (this addon's part of the map):
--   active, round, current ("<initiative>|<side>": whose turn it is)
--   pawns[id].init: a pawn's initiative
local dm = ...
dm.statuses.timed(true)

local function data() return dm.map.data() end

local function init_of(d, id)
  local p = d.pawns and d.pawns[id]
  return p and p.init
end

-- the turns: groups of pawns with one initiative and one side, highest first
local function order(d)
  local groups, by_key = {}, {}
  for _, p in ipairs(dm.map.pawns()) do
    local init = init_of(d, p.id)
    if init and not p.hidden then
      local key = init .. "|" .. p.side
      local g = by_key[key]
      if not g then
        g = { key = key, init = init, side = p.side, pawns = {} }
        by_key[key] = g
        groups[#groups + 1] = g
      end
      g.pawns[#g.pawns + 1] = p
    end
  end
  table.sort(groups, function(a, b)
    if a.init ~= b.init then return a.init > b.init end
    return a.side < b.side
  end)
  for _, g in ipairs(groups) do
    table.sort(g.pawns, function(a, b) return a.name < b.name end)
  end
  return groups
end

-- where the turn is: the current group's index (a group that is gone hands
-- the turn to the next one down)
local function current_index(d, groups)
  if not d.current then return 1 end
  local init, side = string.match(d.current, "^(.-)|(.*)$")
  init = tonumber(init)
  for i, g in ipairs(groups) do
    if g.key == d.current then return i end
  end
  for i, g in ipairs(groups) do
    if g.init < init or (g.init == init and g.side > side) then return i end
  end
  return 1
end

local function ids(group)
  local list = {}
  for _, p in ipairs(group.pawns) do list[#list + 1] = p.id end
  return list
end

local function has_hero(group)
  for _, p in ipairs(group.pawns) do if p.hero then return true end end
  return false
end

-- ---- the DM's actions (each one undo step) ----

local function start()
  local groups = order(data())
  if #groups == 0 then
    dm.status("give some pawns an initiative first (the combat panel or a pawn's menu)", "warning")
    return
  end
  dm.map.edit("start combat", function(d)
    d.active = true
    d.round = 1
    d.current = groups[1].key
  end)
  dm.status("combat started: round 1")
end

-- the current turn ends: its pawns' statuses count down, the next group's
-- turn begins (a new round after the last)
local function next_turn(step)
  local d = data()
  if not d.active then return end
  local groups = order(d)
  if #groups == 0 then return end
  local i = current_index(d, groups)
  local ending = groups[i]
  local nexti = i + 1
  local new_round = nexti > #groups
  if new_round then nexti = 1 end
  local worn = 0
  dm.map.edit(step or "next turn", function(e, map)
    worn = #map.tick(ids(ending))
    if new_round then e.round = (e.round or 1) + 1 end
    e.current = groups[nexti].key
  end)
  local who = groups[nexti].pawns[1].name
  dm.status((new_round and ("round " .. (d.round + 1) .. ": ") or "") .. who .. "'s turn"
    .. (worn > 0 and (" (" .. worn .. (worn == 1 and " status" or " statuses") .. " wore off)") or ""))
end

local function end_combat()
  local d = data()
  if not d.active then return end
  local all = {}
  for _, p in ipairs(dm.map.pawns()) do all[#all + 1] = p.id end
  local worn = 0
  dm.map.edit("end combat", function(e, map)
    worn = #map.clear_timed(all)
    e.active = nil
    e.round = nil
    e.current = nil
    e.pawns = nil -- a new fight, new initiative
  end)
  dm.status("combat ended" .. (worn > 0 and (": " .. worn .. (worn == 1 and " status" or " statuses") .. " wore off") or ""))
end

local function set_init(id, name, value)
  dm.map.edit(value and ("initiative " .. value .. " for " .. name) or ("no initiative for " .. name), function(d)
    d.pawns = d.pawns or {}
    if value then
      d.pawns[id] = d.pawns[id] or {}
      d.pawns[id].init = value
    else
      d.pawns[id] = nil
    end
  end)
end

-- players end their heroes' turn: the DM's copy checks it is still that turn
dm.on("player_action", function(player, action, a)
  if action ~= "end_turn" then return false, "it has no action " .. action end
  local d = data()
  if not d.active then return false, "there is no combat" end
  local groups = order(d)
  local g = groups[current_index(d, groups)]
  if not g or g.key ~= a.turn then return false, "that turn is already over" end
  if not has_hero(g) then return false, "it is not a hero's turn" end
  next_turn(player .. " ends the turn")
  return true
end)

-- ---- what everyone sees ----

local strip = dm.strip { id = "order" }
local panel = dm.panel { id = "combat", title = "combat", width = 290 }
local button

local function draw()
  local d = data()
  local groups = order(d)
  local cur = d.active and current_index(d, groups) or 0
  local cg = groups[cur]

  -- the strip: every turn in order, the current one lit, then the buttons
  if d.active and #groups > 0 then
    local items = { { kind = "text", text = "round " .. (d.round or 1), style = "strong" } }
    for i, g in ipairs(groups) do
      for _, p in ipairs(g.pawns) do
        items[#items + 1] = { kind = "portrait", pawn = p.id, text = p.name, sub = tostring(g.init),
          active = i == cur, dim = i < cur, tip = p.name .. " · " .. p.side .. " · initiative " .. g.init }
      end
    end
    if dm.is_dm() then
      items[#items + 1] = { kind = "button", label = "next turn", style = "primary", tip = "the turn ends: its statuses count down", on_click = function() next_turn() end }
      items[#items + 1] = { kind = "button", label = "end combat", style = "quiet", on_click = end_combat }
    elseif cg and has_hero(cg) then
      items[#items + 1] = { kind = "button", label = "end turn", style = "primary", on_click = function()
        if dm.send("end_turn", { turn = cg.key }) then dm.status("turn ended") end
      end }
    end
    strip.set(items)
    strip.show()
  else
    strip.hide()
  end

  -- the current turn glows
  local marks = {}
  if cg and dm.settings.get("glow") then
    for _, p in ipairs(cg.pawns) do marks[p.id] = dm.settings.get("glow_color") end
  end
  dm.map.mark(marks)

  -- the DM's panel: initiative for each pawn, start, next, end
  if dm.is_dm() then
    local list, missing = {}, 0
    for _, p in ipairs(dm.map.pawns()) do
      if not p.hidden then
        local init = init_of(d, p.id)
        if not init then missing = missing + 1 end
        list[#list + 1] = { text = p.name, sub = p.side, pawn = p.id,
          active = cg ~= nil and init ~= nil and (init .. "|" .. p.side) == cg.key,
          right = { { kind = "number", value = init or 0, min = -99, max = 999, tip = "initiative",
            on_change = function(v) set_init(p.id, p.name, v) end } } }
      end
    end
    table.sort(list, function(a, b)
      local ia, ib = init_of(d, a.pawn) or -1000, init_of(d, b.pawn) or -1000
      if ia ~= ib then return ia > ib end
      return a.text < b.text
    end)
    local content = {
      { kind = "section", title = "initiative", description = "type each pawn's roll. same roll, same side: one turn" },
      { kind = "list", items = list, empty = "no pawns on this map" },
    }
    if missing > 0 then content[#content + 1] = { kind = "text", text = missing .. " without initiative: they sit out", style = "muted" } end
    if d.active then
      content[#content + 1] = { kind = "row",
        { kind = "button", label = "next turn", style = "primary", on_click = function() next_turn() end },
        { kind = "button", label = "end combat", on_click = end_combat } }
    else
      content[#content + 1] = { kind = "row", { kind = "button", label = "start combat", style = "primary", on_click = start } }
    end
    panel.set(content)
  end
  if button then button.set { label = d.active and ("combat · round " .. (d.round or 1)) or "combat", active = panel.shown() } end
end

if dm.is_dm() then
  button = dm.bar.button { id = "combat", label = "combat", tip = "initiative and turns", on_click = function() panel.toggle(); draw() end }
end

dm.pawn_menu.section {
  title = "initiative",
  build = function(p)
    if p.hidden then return { { kind = "text", text = "hidden pawns sit out of combat", style = "muted" } } end
    local init = init_of(data(), p.id)
    if not dm.is_dm() then
      return { { kind = "text", text = init and ("initiative " .. init) or "no initiative", style = "muted" } }
    end
    return {
      { kind = "row",
        { kind = "number", value = init or 0, min = -99, max = 999, tip = "initiative", on_change = function(v) set_init(p.id, p.name, v) end },
        { kind = "button", label = "clear", style = "quiet", enabled = init ~= nil, on_click = function() set_init(p.id, p.name, nil) end } },
    }
  end,
}

dm.settings.category {
  title = "combat",
  { kind = "section", label = "turns" },
  { kind = "text", key = "next_key", label = "next turn key", hint = "a key name like N, Space or F5. empty for none", default = "" },
  { kind = "toggle", key = "glow", label = "current turn glow", hint = "a glow behind the pawns whose turn it is", default = true },
  { kind = "color", key = "glow_color", label = "glow color", default = "#ffb020" },
}

local key
local function bind_key()
  if key then key.remove(); key = nil end
  local k = dm.settings.get("next_key")
  if dm.is_dm() and k ~= "" then
    key = dm.hotkey { id = "next", key = k, on_press = function() next_turn() end }
  end
end

dm.on("setting_changed", function(k)
  if k == "next_key" then
    local ok = pcall(bind_key)
    if not ok then dm.status("combat: \"" .. dm.settings.get("next_key") .. "\" is not a key name", "warning") end
  end
  draw()
end)
dm.on("map_changed", draw)
pcall(bind_key)
draw()
