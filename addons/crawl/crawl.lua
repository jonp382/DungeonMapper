-- dungeon crawl (agent/Agent.md "Dungeon Crawl Game Design").
-- part 1, a run: "new run" makes a dungeon with the dungeon generator, turns
-- sight fog on, puts the party (the campaign's Player heroes) in room 1 and
-- fills the other rooms with monsters, chests and hidden traps by depth.
-- part 2, exploring: a hero that moves may spot a hidden trap it sees within
-- 10 ft; stepping on one not spotted sets it off (a save, else damage). a
-- hero that ends next to a chest opens it: gold and potions, into its
-- inventory (the inventory addon) or the party's stash. what happens goes in
-- a log everyone sees in a strip; rolls go to the dice log when it is on.
-- part 3, fights: when a monster sees a hero (60 ft, walls and closed doors
-- block) combat starts: every party hero and every monster that sees one roll
-- a d20 for initiative; monsters that see a hero later join. on a monster's
-- turn it walks (30 ft) toward the nearest standing hero and attacks when next
-- to it: d20 + attack against the hero's AC, damage to its hp. on a hero's
-- turn its player picks "attack" in a monster's pawn menu (once a turn, next
-- to it). a monster at 0 hp is slain (its XP to the hero); the fight ends when
-- no monster in it is left, or every hero is down.
-- moving: a player's hero walks only where its route goes (no walls, no
-- closed or locked doors: open a door first, from the strip or the hero's
-- menu, standing next to it). in a fight a hero moves only on its turn, up to
-- the move setting (30 ft) a turn. a hero that comes near a secret door may
-- find it. the strip has buttons for what your heroes can do: attack a
-- monster next to it, open a door. the DM moves pawns freely.
-- part 4, the portal: when the monsters of the last room are gone a portal
-- opens there. a hero next to it (out of a fight) steps through: the whole
-- party drops into room 1 of a new, harder dungeon (depth + 1), hp kept.
-- the DM's panel has test tools: hero stats, heal, open the portal, go down.
-- part 5, levels and potions: XP from kills (every party hero gets a kill's
-- XP in full) raises a hero's level (100,
-- 300, 600, 1000... XP): each level its class's hp, attack and initiative
-- gains (rules.json; no class: +1d8 max hp and +1 attack).
-- a hero drinks a Potion of Healing (from its inventory, or the party's
-- stash) from its own pawn menu: 2d4+2 hp (rules.json); in a fight on its turn, instead
-- of attacking.
-- "new run" starts over: the party back to level 1, full hp, no loot.
-- classes (Fighter, Rogue, Cleric) are gear: each starts a run with its kit
-- and uses only its weapon groups and armour (Rogue: light blades, light
-- armour, an off-hand attack at -2 after its attack; Cleric: blunt);
-- a hero's AC is its body armour's (else the base AC) plus a shield (not
-- with a two-handed weapon), its attack and damage its best weapon's (plus
-- class and level). a Rogue's sneak attack adds dice against a monster that
-- acts after it. chests hold gear from its starting depth, maybe enchanted
-- (any item: "Longsword +2"). all the numbers are in rules.json.
-- resting (a hero's own menu, twice a depth, out of fights with no monster in
-- sight): each hero heals half its max hp (a Fighter all), downed ones get up; 1 in 6 a wandering
-- monster comes first (the party acts first; the rest heals after that fight).
-- hp changes float over the pawn on every app (combat text), rests in a toast.
-- a hero's own menu equips found gear outside fights (what its class can use;
-- body armour and a shield take the worn one's place) and puts away what it can't.
-- part 6, host modes: the host is the DM (sees everything), or plays: the
-- map shows only what the host's heroes see and the host moves them as a
-- player (dm.set_host_plays). the party list says who plays each hero; the
-- host takes theirs there.
--
-- campaign data (this addon's part):
--   settings = { rooms, radius, own_view, move (ft a hero moves a turn in a fight),
--     party = { [type id] = false } (left out: in) }
--   types[monster key] = pawn type id (made the first time a run needs it)
--   chest_type = object type id
--   run = { depth, map } (the run's current map)
--   settings.class[type id] = class key (left out: no class)
--   heroes[type id] = { xp, level; ac, attack, damage: test tools numbers that win over gear } (left out: level 1)
--   (map data) rests (rests taken at this depth), rest_pending, floats (combat text); dm.wanderer
--   stash = { gold, items = { name = qty } } (loot when the inventory addon is off)
-- map data: depth; log = { latest lines } (everyone); portal = { x, y } once open (everyone);
--   dm.boss[pawn id] = true (the last room's monsters); dm.portal_at = { cells } (where it opens);
--   dm.monsters[pawn id] = monster key; dm.chests[object id] = { tier };
--   dm.traps[object id] = { kind, spotted, sprung, looked = { [type id] = true } }
--   dm.doors_looked["x,y,side"] = { [type id] = true } (secret doors looked for)
--   dm.fighting[pawn id] = true (monsters in the fight); attacked = { turn, [hero pawn id] = true };
--   in_fight (players' apps show the attack buttons by it)
local dm = ...

local function gen() return dm.addon("dungeon-gen") end
local function combat() return dm.addon("combat") end

-- ---- combat text ----
-- hp changes float over the pawn ("-5" red, "+4" green) and a few say so in
-- a toast. the DM's app puts them in the map's public data
-- (floats = { id, n, list = { { n, pawn or x, y, text, color } or { n, toast, color } } })
-- and every app (the DM's too) floats the ones it has not shown yet
local DAMAGE_COLOR, HEAL_COLOR, GOLD_COLOR = "#ff5a5a", "#5ad16a", "#f2c94c"
local LOOT_SECONDS = 4.4 -- loot and level ups float twice as long as hits (user)
local floats_shown = {} -- [floats id] = the last n shown here
local function float_id() return tostring(math.random(1, 1e9)) .. "-" .. tostring(math.random(1, 1e9)) end
local function push_floats(entries)
  if #entries == 0 or not dm.is_dm() then return end
  dm.map.edit("crawl: combat text", function(data)
    local f = data.floats
    if type(f) ~= "table" or not f.id then
      f = { id = float_id(), n = 0, list = {} }
      floats_shown[f.id] = 0
    end
    for _, e in ipairs(entries) do
      f.n = f.n + 1
      e.n = f.n
      f.list[#f.list + 1] = e
    end
    while #f.list > 12 do table.remove(f.list, 1) end
    data.floats = f
  end)
end
local function show_floats()
  local f = dm.map.data().floats
  if type(f) ~= "table" or not f.id then return end
  local seen = floats_shown[f.id]
  floats_shown[f.id] = f.n
  -- a map seen for the first time (joined, switched to): nothing old again
  if seen == nil then return end
  for _, e in ipairs(f.list or {}) do
    if e.n > seen then
      if e.toast then dm.toast { text = e.toast, color = e.color, hide_after = 10 }
      elseif e.pawn then dm.map.float(e.pawn, e.text, e.color, e.seconds)
      elseif e.x then dm.map.float({ x = e.x, y = e.y }, e.text, e.color, e.seconds) end
    end
  end
end
-- a pawn's hp to a new number, with its combat text (what really changed)
local function change_hp(id, to, toast)
  local cb = combat()
  local before = cb.hp(id)
  cb.set_hp(id, to)
  if not before then return 0 end
  local after = cb.hp(id) or to
  local d = after - before
  local entries = {}
  if d ~= 0 then entries[1] = { pawn = id, text = (d > 0 and "+" or "") .. d, color = d > 0 and HEAL_COLOR or DAMAGE_COLOR } end
  if toast then entries[#entries + 1] = { toast = toast, color = HEAL_COLOR } end
  push_floats(entries)
  return d
end

-- ---- the rules: rules.json in this addon's folder (the user tweaks it;
-- its "_about" says what each part means). broken or missing: crawl says so
-- and stops ----
local RULES
do
  local text, why = dm.files.bundled("rules.json")
  if text then RULES, why = dm.json.decode(text) end
  if type(RULES) ~= "table" then
    dm.status("crawl: rules.json could not be read (" .. tostring(why) .. "): crawl is off until it is fixed", "error")
    error("crawl: rules.json: " .. tostring(why), 0)
  end
end
local function set_of(list)
  if type(list) ~= "table" then return nil end
  local out = {}
  for _, v in ipairs(list) do out[v] = true end
  return out
end
local NUM = RULES.numbers or {}

-- the monsters: hp, armour class, attack bonus, damage, xp; cost is what one
-- takes of a room's budget, from / to the depths it lives at
local MONSTERS = RULES.monsters or {}
local BY_KEY = {}
for _, m in ipairs(MONSTERS) do
  m.from, m.to = m.starting_depth or 1, m.last_depth
  BY_KEY[m.key] = m
end

-- traps: the damage they do, and from which depth
local TRAPS = RULES.traps or {}
local TRAP_BY_KEY = {}
for _, t in ipairs(TRAPS) do
  t.from = t.starting_depth or 1
  TRAP_BY_KEY[t.key] = t
end
local SPOT_DC = NUM.spot_dc or 13
local SIDE_NAME = { n = "north", e = "east", s = "south", w = "west" }
local SIGHT = NUM.sight_cells or 12 -- cells (60 ft) a monster sees a hero at, and a hero a monster
local SPEED = NUM.monster_speed_cells or 6  -- cells (30 ft) a monster walks on its turn
local BASE_AC = NUM.base_ac or 12 -- a hero's AC with no body armour
local HERO = NUM.no_class or {} -- a hero with no class and no gear
HERO.ac, HERO.attack, HERO.damage = BASE_AC, HERO.attack or 3, HERO.damage or "1d8"
local HERO_HP = NUM.hero_hp or 12 -- a hero's max hp when it has none yet
-- the XP each level from 2 on needs
local LEVELS = NUM.levels_xp or { 100, 300, 600, 1000, 1500, 2100, 2800, 3600, 4500, 5500 }
local POTION = "Potion of Healing"

-- ---- gear and classes ----
-- gear is inventory catalog items (the same names and stats as barrowmaze's,
-- so a campaign with both shares them): a weapon's stats { damage, atk }, an
-- armour's { mod } (body armour is 10 or more, a shield or ring adds). a
-- hero's AC is its equipped armour's mods (10 with none), its attack and
-- damage its best equipped weapon's (1d4 with none)
local GEAR = RULES.gear or {}
-- what a chest may hold besides gold and potions: any gear, from its
-- starting depth. gear the party can use comes up more (user: favoured, not
-- overly; see loot), and it may be enchanted
local GEAR_LOOT = {}
for name, g in pairs(GEAR) do GEAR_LOOT[#GEAR_LOOT + 1] = { name = name, from = g.starting_depth or 1 } end
table.sort(GEAR_LOOT, function(a, b) return a.name < b.name end)
local ENCHANT = NUM.enchantment or {}

-- an enchanted item is its base item's name and "+N" (user: any item can be
-- enchanted): "Longsword +2" is a Longsword with +2 to attack and damage,
-- "Chainmail +1" Chainmail with +1 AC. the base name and N (0: none)
local function enchanted(name)
  local base, n = string.match(name or "", "^(.-) %+(%d+)$")
  if base and GEAR[base] then return base, tonumber(n) end
  return name, 0
end
-- dice plus a number: "1d8" + 1 is "1d8+1", "1d8+1" + 2 is "1d8+3"
local function dice_plus(dice, n)
  if n == 0 or type(dice) ~= "string" then return dice end
  local d, sign, k = string.match(dice, "^(%d*d%d+)([%+%-]?)(%d*)$")
  if not d then return dice end
  local v = (k ~= "" and tonumber(k) or 0) * (sign == "-" and -1 or 1) + n
  if v == 0 then return d end
  return d .. (v > 0 and "+" or "") .. v
end
-- crawl's rules for a gear item by name, its enchantment counted: { kind,
-- weight, cost, stats }, or nil (not crawl's gear)
local function gear_spec(name)
  local base, n = enchanted(name)
  local g = GEAR[base]
  if not g then return nil end
  local st = {}
  for k, v in pairs(g.stats or {}) do st[k] = v end
  if n > 0 then
    if g.kind == "weapon" then
      st.atk = (tonumber(st.atk) or 0) + n
      st.damage = dice_plus(st.damage, n)
    else
      st.mod = (tonumber(st.mod) or 0) + n
    end
    st.enchantment = n
  end
  return { kind = g.kind, weight = g.weight, cost = g.cost, stats = st }
end
-- a class: starting hp, the hp die each level, base attack, AC on top of
-- armour, a bonus to spot traps and secret doors, to initiative (higher
-- goes first), the weapon groups and armour it can use (none: any), and the
-- starting kit ({ name, equipped, qty }). weapon groups: light blade, blunt,
-- martial; armour: light, medium, heavy, shield, accessory (a ring, a cloak)
local CLASSES = {}
for _, c in ipairs(RULES.classes or {}) do
  local kit = {}
  for _, k in ipairs(c.kit or {}) do kit[#kit + 1] = { k.item, k.equipped ~= false, k.qty } end
  local sneak = type(c.sneak_attack) == "table" and c.sneak_attack or nil
  CLASSES[#CLASSES + 1] = { key = c.key, name = c.name, hp = c.hp or HERO_HP, hp_per_level = c.hp_per_level, die = c.die or "1d8",
    attack = c.attack or 0, attack_per_level = c.attack_per_level or 0, init = c.init or 0, init_per_level = c.init_per_level or 0,
    ac = c.ac or 0, spot = c.spot or 0, offhand = c.offhand == true, rest_full = c.rest == "full",
    sneak = sneak and { dice = sneak.dice or "1d4", every = sneak.one_more_every_levels or 2 } or nil,
    weapons = set_of(c.weapons), armour = set_of(c.armour), kit = kit }
end
local OFFHAND_PENALTY = NUM.offhand_penalty or 2

-- the class dropdown's tip, from the rules
local function list_text(set)
  if not set then return nil end
  local out = {}
  for k in pairs(set) do out[#out + 1] = k end
  table.sort(out)
  return table.concat(out, ", ")
end
local function classes_tip()
  local parts = {}
  for _, c in ipairs(CLASSES) do
    local kit = {}
    for _, k in ipairs(c.kit) do kit[#kit + 1] = string.lower(k[1]) end
    local bits = { c.hp .. " hp (+" .. (c.hp_per_level or c.die) .. " a level)",
      "attack +" .. c.attack .. (c.attack_per_level ~= 0 and (" (+" .. c.attack_per_level .. " a level)") or "") }
    if c.ac ~= 0 then bits[#bits + 1] = "+" .. c.ac .. " AC" end
    if c.init ~= 0 or c.init_per_level ~= 0 then bits[#bits + 1] = "+" .. c.init .. " initiative" .. (c.init_per_level ~= 0 and (" (+" .. c.init_per_level .. " a level)") or "") end
    if c.spot ~= 0 then bits[#bits + 1] = "+" .. c.spot .. " spotting" end
    if c.offhand then bits[#bits + 1] = "an off-hand attack at -" .. OFFHAND_PENALTY .. " after its attack" end
    if c.sneak then bits[#bits + 1] = "sneak attack " .. c.sneak.dice .. " (one more every " .. c.sneak.every .. " levels) on a monster that acts after it" end
    if c.rest_full then bits[#bits + 1] = "rests heal it fully" end
    parts[#parts + 1] = c.name .. " (" .. (list_text(c.weapons) or "any weapon") .. "; " .. (list_text(c.armour) or "any armour") .. " armour): "
      .. table.concat(bits, ", ") .. "; starts with " .. table.concat(kit, ", ")
  end
  return table.concat(parts, ". ") .. ". The kit comes with the next new run; the numbers are in crawl's rules.json"
end
local CLASS_BY_KEY, CLASS_BY_NAME = {}, {}
for _, c in ipairs(CLASSES) do CLASS_BY_KEY[c.key] = c; CLASS_BY_NAME[c.name] = c end
local KIT_NOTE, FOUND_NOTE = "starting kit", "found in the dungeon"

local function level_for(xp)
  local l = 1
  for i, need in ipairs(LEVELS) do if xp >= need then l = i + 1 end end
  return l
end

-- the doors a cell touches: on its four edges, and doors centered on a cell
-- corner (the dungeon generator's) whose wall runs along one of its edges.
-- each { kind = "edge" | "vertex", side (from the cell: n, e, s, w), x, y,
-- horizontal (vertex), state, hidden, key (one name per door) }
local function doors_touching(cell)
  local out = {}
  for _, side in ipairs({ "n", "e", "s", "w" }) do
    local d = dm.map.door_at(cell.x, cell.y, side)
    if d then
      out[#out + 1] = { kind = "edge", side = side, x = cell.x, y = cell.y, state = d.state, hidden = d.hidden,
        key = d.x .. "," .. d.y .. "," .. d.side }
    end
  end
  local near = dm.map.read { kinds = { "vertex_doors" }, area = { x0 = cell.x, y0 = cell.y, x1 = cell.x, y1 = cell.y } }.vertex_doors or {}
  for _, d in ipairs(near) do
    -- a corner door touches the four cells around its corner
    if (d.x == cell.x or d.x == cell.x + 1) and (d.y == cell.y or d.y == cell.y + 1) then
      local side
      if d.horizontal then side = d.y == cell.y and "n" or "s" else side = d.x == cell.x and "w" or "e" end
      out[#out + 1] = { kind = "vertex", side = side, x = d.x, y = d.y, horizontal = d.horizontal, state = d.state, hidden = d.hidden,
        key = "v" .. d.x .. "," .. d.y .. "," .. (d.horizontal and "h" or "v") }
    end
  end
  return out
end

-- one build call setting a door found by doors_touching
local function set_door(b, d, opts)
  if d.kind == "vertex" then b.vertex_door(d.x, d.y, d.horizontal, opts) else b.door(d.x, d.y, d.side, opts) end
end

local function lives_at(m, depth) return depth >= m.from and (not m.to or depth <= m.to) end

-- ---- settings ----

local function settings()
  local s = dm.campaign.data().settings or {}
  return {
    rooms = s.rooms or 9,
    radius = s.radius or 30,
    own_view = s.own_view == true,
    move = s.move or 30,
    party = s.party or {},
    class = s.class or {}, -- [type id] = class key (left out: none)
  }
end

-- a hero's class (nil: none)
local function class_of(template) return CLASS_BY_KEY[(settings().class or {})[template] or ""] end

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
local function portal_type() return object_type("portal_type", { name = "Portal", color = "#4a1f7a", border = "#c080ff" }) end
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

-- a fresh start (a new run from depth 1): every party hero back to level 1
-- with no XP, the default stats and full hp; the stash and the loot (the
-- inventory's loot group and money) gone
local catalog_item -- below, with the loot

local function reset_party(team)
  dm.campaign.edit("crawl: the party starts over", function(c)
    for _, t in ipairs(team) do if c.heroes then c.heroes[t.id] = nil end end
    c.stash = nil
  end)
  local inv = dm.addon("inventory")
  if not inv then return end
  local currencies = inv.config().currencies or { "gp" }
  for _, t in ipairs(team) do
    local key = inv.key_of_type(t.id)
    local h = inv.holder(key)
    if h then
      for _, it in ipairs(h.items or {}) do
        if it.group == "loot" or it.note == KIT_NOTE or it.note == FOUND_NOTE then inv.remove(key, it.id) end
      end
      for _, cur in ipairs(currencies) do
        if h.money and (h.money[cur] or 0) ~= 0 then inv.set_money(key, cur, 0) end
      end
    end
    -- the class's starting kit
    local c = class_of(t.id)
    for _, k in ipairs((c and c.kit) or {}) do
      inv.add(key, { item = catalog_item(k[1]), name = k[1], qty = k[3], group = k[2] and "equipped" or "gear", note = KIT_NOTE })
    end
  end
end

local function new_run(depth, how, fresh)
  depth = depth or 1
  local s = settings()
  local team = party()
  if #team == 0 then
    dm.status("crawl: the party is empty: add Player hero pawn types (the pawn panel) or tick some in the crawl panel", "warning")
    return false
  end
  local chest, trap = chest_type(), trap_type()
  if not chest or not trap then dm.status("crawl: could not make the chest and trap object types", "error") return false end
  if fresh then reset_party(team) end
  local traps_here = {}
  for _, t in ipairs(TRAPS) do if depth >= t.from then traps_here[#traps_here + 1] = t end end
  -- heroes with no hp yet get some
  local cb = combat()
  for _, t in ipairs(team) do
    local c = class_of(t.id)
    if fresh and c then cb.set_type_max(t.id, c.hp)
    elseif not cb.type_max(t.id) then cb.set_type_max(t.id, (c and c.hp) or HERO_HP) end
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
  local monsters, chests, traps, boss, hero_ids = {}, {}, {}, {}, {}
  local portal_at = {}
  for i, c in ipairs(by_middle(d.rooms[#d.rooms])) do
    if i > 9 then break end
    portal_at[i] = { x = c.x, y = c.y }
  end
  local ok, err = pcall(dm.maps.build, d.map, "crawl: depth " .. depth, function(b)
    b.fog { radius = s.radius, own_view = s.own_view }
    -- the party in the middle of room 1
    local start = by_middle(d.rooms[1])
    for i, t in ipairs(team) do
      local c = start[i]
      if not c then break end
      hero_ids[#hero_ids + 1] = b.pawn { type = t.id, x = c.x, y = c.y, hidden = false }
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
        if n == #d.rooms then boss[id] = true end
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
    b.set_data { floats = { id = float_id(), n = 0, list = {} }, depth = depth, log = { "depth " .. depth .. ": " .. (how or "the party steps into the dark") },
      dm = { monsters = monsters, chests = chests, traps = traps, boss = boss, portal_at = portal_at } }
  end)
  if not ok then dm.status("crawl: " .. tostring(err), "error") return false end
  dm.campaign.edit("crawl: depth " .. depth, function(c) c.run = { depth = depth, map = d.map } end)
  dm.maps.open(d.map)
  if fresh then
    -- the max hp levels gave goes (the type's again), and hp is full
    for _, id in ipairs(hero_ids) do
      cb.set_max(id, nil)
      local _, max = cb.hp(id)
      if max then cb.set_hp(id, max) end
    end
  end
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
-- the catalog entry for a gear item, made the first time it is needed (or a
-- campaign's own of that name): its id
function catalog_item(name)
  local inv = dm.addon("inventory")
  local _, _, id = inv.lookup(name)
  if id then return id end
  local g = gear_spec(name) or (name == POTION and { kind = "item", weight = 0.5, cost = 50 }) or { kind = "item" }
  return inv.add_catalog_item({ name = name, kind = g.kind, weight = g.weight, cost = g.cost, stats = g.stats }, "crawl: catalog: " .. name)
end

local function give(hero, gold, items, found)
  local inv = dm.addon("inventory")
  if inv then
    local key = inv.key_of_type(hero.template)
    local h = inv.holder(key)
    local cur = (inv.config().currencies or { "gp" })[1]
    if gold > 0 then inv.set_money(key, cur, ((h and h.money and h.money[cur]) or 0) + gold) end
    for name, qty in pairs(items) do inv.add(key, { name = name, qty = qty, group = "loot" }) end
    -- gear goes with the hero's gear, to equip
    for _, name in ipairs(found or {}) do inv.add(key, { item = catalog_item(name), name = name, group = "gear", note = FOUND_NOTE }) end
    return
  end
  dm.campaign.edit("crawl: " .. hero.name .. " stashes the loot", function(c)
    c.stash = c.stash or { gold = 0, items = {} }
    c.stash.gold = (c.stash.gold or 0) + gold
    c.stash.items = c.stash.items or {}
    for name, qty in pairs(items) do c.stash.items[name] = (c.stash.items[name] or 0) + qty end
  end)
end

local can_use -- below, with the heroes' numbers

local function loot(tier)
  local gold = roll(tier .. "d10", "chest gold") + 5 * tier
  local items = {}
  if math.random() < (NUM.potion_in_chest or 0.35) then items[POTION] = 1 end
  if tier >= 3 and math.random() < 0.2 then items["Gem"] = 1 end
  -- a weapon or armour, from its starting depth, maybe enchanted (to
  -- equip: the inventory addon only)
  local found = {}
  local cg = NUM.chest_gear or {}
  if dm.addon("inventory") and math.random() < (cg.base or 0.1) + (cg.per_depth or 0.08) * tier then
    -- each item counts 1, plus 1 for each party hero (with a class) who can
    -- use it: what the party can use comes up more, the rest still can
    local here, total = {}, 0
    for _, g in ipairs(GEAR_LOOT) do
      local spec = GEAR[g.name]
      if tier >= g.from and spec then
        local w = 1
        for _, t in ipairs(party()) do
          if class_of(t.id) and can_use(class_of(t.id), { name = g.name, kind = spec.kind, stats = spec.stats }) then w = w + 1 end
        end
        here[#here + 1] = { name = g.name, w = w }
        total = total + w
      end
    end
    if total > 0 then
      local r = math.random() * total
      for _, g in ipairs(here) do
        r = r - g.w
        if r <= 0 then found[1] = g.name break end
      end
      found[1] = found[1] or here[#here].name
      -- enchanted: more often deeper, and higher (rules.json "enchantment")
      local function chance(c) c = c or {} return math.min(c.most or 1, (c.base or 0) + (c.per_depth or 0) * tier) end
      local max = ENCHANT.max or 3
      if max > 0 and math.random() < chance(ENCHANT.chance) then
        local n = 1
        while n < max and math.random() < chance(ENCHANT.higher) do n = n + 1 end
        found[1] = found[1] .. " +" .. n
      end
    end
  end
  return gold, items, found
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
  local spot_bonus = (class_of(hero.template) or {}).spot or 0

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
        if hp then change_hp(hero.id, hp - dmg) end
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
      local spot = roll("1d20", hero.name .. " looks for traps") + spot_bonus
      changes[#changes + 1] = { trap = id, looked = hero.template, spotted = spot >= SPOT_DC }
      if spot >= SPOT_DC then
        lines[#lines + 1] = hero.name .. " spots a " .. ((TRAP_BY_KEY[t.kind] or TRAPS[1]).name)
      end
    end
  end
  -- secret doors it sees within 10 ft, looked for once each
  -- (a door counts when the hero sees a cell it touches)
  local looked = secret.doors_looked or {}
  local secrets = {}
  for dx = -2, 2 do
    for dy = -2, 2 do
      local c = { x = here.x + dx, y = here.y + dy }
      for _, door in ipairs(doors_touching(c)) do
        if door.hidden and not secrets[door.key] and not (looked[door.key] or {})[hero.template] and dm.map.sees(here, c) then
          secrets[door.key] = true
          local spot = roll("1d20", hero.name .. " looks for secret doors") + spot_bonus
          changes[#changes + 1] = { door = door, key = door.key, looked = hero.template, spotted = spot >= SPOT_DC }
          if spot >= SPOT_DC then lines[#lines + 1] = hero.name .. " finds a secret door" end
        end
      end
    end
  end
  -- a chest next to it
  for id, c in pairs(secret.chests or {}) do
    local o = objects[id]
    if o and not c.opened and cheb(o, here) <= 1 then
      local gold, items, found = loot(c.tier or d.depth or 1)
      give(hero, gold, items, found)
      local got = item_text(items)
      if #found > 0 then got = got .. (got ~= "" and ", " or "") .. table.concat(found, ", ") end
      lines[#lines + 1] = hero.name .. " opens a chest: " .. gold .. " gold" .. (got ~= "" and (", " .. got) or "")
      changes[#changes + 1] = { chest = id }
      -- the loot floats over the hero, gold, slower than hits
      local fl = { { pawn = hero.id, text = "+" .. gold .. " gold", color = GOLD_COLOR, seconds = LOOT_SECONDS } }
      for name, q in pairs(items) do fl[#fl + 1] = { pawn = hero.id, text = "+" .. (q > 1 and (q .. " ") or "") .. name, color = GOLD_COLOR, seconds = LOOT_SECONDS } end
      for _, name in ipairs(found) do fl[#fl + 1] = { pawn = hero.id, text = "+" .. name, color = GOLD_COLOR, seconds = LOOT_SECONDS } end
      push_floats(fl)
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
      elseif ch.door then
        data.dm.doors_looked = data.dm.doors_looked or {}
        local l = data.dm.doors_looked[ch.key] or {}
        l[ch.looked] = true
        data.dm.doors_looked[ch.key] = l
        if ch.spotted then set_door(b, ch.door, { hidden = false }) end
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

-- ---- fights ----

local acting = false -- monsters are taking their turns (their moves start nothing)

-- the first dice in a damage text ("1d8/1d10" is 1d8)
local function dice_of(text)
  return type(text) == "string" and string.match(string.gsub(text, "%s", ""), "%d*d%d+[%+%-]?%d*") or nil
end
local function average(dice)
  local n, sides, sign, plus = string.match(dice, "^(%d*)d(%d+)([%+%-]?)(%d*)$")
  if not sides then return 0 end
  local a = (tonumber(n) or 1) * (tonumber(sides) + 1) / 2
  if plus ~= "" then a = a + (sign == "-" and -1 or 1) * tonumber(plus) end
  return a
end

-- a hero's gear: the equipped weapons and armour (the inventory's, else its
-- class kit's), and whether it has any gear at all
local function gear_of(template)
  local inv = dm.addon("inventory")
  local out = {}
  if inv then
    local h = inv.holder(inv.key_of_type(template))
    local any = false
    for _, it in ipairs((h and h.items) or {}) do
      if it.kind == "weapon" or it.kind == "armour" then
        any = true
        -- crawl's own gear by today's rules.json (and its enchantment), else the item's stats
        local spec = gear_spec(it.name)
        if it.equipped then out[#out + 1] = { name = it.name, kind = it.kind, stats = (spec and spec.stats) or it.stats or {}, qty = it.qty or 1 } end
      end
    end
    return out, any
  end
  local c = class_of(template)
  for _, k in ipairs((c and c.kit) or {}) do
    local g = gear_spec(k[1])
    if g and k[2] then out[#out + 1] = { name = k[1], kind = g.kind, stats = g.stats, qty = 1 } end
  end
  return out, #out > 0
end


-- a weapon's group and whether it is an off-hand one; an armour's weight
-- class. crawl's own gear says; a campaign's other items by their stats,
-- else by name (and an armour by its AC)
local function weapon_group(g)
  local own = (gear_spec(g.name) or {}).stats or {}
  local group = own.group or g.stats.group
  local n = string.lower(g.name)
  if not group then
    if n:find("dagger") or n:find("shortsword") or n:find("short sword") or n:find("rapier") then group = "light blade"
    elseif n:find("mace") or n:find("hammer") or n:find("club") or n:find("flail") or n:find("staff") or n:find("morning") then group = "blunt"
    else group = "martial" end
  end
  local off = own.offhand
  if off == nil then off = g.stats.offhand end
  if off == nil then off = n:find("dagger") ~= nil end
  return group, off == true
end
local function armour_class(g)
  local own = (gear_spec(g.name) or {}).stats or {}
  local w = own.weight_class or g.stats.weight_class
  if w then return w end
  local mod = tonumber(g.stats.mod) or 0
  if string.lower(g.name):find("shield") then return "shield" end
  if mod < 10 then return "accessory" end
  if mod <= 12 then return "light" end
  if mod <= 14 then return "medium" end
  return "heavy"
end

-- whether a class can use a piece of gear
function can_use(c, g)
  if not c then return true end
  if g.kind == "weapon" then return c.weapons == nil or c.weapons[(weapon_group(g))] == true end
  return c.armour == nil or c.armour[armour_class(g)] == true
end

-- a hero's numbers: AC (body armour, else the base AC; plus shields and
-- accessories; plus class), attack (class + its gain a level + weapon),
-- damage (the weapon's); a Rogue's off-hand weapon. a two-handed weapon
-- leaves the shield out. gear the class can not use does not count (cant:
-- its names). a hero with no class and no gear has the old defaults. the
-- test tools' numbers (ac, attack, damage) win
local function hero_stats(template)
  local h = (dm.campaign.data().heroes or {})[template] or {}
  local c = class_of(template)
  local gear, any = gear_of(template)
  local st = { level = h.level or 1, cant = {} }
  local per = c and c.attack_per_level or 1
  local base = ((c and c.attack) or HERO.attack) + (st.level - 1) * per
  st.init = c and (c.init + (st.level - 1) * c.init_per_level) or 0
  if not c and not any then
    st.ac, st.attack, st.damage = HERO.ac, HERO.attack + st.level - 1, HERO.damage
  else
    local body, adds, shields, armour, weapons = nil, 0, {}, {}, {}
    for _, g in ipairs(gear) do
      if not can_use(c, g) then
        st.cant[#st.cant + 1] = g.name
      elseif g.kind == "armour" then
        local w = armour_class(g)
        local mod = tonumber(g.stats.mod) or 0
        if w == "light" or w == "medium" or w == "heavy" then
          if not body or mod > body then body = mod end
        elseif w == "shield" then
          shields[#shields + 1] = { name = g.name, mod = mod }
        else
          adds = adds + mod
        end
        armour[#armour + 1] = g.name
      else
        local dice = dice_of(g.stats.damage)
        if dice then
          local _, off = weapon_group(g)
          local atk = tonumber(g.stats.atk) or 0
          weapons[#weapons + 1] = { name = g.name, damage = dice, atk = atk, offhand = off, two_handed = g.stats.two_handed == true,
            qty = g.qty or 1, score = average(dice) + atk }
        end
      end
    end
    -- the main weapon: the best; the off-hand one: the best off-hand weapon
    -- left (the same item again when the hero carries two)
    table.sort(weapons, function(a, b) return a.score > b.score end)
    local weapon = weapons[1]
    if c and c.offhand and weapon and not weapon.two_handed then
      for i, w in ipairs(weapons) do
        if w.offhand and (i > 1 or w.qty > 1) then st.offhand = w break end
      end
    end
    -- a shield (the best one) counts unless the weapon takes both hands
    table.sort(shields, function(a, b) return a.mod > b.mod end)
    if shields[1] then
      if weapon and weapon.two_handed then st.shield_unused = true
      else adds = adds + shields[1].mod end
    end
    st.ac = (body or BASE_AC) + adds + ((c and c.ac) or 0)
    st.attack = base + (weapon and weapon.atk or 0)
    st.damage = weapon and weapon.damage or "1d4"
    st.weapon = weapon and weapon.name or "unarmed"
    st.armour = #armour > 0 and table.concat(armour, ", ") or "no armour"
  end
  st.class = c and c.name or nil
  if h.ac then st.ac = h.ac end
  if h.attack then st.attack = h.attack end
  if h.damage then st.damage = h.damage end
  if st.offhand then
    st.offhand_attack = (h.attack or (base + st.offhand.atk)) - OFFHAND_PENALTY
  end
  -- a Rogue's sneak attack: its dice, one more every N levels
  if c and c.sneak then
    local n, sides = string.match(c.sneak.dice, "^(%d*)d(%d+)$")
    if sides then
      st.sneak = ((tonumber(n) or 1) * (1 + math.floor(st.level / c.sneak.every))) .. "d" .. sides
    end
  end
  st.cheats = h.ac ~= nil or h.attack ~= nil or h.damage ~= nil
  return st
end

-- "Fighter · AC 15 · attack +3 · Longsword 1d8"
local function stats_text(template)
  local st = hero_stats(template)
  local parts = {}
  if st.class then parts[#parts + 1] = st.class .. " " .. st.level else parts[#parts + 1] = "level " .. st.level end
  parts[#parts + 1] = "AC " .. st.ac
  parts[#parts + 1] = "attack +" .. st.attack
  parts[#parts + 1] = (st.weapon and (st.weapon .. " ") or "") .. st.damage
    .. (st.offhand and (" + off-hand " .. st.offhand.name .. " " .. st.offhand.damage) or "")
  if st.sneak then parts[#parts + 1] = "sneak attack " .. st.sneak end
  if st.shield_unused then parts[#parts + 1] = "shield unused (two-handed)" end
  if #st.cant > 0 then parts[#parts + 1] = "can't use " .. table.concat(st.cant, ", ") end
  return table.concat(parts, " · ")
end

-- the pawns on the map: party heroes (standing: hp left) and monsters
local function sides()
  local secret = dm.map.data().dm or {}
  local heroes_up, monsters = {}, {}
  local cb = combat()
  for _, p in ipairs(dm.map.pawns()) do
    if not p.hidden then
      if p.hero and p.side == "Player" and party_type(p.template) then
        local hp = cb.hp(p.id)
        if not hp or hp > 0 then heroes_up[#heroes_up + 1] = p end
      elseif (secret.monsters or {})[p.id] then
        p.kind = BY_KEY[secret.monsters[p.id]]
        monsters[#monsters + 1] = p
      end
    end
  end
  return heroes_up, monsters
end

-- a monster and a hero see each other: a line between their cells' centers,
-- or the monster stands where the hero's sight (like its fog) reaches: what
-- the player sees on the map is in the fight too
-- a hero's view (the cells its sight reaches), worked out once per hero
-- per check: a check calls fresh_views() first (doors and moves change it)
local views = {}
local function fresh_views() views = {} end
local function view_of(h)
  local key = h.id .. "@" .. h.x .. "," .. h.y
  local v = views[key]
  if not v then
    v = {}
    for _, c in ipairs(dm.map.seen_from(h.x, h.y, SIGHT * 5) or {}) do v[c.x * 65536 + c.y] = true end
    views[key] = v
  end
  return v
end
local function sees_one(m, heroes_up)
  for _, h in ipairs(heroes_up) do
    if cheb(m, h) <= SIGHT then
      if dm.map.sees(m, h) then return true end
      if view_of(h)[m.x * 65536 + m.y] then return true end
    end
  end
  return false
end

-- one map step for the fight: moves, removals, log lines, data changes
local function fight_step(step, lines, fn)
  dm.map.build("crawl: " .. step, function(b)
    local data = b.data()
    data.dm = data.dm or {}
    if fn then fn(b, data) end
    data.log = data.log or {}
    for _, l in ipairs(lines) do table.insert(data.log, l) end
    while #data.log > 8 do table.remove(data.log, 1) end
    b.set_data(data)
  end)
end

-- a fight starts, or monsters that now see a hero join the one going on
local run_turns -- below

-- monsters join the fight going on
local function join_fight(seers)
  local cb = combat()
  local names = {}
  for _, m in ipairs(seers) do
    cb.join(m.id, roll("1d20", m.name .. "'s initiative"))
    names[#names + 1] = m.name
  end
  fight_step("more monsters join", { table.concat(names, ", ") .. " join the fight" }, function(_, data)
    data.dm.fighting = data.dm.fighting or {}
    for _, m in ipairs(seers) do data.dm.fighting[m.id] = true end
  end)
end

local function check_fight()
  fresh_views()
  if acting or not on_run_map() then return end
  local heroes_up, monsters = sides()
  if #heroes_up == 0 then return end
  local fighting = (dm.map.data().dm or {}).fighting or {}
  local cb = combat()
  local seers = {}
  for _, m in ipairs(monsters) do
    if not fighting[m.id] and sees_one(m, heroes_up) then seers[#seers + 1] = m end
  end
  if #seers == 0 then return end
  acting = true
  local ok, err = pcall(function()
    if cb.active() then
      join_fight(seers)
      return
    end
    local inits = {}
    for _, h in ipairs(heroes_up) do
      local bonus = hero_stats(h.template).init or 0
      inits[h.id] = roll("1d20", h.name .. "'s initiative") + bonus
    end
    for _, m in ipairs(seers) do inits[m.id] = roll("1d20", m.name .. "'s initiative") end
    -- the party was keeping watch while it rested: it acts first
    local wanderer = (dm.map.data().dm or {}).wanderer
    if wanderer and inits[wanderer] then
      local low = math.huge
      for _, h in ipairs(heroes_up) do low = math.min(low, inits[h.id]) end
      inits[wanderer] = math.min(inits[wanderer], low - 1)
    end
    fight_step("a fight starts", { seers[1].name .. (#seers > 1 and (" and " .. (#seers - 1) .. " more") or "") .. " spot the party: fight!" }, function(_, data)
      data.dm.fighting = {}
      for _, m in ipairs(seers) do data.dm.fighting[m.id] = true end
      data.attacked = nil
      data.in_fight = true
    end)
    cb.start(inits)
  end)
  acting = false
  if not ok then error(err, 0) end
  -- whoever has the first turn takes it now: monsters do not wait for a
  -- hero to move (a fight can start from a door opening too)
  if cb.active() then run_turns() end
end

-- the fight is over when no monster in it is left, or no hero stands
local finish_rest -- below, with resting
local function check_end(lines)
  fresh_views()
  local cb = combat()
  if not cb.active() then return true end
  local heroes_up, monsters = sides()
  local fighting = (dm.map.data().dm or {}).fighting or {}
  local left = 0
  local seers = {}
  for _, m in ipairs(monsters) do
    if fighting[m.id] then left = left + 1
    elseif #heroes_up > 0 and sees_one(m, heroes_up) then seers[#seers + 1] = m end
  end
  -- one the party sees but that was not in it yet: the fight goes on with it
  if left == 0 and #seers > 0 then
    join_fight(seers)
    return false
  end
  if #heroes_up == 0 then
    lines[#lines + 1] = "the party has fallen"
  elseif left > 0 then
    return false
  else
    lines[#lines + 1] = "the fight is over"
  end
  local resting = dm.map.data().rest_pending and #heroes_up > 0
  fight_step("the fight ends", lines, function(_, data)
    data.dm.fighting = nil data.attacked = nil data.in_fight = nil data.turn = nil
    data.dm.wanderer = nil
    if not resting then data.rest_pending = nil end
  end)
  cb.stop()
  -- a rest the wandering monster broke heals now
  if resting then finish_rest() end
  return true
end

-- an attack: d20 + bonus against AC, then damage. lines for the log
local function attack(who, bonus, damage, target, ac, lines, extra)
  local d20 = roll("1d20", who.name .. " attacks " .. target.name)
  if d20 + bonus < ac and d20 ~= 20 then
    lines[#lines + 1] = who.name .. " misses " .. target.name
    return 0
  end
  local dmg = roll(damage, who.name .. "'s damage to " .. target.name)
  if d20 == 20 then dmg = dmg + roll(damage, "critical") end
  -- extra = { dice, name }: more damage on a hit (a sneak attack)
  local more = extra and roll(extra.dice, who.name .. "'s " .. extra.name) or 0
  lines[#lines + 1] = who.name .. (d20 == 20 and " crits " or " hits ") .. target.name .. " for " .. (dmg + more)
    .. (more > 0 and (" (" .. extra.name .. " +" .. more .. ")") or "")
  return dmg + more
end

-- whether a can hit b in melee, the same both ways: next to it, and no wall
-- or closed door in between. side by side the edge between them is open;
-- diagonally at least one way around the corner is (walls on both sides of
-- a corner block it). an open door counts as open even when it is a corner
-- door only half on that edge
-- whether a cell's side lets a blow through: an open door on it (on the
-- edge, or a corner door half on it) does, else no wall does
local function side_open(c, side)
  local door
  for _, d in ipairs(doors_touching(c)) do
    if d.side == side and not d.hidden then
      if d.state == "open" then return true end
      door = d
    end
  end
  if door then return false end
  return not dm.map.wall_at(c.x, c.y, side)
end

local function reach(a, b)
  if cheb(a, b) ~= 1 then return false end
  local h = b.x > a.x and "e" or "w"
  local v = b.y > a.y and "s" or "n"
  if a.y == b.y then return side_open(a, h) end
  if a.x == b.x then return side_open(a, v) end
  local s1, s2 = { x = b.x, y = a.y }, { x = a.x, y = b.y }
  return (side_open(a, h) and side_open(s1, v)) or (side_open(a, v) and side_open(s2, h))
end

-- a monster's turn: walk toward the nearest standing hero, attack next to it
local function monster_turn(m)
  local heroes_up = sides()
  if #heroes_up == 0 then return end
  local best, route
  for _, h in ipairs(heroes_up) do
    if reach(m, h) then best, route = h, nil break end
    local r = dm.map.route(m, h)
    if r and r.locked_doors == 0 and (not route or r.feet < route.feet) then best, route = h, r end
  end
  if not best then return end
  local lines = {}
  local to, door
  if route then
    local taken = {}
    for _, p in ipairs(dm.map.pawns()) do taken[p.x * 65536 + p.y] = true end
    for i = 2, math.min(#route.cells - 1, SPEED + 1) do
      local prev, c = route.cells[i - 1], route.cells[i]
      -- a closed door on the way (a portcullis it sees through too): it
      -- walks up to it and opens it, which is its action; it goes no further
      if not reach(prev, c) then
        local h = c.x > prev.x and "e" or (c.x < prev.x and "w" or nil)
        local v = c.y > prev.y and "s" or (c.y < prev.y and "n" or nil)
        for _, d in ipairs(doors_touching(prev)) do
          if not d.hidden and d.state == "closed" and (d.side == h or d.side == v) then door = d break end
        end
        if door and taken[prev.x * 65536 + prev.y] and not (prev.x == m.x and prev.y == m.y) then door = nil end
        break
      end
      if not taken[c.x * 65536 + c.y] then
        to = c
        if reach(c, best) then break end
      end
    end
  end
  local at = to or m
  local dmg = 0
  if door then
    lines[#lines + 1] = m.name .. " opens a door"
  elseif reach(at, best) then
    dmg = attack(m, m.kind.attack, m.kind.damage, best, hero_stats(best.template).ac, lines)
  end
  if to or #lines > 0 then
    fight_step(m.name .. "'s turn", lines, function(b)
      if to then b.move_pawn(m.id, to.x, to.y) end
      if door then set_door(b, door, { state = "open" }) end
    end)
  end
  if dmg > 0 then
    local cb = combat()
    local hp = cb.hp(best.id)
    if hp then
      change_hp(best.id, hp - dmg)
      if hp - dmg <= 0 then fight_step(best.name .. " is down", { best.name .. " is down" }) end
    end
  end
end

-- monsters' turns, and turns of heroes who are all down, until a hero's turn
-- the turn going on, kept where players see it (combat's own is the DM's):
-- turn = { key, pawns }; their apps show attack buttons by it
local function turn_key(t) return t.round .. "|" .. t.init .. "|" .. t.side end
local function mirror_turn(t)
  local d = dm.map.data()
  if not d.in_fight then return end
  local key = turn_key(t)
  if d.turn and d.turn.key == key then return end
  dm.map.edit("crawl: whose turn", function(data) data.turn = { key = key, pawns = t.pawns } end)
end

function run_turns()
  if acting then return end
  acting = true
  local ok, err = pcall(function()
    local cb = combat()
    for _ = 1, 100 do
      if not cb.active() or not on_run_map() then return end
      local t = cb.turn()
      if not t then return end
      local secret = dm.map.data().dm or {}
      local ours = {}
      for _, id in ipairs(t.pawns) do if (secret.monsters or {})[id] then ours[#ours + 1] = id end end
      if t.side == "Player" then
        local heroes_up = sides()
        local up = {}
        for _, h in ipairs(heroes_up) do up[h.id] = true end
        local any = false
        for _, id in ipairs(t.pawns) do if up[id] then any = true end end
        if any then mirror_turn(t) return end
      elseif #ours > 0 then
        local _, monsters = sides()
        for _, id in ipairs(ours) do
          for _, mm in ipairs(monsters) do if mm.id == id then monster_turn(mm) end end
          if check_end({}) then return end
        end
      else
        mirror_turn(t)
        return -- someone else's (the DM's allies): the DM ends it
      end
      cb.end_turn()
    end
  end)
  acting = false
  if not ok then error(err, 0) end
end

-- a hero attacks a monster next to it, on its turn, once. off: a Rogue's
-- off-hand attack, once, after that
local function hero_can_attack(hero, target, off)
  local cb = combat()
  local t = cb.active() and cb.turn()
  if not t then return false, "there is no fight" end
  local mine = false
  for _, id in ipairs(t.pawns) do if id == hero.id then mine = true end end
  if not mine then return false, "it is not " .. hero.name .. "'s turn" end
  local hp = cb.hp(hero.id)
  if hp and hp <= 0 then return false, hero.name .. " is down" end
  if cheb(hero, target) ~= 1 then return false, hero.name .. " is not next to " .. target.name end
  if not reach(hero, target) then return false, "a wall is in the way" end
  local a = dm.map.data().attacked
  local key = t.round .. "|" .. t.init .. "|" .. t.side
  local this_turn = a and a.turn == key
  if off then
    if not hero_stats(hero.template).offhand then return false, hero.name .. " has no off-hand attack" end
    if not (this_turn and a[hero.id]) then return false, hero.name .. " attacks first, then with the off hand" end
    if a["off:" .. hero.id] then return false, hero.name .. " has already made its off-hand attack" end
    return true, key
  end
  if this_turn and a[hero.id] then return false, hero.name .. " has already acted this turn" end
  return true, key
end

-- a hero with the XP for a new level (or more) gets it: +1d8 max hp each
-- (healed too) and +1 attack. the hero is on the open map
local function level_up(hero)
  local h = (dm.campaign.data().heroes or {})[hero.template] or {}
  local have, want = h.level or 1, level_for(h.xp or 0)
  if want <= have then return false end
  local cl = class_of(hero.template)
  local gain = 0
  for lv = have + 1, want do
    if cl and cl.hp_per_level then gain = gain + cl.hp_per_level
    else gain = gain + roll((cl and cl.die) or "1d8", hero.name .. "'s hp for level " .. lv) end
  end
  dm.campaign.edit("crawl: " .. hero.name .. " reaches level " .. want, function(c)
    c.heroes = c.heroes or {}
    c.heroes[hero.template] = c.heroes[hero.template] or {}
    local hh = c.heroes[hero.template]
    hh.level = want
    -- a test tools attack goes up with the levels too
    if hh.attack then hh.attack = hh.attack + (want - have) end
  end)
  local attack = hero_stats(hero.template).attack
  local cb = combat()
  local hp, max = cb.hp(hero.id)
  if max then
    cb.set_max(hero.id, max + gain)
    change_hp(hero.id, (hp or max) + gain)
  end
  local line = hero.name .. " reaches level " .. want .. ": +" .. gain .. " max hp, attack +" .. attack
  fight_step(hero.name .. " reaches level " .. want, { line })
  -- every app: "LEVEL UP!" over the hero, what it gained in a toast
  push_floats { { pawn = hero.id, text = "LEVEL UP!", color = GOLD_COLOR, seconds = LOOT_SECONDS }, { toast = line, color = GOLD_COLOR } }
  return true
end

local open_portal -- below: the attack that slays the last room's monster opens it

local function hero_attack(hero, target, who, off)
  local ok, key = hero_can_attack(hero, target, off)
  if not ok then return false, key end
  local secret = dm.map.data().dm or {}
  local kind = BY_KEY[(secret.monsters or {})[target.id]]
  if not kind then return false, "that is not a monster" end
  local st = hero_stats(hero.template)
  local lines = {}
  local dmg
  if off then
    dmg = attack({ name = hero.name .. "'s " .. st.offhand.name }, st.offhand_attack, st.offhand.damage, { name = target.name }, kind.ac, lines)
  else
    -- a sneak attack: against a monster that acts after the hero this fight
    local extra
    local cb0 = combat()
    if st.sneak and cb0.init then
      local mine, theirs = cb0.init(hero.id), cb0.init(target.id)
      if mine and theirs and theirs < mine then extra = { dice = st.sneak, name = "sneak attack" } end
    end
    dmg = attack(hero, st.attack, st.damage, { name = target.name }, kind.ac, lines, extra)
  end
  local cb = combat()
  local slain = false
  if dmg > 0 then
    local hp = cb.hp(target.id) or kind.hp
    if hp - dmg <= 0 then
      slain = true
      push_floats { { x = target.x, y = target.y, text = "-" .. dmg, color = DAMAGE_COLOR } }
      lines[#lines + 1] = hero.name .. " slays the " .. target.name .. " (" .. kind.xp .. " XP to the party)"
    else
      change_hp(target.id, hp - dmg)
    end
  end
  fight_step((who and (who .. ": ") or "") .. hero.name .. (off and " attacks off-hand " or " attacks ") .. target.name, lines, function(b, data)
    if data.attacked == nil or data.attacked.turn ~= key then data.attacked = { turn = key } end
    data.attacked[off and ("off:" .. hero.id) or hero.id] = true
    if slain then
      b.remove(target.id)
      if data.dm.monsters then data.dm.monsters[target.id] = nil end
      if data.dm.fighting then data.dm.fighting[target.id] = nil end
    end
  end)
  if slain then
    -- the XP goes to every party hero on the map, in full (user: shared)
    local party_here = {}
    for _, p in ipairs(dm.map.pawns()) do
      if p.hero and p.side == "Player" and party_type(p.template) then party_here[#party_here + 1] = p end
    end
    dm.campaign.edit("crawl: the party gains " .. kind.xp .. " XP", function(c)
      c.heroes = c.heroes or {}
      for _, p in ipairs(party_here) do
        c.heroes[p.template] = c.heroes[p.template] or {}
        c.heroes[p.template].xp = (c.heroes[p.template].xp or 0) + kind.xp
      end
    end)
    for _, p in ipairs(party_here) do level_up(p) end
    check_end({})
    open_portal()
  end
  return true
end

-- ---- the portal: it opens in the last room once its monsters are gone ----

-- opens it (force: whatever is left). true when it opened
function open_portal(force)
  if not on_run_map() then return false end
  local d = dm.map.data()
  local secret = d.dm or {}
  if d.portal then return false, "the portal is open" end
  local cells = secret.portal_at
  if not cells or #cells == 0 then return false, "this run has no last room on record: start a new run" end
  local taken = {}
  for _, p in ipairs(dm.map.pawns()) do
    taken[p.x .. "," .. p.y] = true
    if not force and (secret.boss or {})[p.id] then return false, "monsters are still in the last room" end
  end
  for _, o in ipairs(dm.map.read { kinds = { "objects" } }.objects) do taken[o.x .. "," .. o.y] = true end
  local at = cells[1]
  for _, c in ipairs(cells) do if not taken[c.x .. "," .. c.y] then at = c break end end
  local pt = portal_type()
  if not pt then return false, "could not make the portal object type" end
  fight_step("a portal opens", { "a portal opens in the last room" }, function(b, data)
    b.object { type = pt, x = at.x, y = at.y, hidden = false, name = "portal" }
    data.portal = { x = at.x, y = at.y }
  end)
  return true
end

-- the party goes down: a new dungeon one deeper, the heroes with it
local function descend(how)
  local run = dm.campaign.data().run
  if not run then return false, "there is no run" end
  local cb = combat()
  if on_run_map() and cb.active() then cb.stop() end
  return new_run((run.depth or 1) + 1, how)
end

-- a hero next to the open portal steps through, out of a fight
local function step_through(hero)
  local d = dm.map.data()
  if not d.portal then return false, "there is no portal" end
  if cheb(hero, d.portal) > 1 then return false, hero.name .. " is not next to the portal" end
  if d.in_fight then return false, "not in the middle of a fight" end
  local ok = descend(hero.name .. " leads the party through the portal")
  if not ok then return false, "the way down did not open (the DM's status line says why)" end
  return true
end

-- ---- potions ----

local not_its_turn -- below, with the moving rules

-- how many potions a hero can drink, and the inventory row they are in
local function potions(hero)
  local inv = dm.addon("inventory")
  if inv then
    local key = inv.key_of_type(hero.template)
    local h = inv.holder(key)
    for _, it in ipairs((h and h.items) or {}) do
      if it.name == POTION then return it.qty or 1, key, it.id end
    end
    return 0
  end
  local stash = dm.campaign.data().stash
  return (stash and stash.items and stash.items[POTION]) or 0
end

-- a hero drinks one: 2d4+2 hp. in a fight on its turn, as its action
local function drink(hero, who)
  local cb = combat()
  local hp, max = cb.hp(hero.id)
  if not max then return false, hero.name .. " has no hp to heal" end
  if hp >= max then return false, hero.name .. " is not hurt" end
  local key
  if cb.active() then
    local why, t = not_its_turn(hero)
    if why then return false, why end
    if t then
      key = t.round .. "|" .. t.init .. "|" .. t.side
      local a = dm.map.data().attacked
      if a and a.turn == key and a[hero.id] then return false, hero.name .. " has already acted this turn" end
    end
  end
  local n, inv_key, row = potions(hero)
  if n < 1 then return false, hero.name .. " has no " .. POTION end
  if inv_key then
    dm.addon("inventory").set(inv_key, row, "qty", n - 1)
  else
    dm.campaign.edit("crawl: " .. hero.name .. " takes a potion from the stash", function(c)
      c.stash.items[POTION] = n > 1 and (n - 1) or nil
    end)
  end
  local heal = roll(NUM.potion_heal or "2d4+2", hero.name .. " drinks a potion")
  change_hp(hero.id, hp + heal)
  local now = math.min(max, hp + heal)
  fight_step((who and (who .. ": ") or "") .. hero.name .. " drinks a potion", { hero.name .. " drinks a potion of healing: +" .. (now - hp) .. " hp (" .. now .. "/" .. max .. ")" },
    function(_, data)
      if key then
        if data.attacked == nil or data.attacked.turn ~= key then data.attacked = { turn = key } end
        data.attacked[hero.id] = true
      end
    end)
  return true
end

-- ---- resting ----
-- out of a fight with no monster in sight the party rests, twice a depth:
-- each party hero heals half its max hp, a class with rest: full all of it
-- (one that is down gets up with it). 1 in 6 a wandering monster of this depth comes out of the dark, as
-- far off as the party can see: the party is on watch, so it acts first,
-- and the rest heals only when that fight is over (and the party stands)
local RESTS_PER_DEPTH, REST_RISK = NUM.rests_per_depth or 2, NUM.rest_risk_one_in or 6

local function rests_left() return RESTS_PER_DEPTH - (dm.map.data().rests or 0) end

local function party_on_map()
  local out = {}
  for _, p in ipairs(dm.map.pawns()) do
    if p.hero and p.side == "Player" and not p.hidden and party_type(p.template) then out[#out + 1] = p end
  end
  return out
end

local function can_rest()
  fresh_views()
  if not on_run_map() then return false, "the run's map is not open" end
  local d = dm.map.data()
  if d.in_fight or combat().active() then return false, "not in a fight" end
  if d.rest_pending then return false, "the party is already resting" end
  if rests_left() <= 0 then return false, "the party has rested " .. RESTS_PER_DEPTH .. " times at this depth: rest again further down" end
  local heroes_up, monsters = sides()
  if #heroes_up == 0 then return false, "no one is standing to keep watch" end
  for _, m in ipairs(monsters) do
    if sees_one(m, heroes_up) then return false, "a monster is in sight" end
  end
  return true
end

-- the rest's healing (now, or when the wandering monster's fight is over)
function finish_rest()
  local cb = combat()
  local parts, up = {}, {}
  for _, h in ipairs(party_on_map()) do
    local hp, max = cb.hp(h.id)
    if max then
      local c = class_of(h.template)
      local was_down = hp and hp <= 0
      -- half the max hp back (rules.json rest_heals), a class with rest: full all of it
      local gain = (c and c.rest_full) and max or math.max(1, math.floor(max * (NUM.rest_heals or 0.5)))
      local d = change_hp(h.id, math.max(hp or max, 0) + gain)
      if d > 0 then parts[#parts + 1] = h.name .. " +" .. d end
      if was_down then up[#up + 1] = h.name end
    end
  end
  local text = "the party rests" .. (#parts > 0 and (": " .. table.concat(parts, ", ")) or ": no one was hurt")
    .. (#up > 0 and (" (" .. table.concat(up, ", ") .. " get" .. (#up == 1 and "s" or "") .. " up)") or "")
  push_floats { { toast = text, color = HEAL_COLOR } }
  fight_step("the party rests", { text }, function(_, data) data.rest_pending = nil end)
end

-- a wandering monster of this depth where a hero can see it, as far from
-- the party as can be: its id, or nil (no room for one)
local function wandering_monster()
  local d = dm.map.data()
  local depth = d.depth or 1
  local fits = {}
  for _, m in ipairs(MONSTERS) do if lives_at(m, depth) then fits[#fits + 1] = m end end
  if #fits == 0 then return nil end
  local m = fits[math.random(1, #fits)]
  local ty = monster_type(m)
  if not ty then return nil end
  local heroes = party_on_map()
  local taken = {}
  for _, p in ipairs(dm.map.pawns()) do taken[p.x .. "," .. p.y] = true end
  local best, far = nil, -1
  for _, h in ipairs(heroes) do
    for _, c in ipairs(dm.map.seen_from(h.x, h.y, SIGHT * 5) or {}) do
      if not taken[c.x .. "," .. c.y] then
        local near = math.huge
        for _, o in ipairs(heroes) do near = math.min(near, cheb(c, o)) end
        if near <= SIGHT and (near > far or (near == far and math.random() < 0.3)) then best, far = c, near end
      end
    end
  end
  if not best then return nil end
  local id
  dm.map.build("crawl: a wandering " .. m.name, function(b)
    id = b.pawn { type = ty, x = best.x, y = best.y, hidden = false }
    local data = b.data()
    data.dm = data.dm or {}
    data.dm.monsters = data.dm.monsters or {}
    data.dm.monsters[id] = m.key
    data.dm.wanderer = id
    b.set_data(data)
  end)
  return id, m
end

local function rest(hero, who, force)
  local ok, why = can_rest()
  if not ok then return false, why end
  local ambush
  if force ~= nil then ambush = force
  else ambush = roll("1d" .. REST_RISK, "a wandering monster while " .. hero.name .. "'s party rests") == 1 end
  dm.map.edit("crawl: the party rests", function(data) data.rests = (data.rests or 0) + 1 end)
  if ambush then
    local id, m = wandering_monster()
    if id then
      fight_step((who and (who .. ": ") or "") .. "the party rests", { "while the party rests, a " .. m.name .. " comes out of the dark!" },
        function(_, data) data.rest_pending = true end)
      check_fight()
      if combat().active() then return true end
      -- it never saw the party after all: the rest goes on
    end
  end
  finish_rest()
  return true
end

local function pawn_by_id(id)
  for _, p in ipairs(dm.map.pawns()) do if p.id == id then return p end end
end

local function played_by(template)
  for _, t in ipairs(dm.campaign.pawn_types()) do if t.id == template then return t.played_by end end
end

local function plays(player, template)
  local by = played_by(template)
  return by ~= nil and string.lower(by) == string.lower(player)
end

-- in a fight: the hero's turn, and the hero is standing. nil when it may act
function not_its_turn(hero)
  local cb = combat()
  if not cb.active() then return nil end
  local t = cb.turn()
  if not t then return nil end
  local fighting = false
  for _, id in ipairs(t.pawns) do if id == hero.id then fighting = true end end
  if not fighting then return "it is not " .. hero.name .. "'s turn" end
  local hp = cb.hp(hero.id)
  if hp and hp <= 0 then return hero.name .. " is down" end
  return nil, t
end

-- ---- moving: a player's hero walks its route, and in a fight only so far a turn ----

-- feet each hero has walked this turn (the DM's app only, kept in memory: a
-- restart gives the turn's feet back). a hero back where it began the turn
-- (the DM undid its moves) has walked nothing
local walked = { key = nil, feet = {}, start = {} }

dm.on("player_move", function(player, p, from, to, route)
  if not on_run_map() then return true end
  if not route then return false, "there is no way there: walls are in the way" end
  if route.locked_doors > 0 then return false, "a locked door is in the way" end
  if route.closed_doors > 0 then return false, "a closed door is in the way: open it first" end
  if not (p.hero and p.side == "Player" and party_type(p.template)) then return true end
  local why, t = not_its_turn(p)
  if why then return false, why end
  if not t then return true end
  local key = t.round .. "|" .. t.init .. "|" .. t.side
  if walked.key ~= key then walked = { key = key, feet = {}, start = {} } end
  local start = walked.start[p.id]
  if not start then walked.start[p.id] = { x = from.x, y = from.y }
  elseif start.x == from.x and start.y == from.y then walked.feet[p.id] = 0 end
  local most = settings().move
  local used = walked.feet[p.id] or 0
  if used + route.feet > most then
    local left = math.max(0, most - used)
    return false, p.name .. " has " .. left .. " ft left to move this turn (" .. route.feet .. " ft there, " .. most .. " ft a turn)"
  end
  walked.feet[p.id] = used + route.feet
  return true
end)

-- ---- doors: a hero opens one on the edge of the cell it stands in ----

-- the shut doors next to a hero that players see
local function doors_at(hero)
  local out = {}
  for _, d in ipairs(doors_touching(hero)) do
    if not d.hidden and d.state ~= "open" then out[#out + 1] = d end
  end
  return out
end

local function open_door(hero, side, who)
  local d
  for _, x in ipairs(doors_touching(hero)) do
    if x.side == side and not x.hidden and (not d or d.state == "open") then d = x end
  end
  if not d then return false, "there is no door there" end
  if d.state == "open" then return false, "that door is open" end
  if d.state == "locked" then return false, "the door is locked" end
  local why, t = not_its_turn(hero)
  if why then return false, why end
  -- in a fight it is the hero's action for the turn (user)
  local key
  if t then
    key = t.round .. "|" .. t.init .. "|" .. t.side
    local a = dm.map.data().attacked
    if a and a.turn == key and a[hero.id] then return false, hero.name .. " has already acted this turn" end
  end
  fight_step((who and (who .. ": ") or "") .. hero.name .. " opens a door", { hero.name .. " opens a door" }, function(b, data)
    set_door(b, d, { state = "open" })
    if key then
      if data.attacked == nil or data.attacked.turn ~= key then data.attacked = { turn = key } end
      data.attacked[hero.id] = true
    end
  end)
  check_fight()
  return true
end

dm.on("player_action", function(player, action, a)
  if action ~= "attack" and action ~= "offhand" and action ~= "open_door" and action ~= "step_through" and action ~= "drink" and action ~= "rest" then return false, "crawl has no action " .. tostring(action) end
  if not on_run_map() then return false, "the run's map is not open" end
  local hero = pawn_by_id(a.hero)
  if not hero then return false, "that pawn is not on the map" end
  if not plays(player, hero.template) then return false, "you do not play " .. hero.name end
  if action == "open_door" then return open_door(hero, a.side, player) end
  if action == "step_through" then return step_through(hero) end
  if action == "drink" then return drink(hero, player) end
  if action == "rest" then return rest(hero, player) end
  local target = pawn_by_id(a.target)
  if not target or target.hidden then return false, "that pawn is not on the map" end
  return hero_attack(hero, target, player, action == "offhand")
end)

dm.on("combat.turn_changed", function() if on_run_map() then run_turns() end end)

dm.on("pawn_moved", function(p)
  if not on_run_map() then return end
  if p.hero and p.side == "Player" and party_type(p.template) then explore(p) end
  check_fight()
  if not acting and combat().active() then run_turns() end
end)

-- ---- what your heroes can do: buttons in the strip and in pawn menus ----

-- the heroes this app acts for: the DM every party hero (the host playing:
-- theirs), a player theirs
local function my_heroes()
  local out, me = {}, dm.player_name()
  local host = dm.is_dm() and dm.host_plays()
  for _, h in ipairs(dm.map.pawns()) do
    if h.hero and h.side == "Player" and not h.hidden then
      if host then
        if party_type(h.template) and plays(dm.host_name, h.template) then out[#out + 1] = h end
      elseif dm.is_dm() then
        if party_type(h.template) then out[#out + 1] = h end
      elseif plays(me, h.template) then
        out[#out + 1] = h
      end
    end
  end
  return out
end

-- a hero's gear to equip (outside fights, the inventory addon only): each
-- carried weapon or armour its class can use, not yet equipped. body armour
-- and a shield take the place of the one worn; weapons add (the best one is
-- the one it fights with). equipped gear the class can't use: put it away
local BODY = { light = true, medium = true, heavy = true }
local function slot_of(g)
  if g.kind ~= "armour" then return nil end
  local w = armour_class(g)
  if BODY[w] then return "body" end
  if w == "shield" then return "shield" end
  return nil
end
local function equip_buttons(h)
  local inv = dm.addon("inventory")
  if not inv then return {} end
  local key = inv.key_of_type(h.template)
  local holder = inv.holder(key)
  if not holder then return {} end
  local c = class_of(h.template)
  local equipped_group, standby = inv.config().equipped, inv.standby_group()
  local function move(it, group)
    local ok, why = inv.set(key, it.id, "group", group)
    if not ok then dm.status("crawl: " .. tostring(why), "warning") end
    return ok
  end
  local items, seen = {}, {}
  for _, it in ipairs(holder.items or {}) do
    if (it.kind == "weapon" or it.kind == "armour") and not seen[it.name .. tostring(it.equipped)] then
      seen[it.name .. tostring(it.equipped)] = true
      local g = { name = it.name, kind = it.kind, stats = (gear_spec(it.name) or {}).stats or it.stats or {} }
      local usable = can_use(c, g)
      if it.equipped and not usable then
        items[#items + 1] = { kind = "button", label = "put away " .. it.name, style = "quiet",
          tip = (c and c.name or "this hero") .. " can't use it: it does nothing equipped",
          on_click = function() move(it, standby) end }
      elseif not it.equipped and usable then
        local slot = slot_of(g)
        local swap = {}
        if slot then
          for _, o in ipairs(holder.items) do
            if o.equipped and o.kind == "armour" and slot_of({ name = o.name, kind = o.kind, stats = o.stats or {} }) == slot then swap[#swap + 1] = o end
          end
        end
        local what = it.kind == "weapon"
          and (g.stats.damage or "?") .. (((tonumber(g.stats.atk) or 0) ~= 0) and (", +" .. g.stats.atk .. " to hit") or "")
            .. (g.stats.two_handed and ", two-handed (no shield)" or "")
          or ("AC " .. (slot == "body" and "" or "+") .. tostring(g.stats.mod or "?"))
        local names = {}
        for _, o in ipairs(swap) do names[#names + 1] = o.name end
        items[#items + 1] = { kind = "button", label = "equip " .. it.name,
          tip = what .. (#names > 0 and ("; takes the place of " .. table.concat(names, ", ")) or ""),
          on_click = function()
            for _, o in ipairs(swap) do if not move(o, standby) then return end end
            move(it, equipped_group)
          end }
      end
    end
  end
  return items
end

local function do_attack(h, target, off)
  if not dm.is_dm() then dm.send(off and "offhand" or "attack", { hero = h.id, target = target.id }) return end
  local ok, why = hero_attack(h, target, nil, off)
  if not ok then dm.status("crawl: " .. why, "warning") else run_turns() end
end

local function do_open(h, side)
  if not dm.is_dm() then dm.send("open_door", { hero = h.id, side = side }) return end
  local ok, why = open_door(h, side)
  if not ok then dm.status("crawl: " .. why, "warning") end
end

-- a hero's buttons: attack each monster next to it (in a fight; only that
-- one when given), open each door on its cell's edges
local function hero_buttons(h, only, short)
  local items = {}
  local data = dm.map.data()
  -- in a fight: only on the hero's turn, and dimmed once it has acted
  local my_turn, acted = true, false
  if data.in_fight then
    my_turn = false
    for _, id in ipairs((data.turn and data.turn.pawns) or {}) do if id == h.id then my_turn = true end end
    acted = my_turn and data.attacked ~= nil and data.attacked.turn == data.turn.key and data.attacked[h.id] == true
  end
  if data.in_fight and my_turn then
    for _, m in ipairs(dm.map.pawns()) do
      if m.side == "Enemy" and not m.hidden and reach(h, m) and (not only or m.id == only) then
        items[#items + 1] = { kind = "button", label = (short and "attack " or (h.name .. " attacks ")) .. m.name, style = "primary",
          enabled = not acted, tip = acted and (h.name .. " has already acted this turn") or nil,
          on_click = function() do_attack(h, m) end }
      end
    end
    -- a Rogue's off-hand attack: after its attack, once
    local st = acted and hero_stats(h.template)
    if st and st.offhand and not data.attacked["off:" .. h.id] then
      for _, m in ipairs(dm.map.pawns()) do
        if m.side == "Enemy" and not m.hidden and reach(h, m) and (not only or m.id == only) then
          items[#items + 1] = { kind = "button", label = (short and "off-hand attack " or (h.name .. " off-hand attacks ")) .. m.name, style = "primary",
            tip = st.offhand.name .. ": attack +" .. st.offhand_attack .. ", " .. st.offhand.damage,
            on_click = function() do_attack(h, m, true) end }
        end
      end
    end
  end
  if only then return items end
  if short and my_turn then
    items[#items + 1] = { kind = "button", label = "drink a potion of healing", enabled = not acted,
      tip = acted and (h.name .. " has already acted this turn") or ((NUM.potion_heal or "2d4+2") .. " hp; in a fight it takes the hero's turn's action"),
      on_click = function()
        if not dm.is_dm() then dm.send("drink", { hero = h.id }) return end
        local ok, why = drink(h)
        if not ok then dm.status("crawl: " .. why, "warning") end
      end }
  end
  if short and not data.in_fight then
    for _, b in ipairs(equip_buttons(h)) do items[#items + 1] = b end
    local left = rests_left()
    items[#items + 1] = { kind = "button", label = "rest (" .. math.max(left, 0) .. " left at this depth)", enabled = left > 0 and not data.rest_pending,
      tip = left > 0 and "each hero heals half its max hp (a Fighter all; one that is down gets up); 1 in ".. (NUM.rest_risk_one_in or 6) .. " a wandering monster finds the party (the party acts first, and heals after)"
        or "the party has rested twice at this depth: rest again further down",
      on_click = function()
        if not dm.is_dm() then dm.send("rest", { hero = h.id }) return end
        local ok, why = rest(h)
        if not ok then dm.status("crawl: " .. why, "warning") end
      end }
  end
  local portal = dm.map.data().portal
  if portal and not dm.map.data().in_fight and cheb(h, portal) <= 1 then
    items[#items + 1] = { kind = "button", label = (short and "" or (h.name .. ": ")) .. "step through the portal", style = "primary",
      tip = "the whole party goes down to a new, harder dungeon",
      on_click = function()
        if not dm.is_dm() then dm.send("step_through", { hero = h.id }) return end
        local ok, why = step_through(h)
        if not ok then dm.status("crawl: " .. why, "warning") end
      end }
  end
  for _, d in ipairs(doors_at(h)) do
    if d.state == "locked" then
      items[#items + 1] = { kind = "text", style = "muted", text = (short and "" or (h.name .. ": ")) .. "the " .. SIDE_NAME[d.side] .. " door is locked" }
    elseif my_turn then
      items[#items + 1] = { kind = "button", label = (short and "open " or (h.name .. " opens ")) .. "the " .. SIDE_NAME[d.side] .. " door",
        enabled = not acted, tip = acted and (h.name .. " has already acted this turn") or (data.in_fight and "in a fight it takes the hero's action" or nil),
        on_click = function() do_open(h, d.side) end }
    end
  end
  return items
end

-- a pawn's menu: on a monster, your heroes next to it attack; on your hero,
-- what it can do
dm.pawn_menu.section {
  title = "crawl",
  build = function(p)
    local d = dm.map.data()
    local secret = d.dm
    local items = {}
    for _, h in ipairs(my_heroes()) do
      if h.id == p.id then
        for _, b in ipairs(hero_buttons(h, nil, true)) do items[#items + 1] = b end
        if #items == 0 then items[1] = { kind = "text", style = "muted", text = "nothing to do here: stand next to a door, or next to a monster in a fight" } end
        table.insert(items, 1, { kind = "text", style = "muted", text = stats_text(h.template) })
      elseif cheb(h, p) == 1 then
        for _, b in ipairs(hero_buttons(h, p.id)) do items[#items + 1] = b end
      end
    end
    if dm.is_dm() and not dm.host_plays() and secret and secret.monsters and secret.monsters[p.id] then
      local k = BY_KEY[secret.monsters[p.id]]
      if k then table.insert(items, 1, { kind = "text", style = "muted", text = "AC " .. k.ac .. " · attack +" .. k.attack .. " · " .. k.damage .. " · " .. k.xp .. " XP" }) end
    end
    return items
  end,
}

-- the strip, on the run's map: the latest log lines, then what your heroes can do
local strip = dm.strip { id = "crawl" }
local function draw_strip()
  local log = dm.map.data().log
  if not log or #log == 0 then strip.hide() return end
  local lines = { kind = "column" }
  for i = math.max(1, #log - 2), #log do
    local line = { kind = "text", text = log[i] }
    if i < #log then line.style = "muted" end
    lines[#lines + 1] = line
  end
  local buttons = { kind = "row" }
  for _, h in ipairs(my_heroes()) do
    for _, b in ipairs(hero_buttons(h)) do buttons[#buttons + 1] = b end
  end
  local items = { lines }
  if #buttons > 0 then items[2] = buttons end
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
  return "depth " .. run.depth .. ": " .. alive .. " monsters left, " .. chests .. " chests" .. (d.portal and ", the portal is open" or "")
end

function redraw()
  if not panel.shown() then if button then button.set { active = false } end return end
  local s = settings()
  -- each hero its own folding section: its name, its numbers under it, and
  -- its settings inside
  local rows = {}
  local names = { "no class" }
  for _, c in ipairs(CLASSES) do names[#names + 1] = c.name end
  for _, t in ipairs(heroes()) do
    local mine = t.played_by ~= nil and string.lower(t.played_by) == dm.host_name
    local going = s.party[t.id] ~= false
    local cl = class_of(t.id)
    local about = { stats_text(t.id) }
    if not going then about[#about + 1] = "stays behind" end
    if mine then about[#about + 1] = "yours" elseif t.played_by then about[#about + 1] = t.played_by .. " plays" end
    rows[#rows + 1] = { kind = "section", key = "hero:" .. t.id, title = t.name, collapsible = true, collapsed = true,
      description = table.concat(about, " · ") }
    rows[#rows + 1] = { kind = "row",
      { kind = "toggle", label = "goes on the run", value = going,
        on_change = function(v)
          dm.campaign.edit("crawl: " .. t.name .. (v and " joins the party" or " stays behind"), function(c)
            c.settings = c.settings or {}
            c.settings.party = c.settings.party or {}
            c.settings.party[t.id] = (not v) and false or nil
          end)
          redraw()
        end },
      (t.played_by and not mine) and { kind = "text", style = "muted", text = t.played_by .. " plays" }
        or { kind = "toggle", label = "your hero", value = mine,
          tip = "this hero is yours: the one you move and see through when you play as your heroes (host mode, below)",
          on_change = function(v) dm.campaign.set_played_by(t.id, v and dm.host_name or nil) redraw() end } }
    rows[#rows + 1] = { kind = "choice", style = "dropdown", label = "class", options = names, value = cl and cl.name or "no class",
      tip = classes_tip(),
      on_change = function(v)
        local c = CLASS_BY_NAME[v]
        dm.campaign.edit("crawl: " .. t.name .. (c and (" is a " .. c.name) or " has no class"), function(camp)
          camp.settings = camp.settings or {}
          camp.settings.class = camp.settings.class or {}
          camp.settings.class[t.id] = c and c.key or nil
        end)
        redraw()
      end }
  end
  if #rows == 0 then rows[1] = { kind = "text", style = "muted", text = "no Player heroes yet: add some in the pawn panel (side Player, hero)" } end
  local ui = {
    { kind = "section", title = "the run" },
    { kind = "text", text = run_text() },
    { kind = "button", label = "new run", style = "primary", slow = true,
      tip = "start over: a new dungeon at depth 1, the party back to level 1 with full hp and no loot", on_click = function() new_run(1, nil, true); redraw() end },
    { kind = "section", title = "the party", description = "the campaign's Player heroes: open one for who plays it, its class and whether it goes" },
  }
  for _, r in ipairs(rows) do ui[#ui + 1] = r end
  for _, r in ipairs {
    { kind = "section", title = "host mode", description = "off: you are the DM and see everything. on: the map shows only what your heroes (ticked \"your hero\" above) see, and you move them like a player" },
    { kind = "toggle", label = "play as your heroes", value = dm.host_plays(),
      tip = "the View menu's \"play as my heroes\" too; esc or a DM tool makes you the DM again",
      on_change = function(v) dm.set_host_plays(v) end },
    { kind = "section", title = "the dungeon" },
    { kind = "number", label = "rooms at depth 1", value = s.rooms, min = 4, max = 40,
      tip = "one more each depth down", on_change = function(v) set("rooms", math.floor(v), "crawl: " .. math.floor(v) .. " rooms") redraw() end },
    { kind = "number", label = "light radius (ft)", value = s.radius, min = 0, max = 240,
      tip = "how far the heroes see; 0: as far as walls allow", on_change = function(v) set("radius", math.floor(v), "crawl: light radius " .. math.floor(v)) redraw() end },
    { kind = "number", label = "hero move a turn (ft)", value = s.move, min = 5, max = 120,
      tip = "how far a player's hero walks on its turn in a fight", on_change = function(v) local ft = math.floor(v / 5) * 5 set("move", math.max(5, ft), "crawl: heroes move " .. math.max(5, ft) .. " ft a turn") redraw() end },
    { kind = "toggle", label = "each player sees only their own heroes", value = s.own_view,
      tip = "harder: players share nothing they see. off: the party shares one view", on_change = function(v) set("own_view", v, "crawl: " .. (v and "own view" or "shared view")) redraw() end },
  } do ui[#ui + 1] = r end
  -- test tools: make the party stronger, heal it, skip ahead
  ui[#ui + 1] = { kind = "section", title = "test tools", collapsible = true, collapsed = true,
    description = "for trying the game out: hero stats, healing, the way down" }
  local stats = dm.campaign.data().heroes or {}
  for _, t in ipairs(party()) do
    local st = hero_stats(t.id)
    local function put(field, value, what)
      dm.campaign.edit("crawl: " .. t.name .. " " .. what, function(c)
        c.heroes = c.heroes or {}
        c.heroes[t.id] = c.heroes[t.id] or {}
        c.heroes[t.id][field] = value
      end)
      redraw()
    end
    local xp = (stats[t.id] or {}).xp or 0
    ui[#ui + 1] = { kind = "row",
      { kind = "text", style = "label", text = t.name .. ": level " .. ((stats[t.id] or {}).level or 1) .. ", " .. xp .. " XP" },
      { kind = "button", label = "+100 XP", style = "quiet", tip = "and the level that comes with it (the hero on the run's map)",
        on_click = function()
          if not on_run_map() then dm.status("crawl: open the run's map first", "warning") return end
          local pawn
          for _, p in ipairs(dm.map.pawns()) do if p.template == t.id then pawn = p end end
          if not pawn then dm.status("crawl: " .. t.name .. " is not on this map", "warning") return end
          put("xp", xp + 100, "gets 100 XP")
          level_up(pawn)
          redraw()
        end } }
    ui[#ui + 1] = { kind = "row",
      { kind = "number", label = "AC", value = st.ac, min = 0, max = 40, on_change = function(v) put("ac", math.floor(v), "AC " .. math.floor(v)) end },
      { kind = "number", label = "attack +", value = st.attack, min = -5, max = 40, on_change = function(v) put("attack", math.floor(v), "attack +" .. math.floor(v)) end },
      { kind = "textbox", label = "damage", value = st.damage, placeholder = "1d8",
        tip = "these three win over the hero's class and gear until \"use gear\" (or a new run)",
        on_change = function(v)
          v = string.gsub(v or "", "%s", "")
          if not string.match(v, "^%d*d%d+[%+%-]?%d*$") then dm.status("crawl: damage is dice like 1d8 or 2d6+3", "warning") redraw() return end
          put("damage", v, "damage " .. v)
        end } }
    if st.cheats then
      ui[#ui + 1] = { kind = "button", label = "use " .. t.name .. "'s gear again", style = "quiet", tip = "drop the AC, attack and damage typed here",
        on_click = function()
          dm.campaign.edit("crawl: " .. t.name .. " uses their gear again", function(c)
            local h = c.heroes and c.heroes[t.id]
            if h then h.ac, h.attack, h.damage = nil, nil, nil end
          end)
          redraw()
        end }
    end
  end
  for _, r in ipairs {
    { kind = "row",
      { kind = "button", label = "heal the party", tip = "every party hero on the run's map back to full hp",
        on_click = function()
          if not on_run_map() then dm.status("crawl: open the run's map first", "warning") return end
          local cb = combat()
          for _, p in ipairs(dm.map.pawns()) do
            if p.hero and p.side == "Player" and party_type(p.template) then
              local _, max = cb.hp(p.id)
              if max then cb.set_hp(p.id, max) end
            end
          end
        end },
      { kind = "button", label = "open the portal", tip = "open it now, monsters or not",
        on_click = function()
          local ok, why = open_portal(true)
          if not ok and why then dm.status("crawl: " .. why, "warning") end
          redraw()
        end },
      { kind = "button", label = "go down now", slow = true, tip = "the party goes to a new dungeon one deeper",
        on_click = function() descend("the DM sends the party down") redraw() end } },
  } do ui[#ui + 1] = r end
  panel.set(ui)
  if button then button.set { active = true } end
end

dm.on("map_changed", function()
  show_floats()
  -- the DM took the last room's monsters away (or undid down to that): the portal
  if dm.is_dm() and on_run_map() then open_portal() end
  draw_strip()
  redraw()
end)
dm.on("addons_changed", redraw)

if dm.is_dm() then
  dm.provide {
    -- a new run; at depth 1 (or none) the party starts over too
    new_run = function(depth) return new_run(depth, nil, (depth or 1) == 1) end,
    -- a hero (pawn id, on the open map) takes the levels its XP has earned
    level_up = function(hero_id)
      local hero = pawn_by_id(hero_id)
      return hero ~= nil and level_up(hero)
    end,
    -- whether one pawn can hit another in melee (next to it, no wall between,
    -- no wall corner in the way)
    can_hit = function(a_id, b_id)
      local a, b = pawn_by_id(a_id), pawn_by_id(b_id)
      return a ~= nil and b ~= nil and reach(a, b)
    end,
    -- a hero attacks a monster next to it on its turn (the pawn menu's button)
    -- the party rests (a hero pawn id of it); ambush true / false: the
    -- wandering monster comes or not (left out: 1 in 6)
    rest = function(hero_id, ambush)
      local hero = pawn_by_id(hero_id)
      if not hero then return false, "that pawn is not on the map" end
      if ambush ~= nil then ambush = ambush == true end
      return rest(hero, nil, ambush)
    end,
    -- off: a Rogue's off-hand attack (after its attack)
    attack = function(hero_id, target_id, off)
      local hero, target = pawn_by_id(hero_id), pawn_by_id(target_id)
      if not hero or not target then return false, "that pawn is not on the map" end
      local ok, why = hero_attack(hero, target, nil, off == true)
      if ok then run_turns() end
      return ok, why
    end,
  }
end

draw_strip()
redraw()
