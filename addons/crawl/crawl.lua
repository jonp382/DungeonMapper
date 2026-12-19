-- dungeon crawl (agent/Agent.md "Dungeon Crawl Game Design"), part 1: a run.
-- "new run" makes a dungeon with the dungeon generator, turns sight fog on,
-- puts the party (the campaign's Player heroes) in room 1 and fills the other
-- rooms with monsters and chests by depth. later parts: exploring (traps,
-- chests), fights, the portal down, XP and levels.
--
-- campaign data (this addon's part):
--   settings = { rooms, radius, own_view, party = { [type id] = false } (left out: in) }
--   types[monster key] = pawn type id (made the first time a run needs it)
--   chest_type = object type id
--   run = { depth, map } (the run's current map)
-- map data: depth; dm.monsters[pawn id] = monster key; dm.chests[object id] = { tier }
local dm = ...

local function gen() return dm.addon("dungeon-gen") end
local function combat() return dm.addon("combat") end

-- ---- the monsters: hp, armour class, attack bonus, damage, xp; cost is
-- what one takes of a room's budget, from / to the depths it lives at ----
local MONSTERS = {
  { key = "rat", name = "Giant Rat", hp = 4, ac = 11, attack = 2, damage = "1d4", xp = 5, cost = 1, from = 1, to = 3 },
  { key = "kobold", name = "Kobold", hp = 5, ac = 12, attack = 3, damage = "1d4", xp = 8, cost = 1, from = 1, to = 4 },
  { key = "goblin", name = "Goblin", hp = 7, ac = 13, attack = 3, damage = "1d6", xp = 12, cost = 2, from = 1, to = 5 },
  { key = "skeleton", name = "Skeleton", hp = 10, ac = 12, attack = 3, damage = "1d6", xp = 15, cost = 2, from = 1, to = 6 },
  { key = "zombie", name = "Zombie", hp = 16, ac = 9, attack = 3, damage = "1d8", xp = 18, cost = 3, from = 2, to = 7 },
  { key = "orc", name = "Orc", hp = 15, ac = 13, attack = 4, damage = "1d8+1", xp = 25, cost = 3, from = 2, to = 8 },
  { key = "ghoul", name = "Ghoul", hp = 22, ac = 13, attack = 4, damage = "2d4", xp = 40, cost = 4, from = 3 },
  { key = "bugbear", name = "Bugbear", hp = 27, ac = 15, attack = 5, damage = "2d6", xp = 60, cost = 5, from = 4 },
  { key = "ogre", name = "Ogre", hp = 45, ac = 11, attack = 6, damage = "2d8", xp = 100, cost = 7, from = 5 },
  { key = "wraith", name = "Wraith", hp = 40, ac = 14, attack = 6, damage = "2d6+2", xp = 150, cost = 8, from = 6 },
}
local BY_KEY = {}
for _, m in ipairs(MONSTERS) do BY_KEY[m.key] = m end

local function lives_at(m, depth) return depth >= m.from and (not m.to or depth <= m.to) end

-- ---- settings ----

local function settings()
  local s = dm.campaign.data().settings or {}
  return {
    rooms = s.rooms or 9,
    radius = s.radius or 30,
    own_view = s.own_view == true,
    party = s.party or {},
  }
end

local function set(field, value, step)
  dm.campaign.edit(step, function(c)
    c.settings = c.settings or {}
    c.settings[field] = value
  end)
end

-- the heroes who go: the campaign's Player heroes, less any left out
local function heroes()
  local list = {}
  for _, t in ipairs(dm.campaign.pawn_types()) do
    if t.side == "Player" and t.hero then list[#list + 1] = t end
  end
  table.sort(list, function(a, b) return a.name < b.name end)
  return list
end

local function party()
  local out, s = {}, settings()
  for _, t in ipairs(heroes()) do
    if s.party[t.id] ~= false then out[#out + 1] = t end
  end
  return out
end

-- ---- the types a run needs: a pawn type per monster, the chest object ----

local function type_exists(id)
  for _, t in ipairs(dm.campaign.pawn_types()) do if t.id == id then return true end end
  return false
end

local function monster_type(m)
  local c = dm.campaign.data()
  local id = c.types and c.types[m.key]
  if id and type_exists(id) then return id end
  id = dm.campaign.add_pawn_type { name = m.name, side = "Enemy" }
  if not id then return nil end
  dm.campaign.edit("crawl: " .. m.name .. " pawn type", function(d)
    d.types = d.types or {}
    d.types[m.key] = id
  end)
  local cb = combat()
  if cb then cb.set_type_max(id, m.hp) end
  return id
end

local function chest_type()
  local c = dm.campaign.data()
  for _, t in ipairs(dm.campaign.object_types()) do
    if t.id == c.chest_type then return t.id end
  end
  local id = dm.campaign.add_object_type { name = "Chest", color = "#8a5a2b", border = "#e0b040" }
  if not id then return nil end
  dm.campaign.edit("crawl: chest object type", function(d) d.chest_type = id end)
  return id
end

-- ---- filling the rooms ----

local function shuffle(list)
  for i = #list, 2, -1 do
    local j = math.random(1, i)
    list[i], list[j] = list[j], list[i]
  end
  return list
end

-- a room's cells, nearest its middle first (ties at random)
local function by_middle(room)
  local cx, cy = (room.x0 + room.x1) / 2, (room.y0 + room.y1) / 2
  local cells = shuffle({ table.unpack(room.cells) })
  local d = {}
  for _, c in ipairs(cells) do d[c] = (c.x - cx) ^ 2 + (c.y - cy) ^ 2 end
  table.sort(cells, function(a, b) return d[a] < d[b] end)
  return cells
end

-- the monsters for one room: spend the budget on ones that live at this depth
local function pick_monsters(budget, depth, room_cells)
  local out = {}
  local cap = math.max(1, math.floor(room_cells / 3))
  local tries = 0
  while budget > 0 and #out < cap and tries < 50 do
    tries = tries + 1
    local fits = {}
    for _, m in ipairs(MONSTERS) do
      if lives_at(m, depth) and m.cost <= budget then fits[#fits + 1] = m end
    end
    if #fits == 0 then break end
    local m = fits[math.random(1, #fits)]
    out[#out + 1] = m
    budget = budget - m.cost
  end
  return out
end

-- what goes in each room after the first: monsters (a quarter of the rooms
-- empty, the last room double), a chest in some (always in the last)
local function plan(rooms, depth)
  local out = {}
  for n = 2, #rooms do
    local r = rooms[n]
    local last = n == #rooms
    local p = { monsters = {}, chest = last or math.random() < 0.3 }
    if last or math.random() >= 0.25 then
      local budget = depth + math.random(0, 2) + math.floor(#r.cells / 15)
      if last then budget = budget * 2 end
      p.monsters = pick_monsters(budget, depth, #r.cells)
    end
    out[n] = p
  end
  return out
end

-- ---- a run ----

local function new_run(depth)
  depth = depth or 1
  local s = settings()
  local team = party()
  if #team == 0 then
    dm.status("crawl: the party is empty: add Player hero pawn types (the pawn panel) or tick some in the crawl panel", "warning")
    return false
  end
  local chest = chest_type()
  if not chest then dm.status("crawl: could not make the chest object type", "error") return false end
  local types = {}
  for _, m in ipairs(MONSTERS) do
    if lives_at(m, depth) then
      types[m.key] = monster_type(m)
      if not types[m.key] then dm.status("crawl: could not make the " .. m.name .. " pawn type", "error") return false end
    end
  end
  local d, why = gen().make { rooms = s.rooms + depth - 1, name = "crawl depth " .. depth, stairs = false, numbers = true }
  if not d then dm.status("crawl: " .. tostring(why), "error") return false end
  local fill = plan(d.rooms, depth)
  local monsters, chests = {}, {}
  local ok, err = pcall(dm.maps.build, d.map, "crawl: depth " .. depth, function(b)
    b.fog { radius = s.radius, own_view = s.own_view }
    -- the party in the middle of room 1
    local start = by_middle(d.rooms[1])
    for i, t in ipairs(team) do
      local c = start[i]
      if not c then break end
      b.pawn { type = t.id, x = c.x, y = c.y, hidden = false }
    end
    for n = 2, #d.rooms do
      local cells = shuffle({ table.unpack(d.rooms[n].cells) })
      local used = 0
      for _, m in ipairs(fill[n].monsters) do
        used = used + 1
        local c = cells[used]
        if not c then break end
        local id = b.pawn { type = types[m.key], x = c.x, y = c.y, hidden = false }
        monsters[id] = m.key
      end
      if fill[n].chest and cells[used + 1] then
        local c = cells[used + 1]
        local id = b.object { type = chest, x = c.x, y = c.y, hidden = false }
        chests[id] = { tier = depth }
      end
    end
    b.set_data { depth = depth, dm = { monsters = monsters, chests = chests } }
  end)
  if not ok then dm.status("crawl: " .. tostring(err), "error") return false end
  dm.campaign.edit("crawl: depth " .. depth, function(c) c.run = { depth = depth, map = d.map } end)
  dm.maps.open(d.map)
  local nm, nc = 0, 0
  for _ in pairs(monsters) do nm = nm + 1 end
  for _ in pairs(chests) do nc = nc + 1 end
  dm.status("crawl: depth " .. depth .. ", " .. #d.rooms .. " rooms, " .. nm .. " monsters, " .. nc .. " chests", "success")
  return true
end

-- ---- the panel ----

local panel = dm.panel { id = "crawl", title = "dungeon crawl", width = 300 }
local redraw
local button
if dm.is_dm() then
  button = dm.bar.button { id = "crawl", label = "crawl", tip = "the dungeon crawl game", on_click = function() panel.toggle(); redraw() end }
end

-- what is left on the run's map (when it is open)
local function run_text()
  local run = dm.campaign.data().run
  if not run then return "no run yet" end
  local here
  for _, m in ipairs(dm.maps.list()) do if m.id == run.map then here = m end end
  if not here then return "the run's map is gone: start a new run" end
  if not here.open then return "depth " .. run.depth .. " (open \"" .. here.name .. "\" to play)" end
  local d = dm.map.data()
  local alive, chests = 0, 0
  local on = {}
  for _, p in ipairs(dm.map.pawns()) do on[p.id] = true end
  for id in pairs((d.dm or {}).monsters or {}) do if on[id] then alive = alive + 1 end end
  for _ in pairs((d.dm or {}).chests or {}) do chests = chests + 1 end
  return "depth " .. run.depth .. ": " .. alive .. " monsters left, " .. chests .. " chests"
end

function redraw()
  if not panel.shown() then if button then button.set { active = false } end return end
  local s = settings()
  local rows = {}
  for _, t in ipairs(heroes()) do
    rows[#rows + 1] = { kind = "toggle", label = t.name, value = s.party[t.id] ~= false,
      on_change = function(v)
        dm.campaign.edit("crawl: " .. t.name .. (v and " joins the party" or " stays behind"), function(c)
          c.settings = c.settings or {}
          c.settings.party = c.settings.party or {}
          c.settings.party[t.id] = (not v) and false or nil
        end)
        redraw()
      end }
  end
  if #rows == 0 then rows[1] = { kind = "text", style = "muted", text = "no Player heroes yet: add some in the pawn panel (side Player, hero)" } end
  local ui = {
    { kind = "section", title = "the run" },
    { kind = "text", text = run_text() },
    { kind = "button", label = "new run", style = "primary", slow = true,
      tip = "a new dungeon at depth 1: the party in room 1, monsters and chests in the others", on_click = function() new_run(1); redraw() end },
    { kind = "section", title = "the party", description = "the campaign's Player heroes; untick one to leave them behind" },
  }
  for _, r in ipairs(rows) do ui[#ui + 1] = r end
  for _, r in ipairs {
    { kind = "section", title = "the dungeon" },
    { kind = "number", label = "rooms at depth 1", value = s.rooms, min = 4, max = 40,
      tip = "one more each depth down", on_change = function(v) set("rooms", math.floor(v), "crawl: " .. math.floor(v) .. " rooms") redraw() end },
    { kind = "number", label = "light radius (ft)", value = s.radius, min = 0, max = 240,
      tip = "how far the heroes see; 0: as far as walls allow", on_change = function(v) set("radius", math.floor(v), "crawl: light radius " .. math.floor(v)) redraw() end },
    { kind = "toggle", label = "each player sees only their own heroes", value = s.own_view,
      tip = "harder: players share nothing they see. off: the party shares one view", on_change = function(v) set("own_view", v, "crawl: " .. (v and "own view" or "shared view")) redraw() end },
  } do ui[#ui + 1] = r end
  panel.set(ui)
  if button then button.set { active = true } end
end

dm.on("map_changed", redraw)
dm.on("addons_changed", redraw)

if dm.is_dm() then dm.provide { new_run = function(depth) return new_run(depth) end } end

redraw()
