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
--   health[id] = { hp, max }: a Player pawn's health (players see it)
--   dm.health[id] = { hp, max }: every other pawn's (the DM only)
-- campaign data: types[type id].max (Player types) and dm.types[type id].max
-- (the rest): the max hp a pawn type starts with; a pawn's own max overrides
-- it. a hero (one of a kind) keeps its own: heroes[type id] = { hp, max }
-- (Player) or dm.heroes[type id] (the rest), so it is the same on every map
-- and when it is put down again. hp left out is full.
--
-- health shows on the pawns during combat: green when full, through yellow
-- and orange to red. a Player pawn whose type has a pf2e character uses that
-- character's hp (the pf2e addon, when it is on).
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

-- ---- health ----

-- the character addons that keep a character's hp (pf2e, barrowmaze), when
-- they are on (asked each time: they can be switched off). the first with a
-- character for the pawn's type is its hp
local SHEETS = { "pf2e", "barrowmaze" }
local function sheet_for(type_id)
  for _, id in ipairs(SHEETS) do
    local a = dm.addon(id)
    if a then
      local ok, hp = pcall(a.hp, type_id)
      if ok and hp then return a end
    end
  end
end

local function is_player(p) return p.side == "Player" end

-- where a pawn's own health is kept: players see only Player pawns'. a
-- hero's is the campaign's, under its type
local function health_of(d, p, camp)
  if p.hero then
    camp = camp or dm.campaign.data()
    if is_player(p) then return camp.heroes and camp.heroes[p.template] end
    return camp.dm and camp.dm.heroes and camp.dm.heroes[p.template]
  end
  if is_player(p) then return d.health and d.health[p.id] end
  return d.dm and d.dm.health and d.dm.health[p.id]
end

local function type_max(camp, type_id)
  local t = (camp.types and camp.types[type_id]) or (camp.dm and camp.dm.types and camp.dm.types[type_id])
  return t and t.max
end

-- a Player pawn's character: hp, max, temp (nil when it has none)
local function character_hp(p)
  if not is_player(p) then return nil end
  local a = sheet_for(p.template)
  if not a then return nil end
  local ok, hp, max, temp = pcall(a.hp, p.template)
  if ok and hp then return hp, max, temp end
end

-- hp, max, temp, from ("character" or "pawn"); nil when it has no max
local function health(d, camp, p)
  local hp, max, temp = character_hp(p)
  if hp then return hp, max, temp, "character" end
  local h = health_of(d, p, camp)
  max = (h and h.max) or type_max(camp, p.template)
  if not max then return nil end
  return math.min((h and h.hp) or max, max), max, 0, "pawn"
end

-- green (full), yellow, orange, red (none left)
local STOPS = { { 0, 224, 64, 58 }, { 1 / 3, 240, 144, 42 }, { 2 / 3, 232, 210, 58 }, { 1, 60, 200, 90 } }
local function health_color(hp, max)
  local f = max > 0 and math.max(0, math.min(1, hp / max)) or 0
  for i = 2, #STOPS do
    local a, b = STOPS[i - 1], STOPS[i]
    if f <= b[1] then
      local k = (f - a[1]) / (b[1] - a[1])
      local function mix(j) return math.floor(a[j] + (b[j] - a[j]) * k + 0.5) end
      return string.format("#%02x%02x%02x", mix(2), mix(3), mix(4))
    end
  end
  return "#3cc85a"
end

-- changes a pawn's own health (hp or max; nil max: the type's again)
local function edit_health(p, field, value, who)
  local step = (who and (who .. ": ") or "") .. p.name .. "'s " .. (field == "max" and "max hp" or "hp") .. " " .. (value or "as its type")
  local function put(root, name, key)
    local store
    if is_player(p) then root[name] = root[name] or {}; store = root[name]
    else root.dm = root.dm or {}; root.dm[name] = root.dm[name] or {}; store = root.dm[name] end
    local h = store[key] or {}
    h[field] = value
    if h.hp and h.max and h.hp > h.max then h.hp = h.max end
    store[key] = next(h) and h or nil
  end
  if p.hero then dm.campaign.edit(step, function(c) put(c, "heroes", p.template) end)
  else dm.map.edit(step, function(d) put(d, "health", p.id) end) end
