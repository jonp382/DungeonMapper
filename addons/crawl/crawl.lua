-- dungeon crawl (agent/Agent.md "Dungeon Crawl Game Design").
-- part 1, a run: "new run" makes a dungeon with the dungeon generator, turns
-- sight fog on, puts the party (the campaign's Player heroes) in room 1 and
-- fills the other rooms with monsters, chests and hidden traps by depth.
-- part 2, exploring: a hero that moves may spot a hidden trap it sees within
-- 10 ft; stepping on one not spotted sets it off (a save, else damage). a
-- hero that ends next to a chest opens it: gold and potions, into its
-- inventory (the inventory addon) or the party's stash. what happens goes in
-- a log everyone sees in a strip; rolls go to the dice log when it is on.
-- later parts: fights, the portal down, XP and levels.
--
-- campaign data (this addon's part):
--   settings = { rooms, radius, own_view, party = { [type id] = false } (left out: in) }
--   types[monster key] = pawn type id (made the first time a run needs it)
--   chest_type = object type id
--   run = { depth, map } (the run's current map)
--   stash = { gold, items = { name = qty } } (loot when the inventory addon is off)
-- map data: depth; log = { latest lines } (everyone);
--   dm.monsters[pawn id] = monster key; dm.chests[object id] = { tier };
--   dm.traps[object id] = { kind, spotted, sprung, looked = { [type id] = true } }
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

-- traps: the damage they do, and from which depth
local TRAPS = {
  { key = "pit", name = "pit", hits = "falls into a pit", damage = "1d6", from = 1 },
  { key = "darts", name = "dart trap", hits = "is hit by darts", damage = "1d4+1", from = 1 },
  { key = "blade", name = "swinging blade", hits = "is cut by a swinging blade", damage = "2d6", from = 3 },
  { key = "fire", name = "fire jet", hits = "is burned by a jet of fire", damage = "3d6", from = 5 },
}
local TRAP_BY_KEY = {}
for _, t in ipairs(TRAPS) do TRAP_BY_KEY[t.key] = t end
local SPOT_DC = 13
local HERO_HP = 12 -- a hero's max hp when it has none yet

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

-- an object type the game uses, made the first time (kept under field)
local function object_type(field, spec)
  local c = dm.campaign.data()
  for _, t in ipairs(dm.campaign.object_types()) do
    if t.id == c[field] then return t.id end
  end
  local id = dm.campaign.add_object_type(spec)
  if not id then return nil end
  dm.campaign.edit("crawl: " .. spec.name .. " object type", function(d) d[field] = id end)
  return id
end
local function chest_type() return object_type("chest_type", { name = "Chest", color = "#8a5a2b", border = "#e0b040" }) end
local function open_chest_type() return object_type("open_chest_type", { name = "Open chest", color = "#4a3a2a", border = "#7a6a50" }) end
local function trap_type() return object_type("trap_type", { name = "Trap", color = "#7a1f1f", border = "#ff5040", caption = true }) end

-- ---- dice: through the dice addon (logged for everyone) when it is on ----

local function roll(expr, what)
  local d = dm.addon("dice")
  if d then
    local total = d.roll(expr, what)
    if total then return total end
  end
  local n, sides, plus = string.match(expr, "^(%d*)d(%d+)([%+%-]?%d*)$")
  local total = tonumber(plus) or 0
  for _ = 1, tonumber(n) or 1 do total = total + math.random(1, tonumber(sides)) end
  return total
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
    local p = { monsters = {}, chest = last or math.random() < 0.3, trap = not last and math.random() < 0.3 }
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
  local chest, trap = chest_type(), trap_type()
  if not chest or not trap then dm.status("crawl: could not make the chest and trap object types", "error") return false end
  local traps_here = {}
  for _, t in ipairs(TRAPS) do if depth >= t.from then traps_here[#traps_here + 1] = t end end
  -- heroes with no hp yet get some
  local cb = combat()
  for _, t in ipairs(team) do
    if not cb.type_max(t.id) then cb.set_type_max(t.id, HERO_HP) end
  end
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
  local monsters, chests, traps = {}, {}, {}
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
        used = used + 1
        local c = cells[used]
        local id = b.object { type = chest, x = c.x, y = c.y, hidden = false }
        chests[id] = { tier = depth }
      end
      if fill[n].trap and cells[used + 1] then
        used = used + 1
        local c = cells[used]
        local t = traps_here[math.random(1, #traps_here)]
        local id = b.object { type = trap, x = c.x, y = c.y, hidden = true, name = t.name }
        traps[id] = { kind = t.key }
      end
    end
    b.set_data { depth = depth, log = { "depth " .. depth .. ": the party steps into the dark" }, dm = { monsters = monsters, chests = chests, traps = traps } }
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

-- ---- exploring: traps and chests, as heroes move ----

local function cheb(a, b) return math.max(math.abs(a.x - b.x), math.abs(a.y - b.y)) end

-- the run's map is the open one (the DM's app)
local function on_run_map()
  local run = dm.campaign.data().run
  if not run or not dm.is_dm() then return false end
  for _, m in ipairs(dm.maps.list()) do if m.id == run.map then return m.open end end
  return false
end

local function party_type(template)
  for _, t in ipairs(party()) do if t.id == template then return t end end
end

-- gives loot to a hero: the inventory addon when it is on, else the stash
local function give(hero, gold, items)
  local inv = dm.addon("inventory")
  if inv then
    local key = inv.key_of_type(hero.template)
    local h = inv.holder(key)
    local cur = (inv.config().currencies or { "gp" })[1]
    if gold > 0 then inv.set_money(key, cur, ((h and h.money and h.money[cur]) or 0) + gold) end
    for name, qty in pairs(items) do inv.add(key, { name = name, qty = qty, group = "loot" }) end
    return
  end
  dm.campaign.edit("crawl: " .. hero.name .. " stashes the loot", function(c)
    c.stash = c.stash or { gold = 0, items = {} }
    c.stash.gold = (c.stash.gold or 0) + gold
    c.stash.items = c.stash.items or {}
    for name, qty in pairs(items) do c.stash.items[name] = (c.stash.items[name] or 0) + qty end
  end)
end

local function loot(tier)
  local gold = roll(tier .. "d10", "chest gold") + 5 * tier
  local items = {}
  if math.random() < 0.35 then items["Potion of Healing"] = 1 end
  if tier >= 3 and math.random() < 0.2 then items["Gem"] = 1 end
  return gold, items
end

local function item_text(items)
  local parts = {}
  for name, qty in pairs(items) do parts[#parts + 1] = (qty > 1 and (qty .. " x ") or "") .. name end
  table.sort(parts)
  return table.concat(parts, ", ")
end

-- what one hero's move does; returns the lines for the log
local function explore(hero)
  local d = dm.map.data()
  local secret = d.dm or {}
  local objects = {}
  for _, o in ipairs(dm.map.read { kinds = { "objects" } }.objects) do objects[o.id] = o end
  local lines, changes = {}, {}
  local here = { x = hero.x, y = hero.y }
  local cb = combat()

  -- a trap under it, not spotted: a save, else damage
  for id, t in pairs(secret.traps or {}) do
    local o = objects[id]
    if o and not t.sprung and not t.spotted and o.x == here.x and o.y == here.y then
      local kind = TRAP_BY_KEY[t.kind] or TRAPS[1]
      local dc = 12 + math.floor(((d.depth or 1) - 1) / 2)
      local save = roll("1d20", hero.name .. " dodges the " .. kind.name)
      changes[#changes + 1] = { trap = id, sprung = true }
      if save >= dc then
        lines[#lines + 1] = hero.name .. " sets off a " .. kind.name .. " and jumps clear"
      else
        local dmg = roll(kind.damage, kind.name .. " damage to " .. hero.name)
        local hp = cb.hp(hero.id)
        if hp then cb.set_hp(hero.id, hp - dmg) end
        local left = hp and math.max(0, hp - dmg)
        lines[#lines + 1] = hero.name .. " " .. kind.hits .. ": " .. dmg .. " damage" .. (left == 0 and (", " .. hero.name .. " is down") or "")
      end
    end
  end
  -- traps it sees within 10 ft, looked for once each
  for id, t in pairs(secret.traps or {}) do
    local o = objects[id]
    if o and not t.sprung and not t.spotted and not (t.looked or {})[hero.template]
        and cheb(o, here) <= 2 and not (o.x == here.x and o.y == here.y) and dm.map.sees(here, o) then
      local spot = roll("1d20", hero.name .. " looks for traps")
      changes[#changes + 1] = { trap = id, looked = hero.template, spotted = spot >= SPOT_DC }
      if spot >= SPOT_DC then
        lines[#lines + 1] = hero.name .. " spots a " .. ((TRAP_BY_KEY[t.kind] or TRAPS[1]).name)
      end
    end
  end
  -- a chest next to it
  for id, c in pairs(secret.chests or {}) do
    local o = objects[id]
    if o and not c.opened and cheb(o, here) <= 1 then
      local gold, items = loot(c.tier or d.depth or 1)
      give(hero, gold, items)
      local got = item_text(items)
      lines[#lines + 1] = hero.name .. " opens a chest: " .. gold .. " gold" .. (got ~= "" and (", " .. got) or "")
      changes[#changes + 1] = { chest = id }
    end
  end
  if #changes == 0 and #lines == 0 then return end

  local open_type = open_chest_type()
  dm.map.build("crawl: " .. (lines[1] or (hero.name .. " looks around")), function(b)
    local data = b.data()
    data.dm = data.dm or {}
    local traps, chests = data.dm.traps or {}, data.dm.chests or {}
    for _, ch in ipairs(changes) do
      if ch.trap and traps[ch.trap] then
        local t = traps[ch.trap]
        local o = objects[ch.trap]
        if ch.looked then t.looked = t.looked or {}; t.looked[ch.looked] = true end
        if ch.spotted or ch.sprung then
          if ch.spotted then t.spotted = true end
          if ch.sprung then t.sprung = true end
          -- shown to players from now on
          b.remove(ch.trap)
          local nid = b.object { type = o.type, x = o.x, y = o.y, hidden = false, name = (ch.sprung and "sprung " or "") .. (o.name or "trap") }
          traps[nid] = t
          traps[ch.trap] = nil
        end
      elseif ch.chest and chests[ch.chest] then
        local o = objects[ch.chest]
        b.remove(ch.chest)
        local nid = b.object { type = open_type, x = o.x, y = o.y, hidden = false }
        local c = chests[ch.chest]
        c.opened = true
        chests[nid] = c
        chests[ch.chest] = nil
      end
    end
    data.dm.traps, data.dm.chests = traps, chests
    data.log = data.log or {}
    for _, l in ipairs(lines) do table.insert(data.log, l) end
    while #data.log > 8 do table.remove(data.log, 1) end
    b.set_data(data)
  end)
end

dm.on("pawn_moved", function(p)
  if not p.hero or p.side ~= "Player" or not party_type(p.template) or not on_run_map() then return end
  explore(p)
end)

-- the log: everyone sees the latest lines in a strip on the run's map
local strip = dm.strip { id = "crawl" }
local function draw_strip()
  local log = dm.map.data().log
  if not log or #log == 0 then strip.hide() return end
  local items = {}
  for i = math.max(1, #log - 2), #log do
    local line = { kind = "text", text = log[i] }
    if i < #log then line.style = "muted" end
    items[#items + 1] = line
  end
  strip.set(items)
  strip.show()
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

dm.on("map_changed", function() draw_strip() redraw() end)
dm.on("addons_changed", redraw)

if dm.is_dm() then dm.provide { new_run = function(depth) return new_run(depth) end } end

draw_strip()
redraw()
