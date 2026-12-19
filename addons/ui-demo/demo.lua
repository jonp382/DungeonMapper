-- ui demo (a reference for addon authors, see addons/README.md): every piece of the schema UI an addon can ask for. a plugin bar
-- button opens a panel, the panel lists the map's pawns, there is a settings
-- category and a section in the pawn menu. the "extra bar buttons" setting
-- adds buttons to show the » for ones that do not fit
local dm = ...

local panel = dm.panel { id = "demo", title = "ui demo", width = 270 }
local clicks, choice = 0, "two"
local draw, waves_text

local button = dm.bar.button {
  id = "demo", label = "ui demo", tip = "show or hide the demo panel",
  on_click = function() panel.toggle(); draw() end,
}

-- players ask the DM's copy of the addon to change things: dm.send on the
-- player's side, a player_action handler on the DM's. the DM's copy decides
-- and edits the map; players see the result in their copy of the map's data
local function wave()
  if dm.is_dm() then
    dm.map.edit("the DM waves", function(d) d.waves = (d.waves or 0) + 1; d.last = "the DM" end)
  elseif dm.send("wave") then
    dm.status("waved to the DM")
  end
end

waves_text = function()
  local d = dm.map.data()
  return (d.waves or 0) .. " waves" .. (d.last and (", last from " .. d.last) or "")
end

dm.on("player_action", function(player, action, data)
  if action ~= "wave" then return false, "it has no action " .. action end
  dm.map.edit(player .. " waves", function(d) d.waves = (d.waves or 0) + 1; d.last = player end)
  return true
end)

-- styled grid cells (CellStyle in addons/README.md): each cell says its own
-- look; drag one onto another to reorder them (on_move)
local styled = {
  { text = "corner", sub = "pay day", style = { corners = { bottom_right = "#f2c94c" } } },
  { text = "icons", sub = "anywhere", style = { icons = { { icon = "star", x = 0.85, y = 0.8, color = "#f2c94c" }, { icon = "skull", x = 0.15, y = 0.8, size = 10 } } } },
  { text = "lost", sub = "struck out", style = { fill = "#80808040", shapes = { { kind = "line", x1 = 0.08, y1 = 0.35, x2 = 0.92, y2 = 0.35, color = "#e05a50", width = 2, over = true } } } },
  { text = "dashed", sub = "hover me", style = { border = { color = "#8fd3ff", width = 2, dash = "dashed" }, hover = { fill = "#5ca9f2a0", corners = { top_left = "#ffffff" } } } },
  { text = "shapes", sub = "a bar", style = { shapes = { { kind = "rect", x = 0, y = 0.9, w = 0.6, h = 0.1, color = "#62c66e" }, { kind = "circle", x = 0.78, y = 0.12, w = 0.14, h = 0.3, color = "#e8934a", filled = false, width = 2 } } } },
  { text = "center", sub = "aligned", style = { text_align = "center", fill = "#a98af2" } },
}

-- the map itself (API 1.3): read it, build on it, copy between maps
local function map_summary()
  local m = dm.map.read{ kinds = { "floor", "doors", "stairs", "labels", "objects" } }
  if not m.kind then return "no map" end
  return #(m.floor or {}) .. " floor cells · " .. #dm.map.rooms() .. " rooms · " .. #m.doors .. " doors · "
    .. #m.stairs .. " stairs · " .. #m.labels .. " labels · " .. #m.objects .. " objects (" .. m.kind .. " map)"
end