end

local function set_hp(p, value, who)
  local camp = dm.campaign.data()
  local _, max = health(data(), camp, p)
  if not max then return end
  edit_health(p, "hp", math.max(0, math.min(math.floor(value), max)), who)
end

local function set_type_max(type_id, type_name, side, value)
  dm.campaign.edit(type_name .. "'s max hp " .. (value or "none"), function(c)
    if c.types then c.types[type_id] = nil end
    if c.dm and c.dm.types then c.dm.types[type_id] = nil end
    if not value then return end
    if side == "Player" then c.types = c.types or {}; c.types[type_id] = { max = value }
    else c.dm = c.dm or {}; c.dm.types = c.dm.types or {}; c.dm.types[type_id] = { max = value } end
  end)
end

local function find_pawn(id)
  for _, p in ipairs(dm.map.pawns()) do if p.id == id then return p end end
end

-- whose turn it is: { round, side, init, pawns = { ids } }, nil out of combat
local function turn_info(d)
  d = d or data()
  if not d.active then return nil end
  local groups = order(d)
  if #groups == 0 then return nil end
  local g = groups[current_index(d, groups)]
  return { round = d.round or 1, side = g.side, init = g.init, pawns = ids(g) }
end

-- other addons (a game) hear the fight: started, turn_changed(turn), ended
local function tell(name)
  if name == "ended" then dm.emit("ended") return end
  local t = turn_info()
  if t then dm.emit(name, t) end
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
  tell("started")
  tell("turn_changed")
end

-- a toast per status that wore off (user: one each; the floating text over
-- the pawn stays). they stay until their ✕ unless the setting hides them
local function worn_toasts(gone)
  if #gone == 0 then return end
  local names = {}
  for _, p in ipairs(dm.map.pawns()) do names[p.id] = p.name end
  local hide = dm.settings.get("worn_toast_hide") and 10 or nil
  for _, g in ipairs(gone) do
    dm.toast { text = (names[g.pawn] or "a pawn") .. ": " .. g.status .. " wore off", hide_after = hide }
  end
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
  local worn, gone = 0, {}
  dm.map.edit(step or "next turn", function(e, map)
    gone = map.tick(ids(ending))
    worn = #gone
    if new_round then e.round = (e.round or 1) + 1 end
    e.current = groups[nexti].key
  end)
  worn_toasts(gone)
  local who = groups[nexti].pawns[1].name
  dm.status((new_round and ("round " .. (d.round + 1) .. ": ") or "") .. who .. "'s turn"
    .. (worn > 0 and (" (" .. worn .. (worn == 1 and " status" or " statuses") .. " wore off)") or ""))
  tell("turn_changed")
end

local function end_combat()
  local d = data()
  if not d.active then return end
  local all = {}
  for _, p in ipairs(dm.map.pawns()) do all[#all + 1] = p.id end
  local worn, gone = 0, {}
  dm.map.edit("end combat", function(e, map)
    gone = map.clear_timed(all)
    worn = #gone
    e.active = nil
    e.round = nil
    e.current = nil
    e.pawns = nil -- a new fight, new initiative
  end)
  worn_toasts(gone)
  dm.status("combat ended" .. (worn > 0 and (": " .. worn .. (worn == 1 and " status" or " statuses") .. " wore off") or ""))
  tell("ended")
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
  if action == "hp" then
    local p = type(a.pawn) == "string" and find_pawn(a.pawn)
    if not p or p.hidden then return false, "that pawn is not on the map" end
    if not is_player(p) then return false, "that is not a player's pawn" end
    if type(a.value) ~= "number" then return false, "hp is a number" end
    if character_hp(p) then
      local pf = sheet_for(p.template)
      if pf and pf.set_hp(p.template, a.value) then return true end
      return false, "it can not change that character's hp"
    end
    if not select(2, health(data(), dm.campaign.data(), p)) then return false, "it has no max hp yet (the DM sets it)" end
    set_hp(p, a.value, player)
    return true
  end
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

  -- health on the pawns, during combat
  local badges = {}
  if d.active and dm.settings.get("health") then
    local camp = dm.campaign.data()
    for _, p in ipairs(dm.map.pawns()) do
      if not p.hidden then
        local hp, max, temp = health(d, camp, p)
        if hp then badges[p.id] = { text = tostring(hp) .. ((temp or 0) > 0 and ("+" .. temp) or ""), color = health_color(hp, max) } end
      end
    end
  end
  dm.map.badge(badges)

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

local function initiative_part(p)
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
end

-- the pawn menu: its health, and the max hp its type starts with
local function health_part(p)
    local d, camp = data(), dm.campaign.data()
    local hp, max, temp, from = health(d, camp, p)
    if from == "character" then
      local pf = sheet_for(p.template)
      return {
        { kind = "number", label = "hp (of " .. max .. ")", value = hp, min = 0, max = max, relative = true,
          on_change = function(v) if pf then pf.set_hp(p.template, v) end end },
        { kind = "text", text = "from the character sheet" .. ((temp or 0) > 0 and (" · " .. temp .. " temp") or ""), style = "muted" },
      }
    end
    if not dm.is_dm() then
      if not is_player(p) then return { { kind = "text", text = "the DM keeps its health", style = "muted" } } end
      if not hp then return { { kind = "text", text = "no max hp yet (the DM sets it)", style = "muted" } } end
      return { { kind = "number", label = "hp (of " .. max .. ")", value = hp, min = 0, max = max, relative = true,
        on_change = function(v) dm.send("hp", { pawn = p.id, value = v }) end } }
    end
    local own = health_of(d, p, camp)
    if p.hero then
      -- one of a kind: its own hp and max, kept with its type for every map
      local items = {}
      if hp then
        items[#items + 1] = { kind = "number", label = "hp (of " .. max .. ")", value = hp, min = 0, max = max, relative = true, on_change = function(v) set_hp(p, v) end }
      else
        items[#items + 1] = { kind = "text", text = "give " .. p.name .. " a max hp", style = "hint" }
      end
      items[#items + 1] = { kind = "number", label = "max", value = max or 0, min = 1, max = 9999,
        tip = "a hero keeps its health on every map, and when it is put down again",
        on_change = function(v) edit_health(p, "max", math.max(1, math.floor(v))) end }
      return items
    end
    local tname, tside = p.name, p.side
    for _, t in ipairs(dm.campaign.pawn_types()) do
      if t.id == p.template then tname, tside = t.name, t.side end
    end
    local tmax = type_max(camp, p.template)
    local items = {}
    if hp then
      items[#items + 1] = { kind = "number", label = "hp (of " .. max .. ")", value = hp, min = 0, max = max, relative = true, on_change = function(v) set_hp(p, v) end }
    else
      items[#items + 1] = { kind = "text", text = "give it a max hp: this pawn's, or every " .. tname .. "'s", style = "hint" }
    end
    items[#items + 1] = { kind = "row",
      { kind = "number", label = "this pawn's max", value = (own and own.max) or tmax or 0, min = 1, max = 9999,
        tip = "overrides its type's max hp, for this pawn only",
        on_change = function(v) edit_health(p, "max", math.max(1, math.floor(v))) end },
      { kind = "button", label = "use " .. tname .. "'s", style = "quiet", enabled = own ~= nil and own.max ~= nil,
        tip = "forget this pawn's own max", on_click = function() edit_health(p, "max", nil) end } }
    items[#items + 1] = { kind = "number", label = "every " .. tname .. "'s max", value = tmax or 0, min = 0, max = 9999,
      tip = "the max hp every pawn of this type starts with (0: none)",
      on_change = function(v) set_type_max(p.template, tname, tside, v >= 1 and math.floor(v) or nil) end }
    return items
end

-- one section (an addon has one): initiative, then health
dm.pawn_menu.section {
  title = "combat",
  build = function(p)
    local items = { { kind = "text", text = "initiative", style = "label" } }
    for _, x in ipairs(initiative_part(p)) do items[#items + 1] = x end
    items[#items + 1] = { kind = "text", text = "health", style = "label" }
    for _, x in ipairs(health_part(p)) do items[#items + 1] = x end
    return items
  end,
}

dm.settings.category {
  title = "combat",
  { kind = "section", label = "turns" },
  { kind = "text", key = "next_key", label = "next turn key", hint = "a key name like N, Space or F5. empty for none", default = "" },
  { kind = "toggle", key = "glow", label = "current turn glow", hint = "a glow behind the pawns whose turn it is", default = true },
  { kind = "color", key = "glow_color", label = "glow color", default = "#ffb020" },
  { kind = "section", label = "statuses" },
  { kind = "toggle", key = "worn_toast_hide", label = "hide wore off toasts after 10 s", hint = "off: a toast for a status wearing off stays until its ✕", default = false },
  { kind = "section", label = "health" },
  { kind = "toggle", key = "health", label = "health on pawns", hint = "each pawn's hp on it during combat, green to red", default = true },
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
-- ---- for other addons (a game): run a fight without the panel ----
if dm.is_dm() then
  dm.provide {
    -- start{ [pawn id] = initiative, ... }: those initiatives and combat on,
    -- one undo step. true, or false and why
    start = function(inits)
      if type(inits) ~= "table" then return false, "start needs { [pawn id] = initiative }" end
      if data().active then return false, "combat is already on" end
      local known = {}
      for _, p in ipairs(dm.map.pawns()) do if not p.hidden then known[p.id] = true end end
      local any = false
      for id, v in pairs(inits) do
        if not known[id] then return false, "no pawn players can see has the id " .. tostring(id) end
        if type(v) ~= "number" then return false, "initiatives are numbers" end
        any = true
      end
      if not any then return false, "no pawns to start with" end
      local set = {}
      for id, v in pairs(inits) do set[id] = { init = v } end
      local groups = order({ pawns = set })
      dm.map.edit("start combat", function(d)
        d.pawns = set
        d.active = true
        d.round = 1
        d.current = groups[1].key
      end)
      tell("started")
      tell("turn_changed")
      return true
    end,
    active = function() return data().active == true end,
    -- a pawn joins the fight going on, with this initiative
    join = function(id, init)
      if not data().active or type(init) ~= "number" then return false end
      local p = find_pawn(id)
      if not p or p.hidden then return false end
      dm.map.edit(p.name .. " joins the fight", function(d)
        d.pawns = d.pawns or {}
        d.pawns[id] = { init = init }
      end)
      return true
    end,
    turn = function() return turn_info() end,
    -- a pawn's initiative in the fight going on (nil: not in it)
    init = function(id)
      local d = data()
      if not d.active then return nil end
      return init_of(d, id)
    end,
    -- the current turn ends (statuses count down): the new turn
    end_turn = function() next_turn() return turn_info() end,
    stop = function() end_combat() return true end,
    -- a pawn's hp and max (nil when it has none)
    hp = function(id)
      local p = find_pawn(id)
      if not p then return nil end
      local hp, max = health(data(), dm.campaign.data(), p)
      return hp, max
    end,
    set_hp = function(id, value)
      local p = find_pawn(id)
      if not p or type(value) ~= "number" then return false end
      set_hp(p, value)
      return true
    end,
    -- a pawn type's max hp (nil: none set)
    type_max = function(type_id) return type_max(dm.campaign.data(), type_id) end,
    -- every pawn of a type starts with this max hp (nil: none)
    set_type_max = function(type_id, value)
      for _, t in ipairs(dm.campaign.pawn_types()) do
        if t.id == type_id then
          set_type_max(t.id, t.name, t.side, value and math.max(1, math.floor(value)) or nil)
          return true
        end
      end
      return false
    end,
    -- this pawn's own max hp (nil: its type's again); hp starts full
    set_max = function(id, value)
      local p = find_pawn(id)
      if not p then return false end
      edit_health(p, "max", value and math.max(1, math.floor(value)) or nil)
      return true
    end,
  }
end

dm.on("map_changed", draw)
dm.on("addons_changed", draw)
pcall(bind_key)
draw()