local function maps_summary()
  local names = {}
  for _, m in ipairs(dm.maps.list()) do names[#names + 1] = m.name .. (m.open and " (open)" or "") end
  return "maps: " .. table.concat(names, ", ")
end

-- a build that is refused changes nothing and raises an error: pcall turns it
-- into a status line instead of switching the addon off
local function try_build(what, fn)
  local ok, err = pcall(fn)
  if not ok then dm.status(what .. ": " .. tostring(err), "error")
  elseif err == false then dm.status(what .. ": only the DM changes the map", "warning") end
end

local function number_rooms()
  try_build("number rooms", function()
    return dm.map.build("number the rooms", function(b)
      for i, r in ipairs(dm.map.rooms()) do
        b.label{ x = r.x0, y = r.y0, text = tostring(i), hidden = false }
      end
    end)
  end)
end

-- a 4 x 3 room east of everything, a corridor to it, a door into it
local function dig_room()
  try_build("dig a room", function()
    return dm.map.build("dig a room", function(b)
      local box = dm.map.bounds() or { x0 = 0, y0 = 0, x1 = -3, y1 = 0 }
      local x, y = box.x1 + 4, box.y0
      b.room(x, y, x + 3, y + 2)
      b.floor(x - 3, y + 1, x - 1, y + 1)
      b.wall(x - 3, y + 1, "n"); b.wall(x - 3, y + 1, "s"); b.wall(x - 2, y + 1, "n"); b.wall(x - 2, y + 1, "s")
      b.wall(x - 1, y + 1, "n"); b.wall(x - 1, y + 1, "s")
      b.door(x, y + 1, "w", { state = "closed", hidden = false })
      -- the corridor's west end: a door when floor is right next to it, else a wall
      if dm.map.is_floor(x - 4, y + 1) then b.door(x - 3, y + 1, "w", { hidden = false }) else b.wall(x - 3, y + 1, "w") end
      b.stair(x + 3, y + 2, "down")
    end)
  end)
end

-- room 1 onto a new map four times: as it is, turned 90, mirrored, both
local function copy_room()
  local rooms = dm.map.rooms()
  if #rooms == 0 then dm.status("copy room 1: this map has no rooms", "warning") return end
  local r = rooms[1]
  local here
  for _, m in ipairs(dm.maps.list()) do if m.open then here = m.id end end
  local new, why = dm.maps.create{ name = "copies of room 1" }
  if not new then dm.status("copy room 1: " .. why, "warning") return end
  local w, h = r.x1 - r.x0 + 1, r.y1 - r.y0 + 1
  -- room: only that room's cells, its walls and doors and what stands in it,
  -- nothing of the rooms around it (area = { x0, y0, x1, y1 } copies a rectangle)
  local room = { x = r.cells[1].x, y = r.cells[1].y }
  try_build("copy room 1", function()
    return dm.maps.build(new, "copy room 1", function(b)
      b.stamp{ from = here, room = room, x = 0, y = 0 }
      b.stamp{ from = here, room = room, x = w + 4, y = 0, rotate = 90 }
      b.stamp{ from = here, room = room, x = 0, y = math.max(w, h) + 4, mirror = "x" }
      b.stamp{ from = here, room = room, x = w + 4, y = math.max(w, h) + 4, mirror = "x", rotate = 90 }
      b.label{ x = 0, y = -2, w = 8, text = "as is · turned · mirrored · both", hidden = false }
    end)
  end)
  dm.maps.open(new)
end

function draw()
  local items = {}
  for i, p in ipairs(dm.map.pawns()) do
    items[#items + 1] = {
      text = p.name ~= "" and p.name or "pawn",
      sub = p.side .. " · " .. p.x .. "," .. p.y .. (#p.statuses > 0 and (" · " .. table.concat(p.statuses, ", ")) or ""),
      pawn = p.id, active = i == 1, dim = p.hidden,
      right = { { kind = "button", label = "+", tip = "count a click", on_click = function() clicks = clicks + 1; draw() end } },
    }
  end
  panel.set {
    { kind = "section", title = "pieces", description = "what an addon can show" },
    { kind = "text", text = "clicked " .. clicks .. " times" },
    { kind = "row",
      { kind = "button", label = "click", style = "primary", on_click = function() clicks = clicks + 1; draw() end },
      { kind = "button", label = "reset", on_click = function() clicks = 0; draw() end },
      { kind = "button", label = "no", style = "danger", on_click = function() dm.status("the danger button", "warning") end } },
    { kind = "toggle", label = "an odd number of clicks", value = clicks % 2 == 1,
      on_change = function(v) dm.status("toggle " .. tostring(v)) end },
    { kind = "number", label = "clicks", value = clicks, min = 0, max = 99,
      on_change = function(v) clicks = v; draw() end },
    { kind = "choice", label = "a choice", options = { "one", "two", "three" }, value = choice,
      on_change = function(v) choice = v; draw() end },
    { kind = "textbox", label = "a text", placeholder = "type, then enter",
      on_change = function(t) dm.status("typed: " .. t) end },
    { kind = "section", title = "styled cells", description = "each cell's look is its own; drag one onto another to reorder" },
    { kind = "grid", columns = 3, cell_style = { selected_border = { color = "#f2c94c", width = 2 } }, items = styled,
      on_move = function(from, to)
        local cell = table.remove(styled, from)
        table.insert(styled, to, cell)
        draw()
      end },
    { kind = "divider" },
    { kind = "section", title = "players to the DM", description = "a player's wave goes to the DM's copy of this addon, which keeps it in the map" },
    { kind = "row",
      { kind = "button", label = "wave", on_click = wave },
      { kind = "text", text = waves_text(), style = "muted" } },
    { kind = "divider" },
    { kind = "section", title = "the map", description = "dm.map.read, dm.map.build and dm.maps (API 1.3). each change is one undo step" },
    { kind = "text", text = map_summary(), style = "muted" },
    { kind = "text", text = maps_summary(), style = "muted" },
    { kind = "row",
      { kind = "button", label = "number rooms", tip = "a label with its number in each room's top left cell", on_click = number_rooms },
      { kind = "button", label = "dig a room", tip = "a room east of everything, with a corridor, a door and a stair", on_click = dig_room } },
    { kind = "button", label = "copy room 1 to a new map", tip = "a new map with room 1 four times: as it is, turned, mirrored, both", on_click = copy_room },
    { kind = "divider" },
    { kind = "section", title = "pawns on this map", description = "click one to find it" },
    { kind = "list", items = items, empty = "no pawns on this map" },
  }
  button.set { active = panel.shown() }
end

dm.on("map_changed", draw)
draw()

dm.settings.category {
  title = "ui demo",
  { kind = "section", label = "the demo" },
  { kind = "toggle", key = "loud", label = "say when the map changes", hint = "a status line on every map change", default = false },
  { kind = "number", key = "extra", label = "extra bar buttons", hint = "to see the » when they do not fit", default = 6, min = 0, max = 30 },
  { kind = "choice", key = "mood", label = "mood", options = { "calm", "busy" }, default = "calm" },
  { kind = "color", key = "tint", label = "tint", default = "#ffb020" },
  { kind = "text", key = "name", label = "name", default = "demo" },
}

local extras = {}
local function make_extras()
  for _, b in ipairs(extras) do b.remove() end
  extras = {}
  for i = 1, dm.settings.get("extra") do
    extras[i] = dm.bar.button { label = "extra " .. i, on_click = function() dm.status("extra " .. i .. " clicked") end }
  end
end
make_extras()

dm.on("setting_changed", function(key, value)
  dm.status("ui demo: " .. key .. " is now " .. tostring(value))
  if key == "extra" then make_extras() end
end)
dm.on("map_changed", function()
  if dm.settings.get("loud") then dm.status("ui demo: the map changed") end
end)

dm.pawn_menu.section {
  title = "ui demo",
  build = function(p)
    return {
      { kind = "text", text = p.name .. " has " .. #p.statuses .. " statuses", style = "muted" },
      { kind = "button", label = "say hi", on_click = function() dm.status("hi " .. p.name) end },
    }
  end,
}
