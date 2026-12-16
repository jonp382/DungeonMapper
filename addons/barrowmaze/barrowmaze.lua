-- barrowmaze: a friend's Barrowmaze (Labyrinth Lord) workbook as an addon
-- (agent/barrowmaze.md).
--
-- HOME-BREWED: a home-brewed version of Barrowmaze / Labyrinth Lord, made for
-- a group of friends.
-- this part: the character sheet (the
-- Party sheet's columns), its numbers worked out as the workbook does, and
-- the import of the workbook's state.
--
-- campaign data:
--   characters[type id] = { class, xp, hp, max_hp, follower, share,
--     stats = { str, dex, con, int, wis, cha }, skills = { { name, add, to } },
--     spells = { { name, lost } }, bio = { race, alignment, deity, age, height,
--     background, occupation, languages = { } }, note }
--     (every type is Player here: followers too, so the players see them)
--     reserve (the character's own bank, gp), present (at the table, for
--     selling loot)
--   spending_log = { { who, kind = "spent" | "frivolous" | "to group", gp, date, day } }
--   group_pot: the party's pot (an old player_shares is no longer read:
--     each player character here is a share of 1)
--   loot_log = { { date, day, name, weight, cost, who } }: loot sold at banking
--   grave = { { name, level, class, race, days, death_day, cause, method, hp, stats } }
--   calendar = { { day, ended, lodging, characters = { "Ana Day 3" }, followers = { }, notes = { } } }
--     (no player names: only the characters)
--     day: the in-game date as the workbook keeps it, an Excel date number
--     (883 is Sun Jun 1); the latest day is the last one ended
-- a character's things are the inventory addon's (equipped, gear, loot, gp).
local dm = ...
local inv = dm.addon("inventory")
local dice = dm.addon("dice")
local equip = dm.addon("equipment")

local rules = assert(dm.json.decode(assert(dm.files.bundled("rules.json"))), "rules.json is not json")
-- the stats of Barrowmaze's weapons and armour, for the DM's item catalog
-- (the items themselves are the campaign's: the workbook import brings its shop)
inv.item_fields("weapon", {
  { key = "damage", label = "damage", type = "text" }, { key = "range", label = "range", type = "text" },
  { key = "skill", label = "skill", type = "choice", options = { "STR", "DEX" } }, { key = "atk", label = "atk bonus", type = "number" },
  { key = "properties", label = "properties", type = "text" },
})
inv.item_fields("armour", {
  { key = "mod", label = "AC", type = "number" }, { key = "dex_cap", label = "dex cap", type = "optional number" },
  { key = "properties", label = "properties", type = "text" },
})

local STATS = { "str", "dex", "con", "int", "wis", "cha" }
local STAT_LABEL = { str = "STR", dex = "DEX", con = "CON", int = "INT", wis = "WIS", cha = "CHA" }

local CLASSES, CLASS_NAMES = {}, {}
for _, c in ipairs(rules.classes) do CLASSES[c.name] = c; CLASS_NAMES[#CLASS_NAMES + 1] = c.name end

-- a spell's DC: the first row of the spell table with its name (as the
-- workbook's SpellDC looks it up, whoever casts it)
local DC_OF = {}
for _, s in ipairs(rules.spell_dcs) do
  if DC_OF[s.spell] == nil then DC_OF[s.spell] = s.dc end
end
-- the spell list (Barrowmaze's spells, with descriptions): by name, the
-- first list's. a spell the table has no DC for: 10 + its tier (user)
local SPELL_INFO = {}
for _, s in ipairs(rules.spells) do
  if SPELL_INFO[s.name] == nil then SPELL_INFO[s.name] = s end
  if DC_OF[s.name] == nil then DC_OF[s.name] = 10 + s.tier end
end
local SPELL_NAMES = {}
for name in pairs(DC_OF) do SPELL_NAMES[#SPELL_NAMES + 1] = name end
table.sort(SPELL_NAMES)

-- ---- the workbook's numbers (agent/barrowmaze.md "Formulas checked") ----

local function mod(score) return math.floor(((score or 10) - 10) / 2) end
local function signed(n) return (n >= 0 and "+" or "") .. n end
local function fmt(n)
  if n == math.floor(n) then return tostring(math.floor(n)) end
  local s = string.format("%.2f", n):gsub("0+$", ""):gsub("%.$", "")
  return s
end

-- the level for some XP (0 for MAA, torchbearers, no class), and the next level's XP
local function level_of(c)
  local cl = CLASSES[c.class]
  if not cl or not cl.hit_die then return 0, nil end
  local lv, nxt = 1, nil
  for i, row in ipairs(rules.levels) do
    if (c.xp or 0) >= row.xp then lv = row.level; nxt = rules.levels[i + 1] and rules.levels[i + 1].xp or nil end
  end
  return lv, nxt
end

local function title_of(c, lv)
  local al = c.bio and c.bio.alignment
  local t = al and rules.titles[al] and rules.titles[al][c.class] and rules.titles[al][c.class][tostring(lv)]
  return t and ("The " .. t) or nil
end

-- skills and talents: the numbers added "to" something (Melee, AC, Casting ...)
-- c.gear_adds and c.gear_sets: what the character's equipped magic items
-- add and set (characters(), below; never saved on the character)
local function bonus(c, to)
  local sum = 0
  for _, s in ipairs(c.skills or {}) do
    if type(s.add) == "number" and type(s.to) == "string" and s.to:lower() == to:lower() then sum = sum + s.add end
  end
  for _, g in ipairs(c.gear_adds or {}) do
    if g.to:lower() == to:lower() then sum = sum + g.add end
  end
  return sum
end

-- max hp: the one typed, with what skills add to HP (a dwarf's +2)
local function max_hp_of(c) return c.max_hp and (c.max_hp + bonus(c, "HP")) or nil end

-- the highest value an equipped item sets this to ("DEX", "AC"), and the item's name
local function set_by(c, to)
  local best, name
  for _, g in ipairs(c.gear_sets or {}) do
    if g.to:lower() == to:lower() and (not best or g.value > best) then best, name = g.value, g.name end
  end
  return best, name
end

-- the skills adding to something, each with its name (a number's math)
local function bonus_parts(c, to)
  local out = {}
  for _, s in ipairs(c.skills or {}) do
    if type(s.add) == "number" and type(s.to) == "string" and s.to:lower() == to:lower() and s.add ~= 0 then
      out[#out + 1] = { (s.name ~= "" and s.name or "a skill"), s.add }
    end
  end
  for _, g in ipairs(c.gear_adds or {}) do
    if g.to:lower() == to:lower() and g.add ~= 0 then out[#out + 1] = { g.name .. " (equipped)", g.add } end
  end
  return out
end

-- the skills that are not a number: "ADV" to Turn Undead and the like
local function notes_of(c)
  local out = {}
  for _, s in ipairs(c.skills or {}) do
    if type(s.add) ~= "number" and ((s.add or "") ~= "" or (s.to or "") ~= "") then
      out[#out + 1] = (s.add ~= "" and (s.add .. " ") or "") .. (s.to ~= "" and ("on " .. s.to) or "") .. (s.name ~= "" and (" (" .. s.name .. ")") or "")
    end
  end
  return out
end

-- the score typed on the sheet, and with skills ("+2 STR" from a talent)
-- the workbook's scores already hold the skills' bonuses ("Gloves of
-- Dexterity" +4 in DEX 18): the score typed here is without them
local function scores_apart(c)
  for _, sk in ipairs(c.skills or {}) do
    local st = type(sk.add) == "number" and type(sk.to) == "string" and sk.to:lower() or nil
    if st and STAT_LABEL[st] and c.stats and c.stats[st] then c.stats[st] = c.stats[st] - sk.add end
  end
end

local function base_stat(c, s) return (c.stats and c.stats[s]) or 10 end
-- with an equipped item that sets it (gloves of DEX 18): the higher of the two (user)
local function stat(c, s)
  local v = base_stat(c, s) + bonus(c, STAT_LABEL[s])
  local set = set_by(c, STAT_LABEL[s])
  return set and math.max(v, set) or v
end

-- a talent table entry that is a choice of its own: its options. "this or
-- that" and "+2 STR/DEX/CON" (one of them) both are
local function or_options(text)
  text = tostring(text or "")
  local parts = {}
  if text:find(" or ", 1, true) then
    for part in (text .. " or "):gmatch("(.-) or ") do
      part = part:match("^%s*(.-)%s*$")
      if part ~= "" then parts[#parts + 1] = part end
    end
  else
    parts = { text }
  end
  local out = {}
  for _, part in ipairs(parts) do
    local head, list, tail = part:match("^(.-)(%u%u%u/[%u/]+)(.*)$")
    if head then
      for one in list:gmatch("[^/]+") do out[#out + 1] = head .. one .. tail end
    else
      out[#out + 1] = part
    end
  end
  return #out > 1 and out or nil
end

-- a talent as skills: the ones that are plain numbers count (user: "+1 all
-- attacks" should add to attacks, "+2 STR" to STR); the rest are notes
local TALENT_BONUS = {
  ["all attacks"] = { "Attack" }, ["melee attacks"] = { "Melee" }, ["ranged attacks"] = { "Ranged" },
  ["melee dmg"] = { "MEL DMG" }, ["ranged dmg"] = { "RNG DMG" }, ["spellcasting checks"] = { "Casting" },
  ["all attacks and damage"] = { "Attack", "DMG" }, ["ac from one chosen armour"] = { "AC" },
  str = { "STR" }, dex = { "DEX" }, con = { "CON" }, int = { "INT" }, wis = { "WIS" }, cha = { "CHA" },
}
local function talent_skills(t)
  local n, what = tostring(t):match("^%+(%d+) (.+)$")
  local to = what and TALENT_BONUS[what:lower()]
  if not to then return { { name = t, add = "", to = "" } } end
  local out = {}
  for _, target in ipairs(to) do out[#out + 1] = { name = t, add = tonumber(n), to = target } end
  return out
end

-- the talents a class can take (its 2d6 table's entries, each once; "choose
-- talent or X" is X here: choosing a talent is this list)
local function class_talents(class, no_points)
  local tab = rules.talents[class]
  local out, seen = {}, {}
  if not tab then return out end
  for k = 2, 12 do
    local e = tab[tostring(k)]
    if e then
      local rest = e:match("^Choose talent or (.+)$")
      if rest then e = rest end
      local points = no_points and e:match("^%+%d+ distributable stats?$")
      if not seen[e] and not e:match("^Choose a talent") and not points then seen[e] = true; out[#out + 1] = e end
    end
  end
  return out
end

-- speed by load: under half the capacity 40', then 30', 20', 10', 0' at or
-- over it; the weight where the next drop comes (nil at 0')
local function speed_for(capacity, weight)
  local load = capacity > 0 and weight / capacity or 99
  if load < 0.5 then return 40, capacity * 0.5
  elseif load < 0.75 then return 30, capacity * 0.75
  elseif load < 0.875 then return 20, capacity * 0.875
  elseif load < 1 then return 10, capacity end
  return 0, nil
end
local function capacity_of(c)
  return (stat(c, "str") + (c.class == "Fighter" and math.max(mod(stat(c, "con")), 0) or 0) + 3) * 10
end

local function numbers(type_id, c)
  local key = inv.key_of_type(type_id)
  local h = inv.holder(key) or { weight = 0, items = {} }
  local n = { level = 0 }
  n.level, n.next_xp = level_of(c)
  n.title = title_of(c, n.level)
  local strm, dexm, conm = mod(stat(c, "str")), mod(stat(c, "dex")), mod(stat(c, "con"))
  -- carrying: (STR + CON mod for a Fighter + 3) x 10; speed by load
  n.weight = h.weight
  n.capacity = capacity_of(c)
  n.speed = speed_for(n.capacity, n.weight)
  local steps = { [40] = { 0, 0.5 }, [30] = { 0.5, 0.75 }, [20] = { 0.75, 0.875 }, [10] = { 0.875, 1 }, [0] = { 1, nil } }
  n.band = { n.capacity * steps[n.speed][1], steps[n.speed][2] and n.capacity * steps[n.speed][2] or nil }
  n.load_steps = { { 40, n.capacity * 0.5 }, { 30, n.capacity * 0.75 }, { 20, n.capacity * 0.875 }, { 10, n.capacity } }
  -- AC: worn armour's mods + DEX mod up to the lowest Dex Cap + skills "AC"
  local armour = equip.armour(key)
  local ac, cap = 0, nil
  for _, a in ipairs(armour) do
    local st = a.stats or {}
    ac = ac + (st.mod or 0)
    if type(st.dex_cap) == "number" then cap = cap and math.min(cap, st.dex_cap) or st.dex_cap end
  end
  if #armour == 0 then ac = 10 end
  local dex = math.max(dexm, 0)
  n.ac = ac + (cap and math.min(cap, dex) or dex) + bonus(c, "AC")
  local ac_set = set_by(c, "AC")
  if ac_set and ac_set > n.ac then n.ac_worked, n.ac = n.ac, ac_set end
  n.ac_dex, n.ac_cap = cap and math.min(cap, dex) or dex, cap
  n.armour = armour
  -- to hit, attacks
  n.melee = strm + bonus(c, "Melee") + bonus(c, "Attack")
  n.ranged = dexm + bonus(c, "Ranged") + bonus(c, "Attack")
  n.mods = { str = strm, dex = dexm, con = conm }
  n.mel_dmg = bonus(c, "DMG") + bonus(c, "MEL DMG")
  n.rng_dmg = bonus(c, "DMG") + bonus(c, "RNG DMG")
  n.attacks = {}
  for _, w in ipairs(equip.weapons(key)) do
    local st = w.stats or {}
    local atk = st.atk or 0
    local melee = (st.range or ""):sub(1, 3) == "Mel"
    local extra = atk + bonus(c, "DMG") + (melee and bonus(c, "MEL DMG") or bonus(c, "RNG DMG"))
    n.attacks[#n.attacks + 1] = { id = w.id, name = w.name, hit = ((st.skill == "STR") and n.melee or n.ranged) + atk,
      damage = (st.damage or "?") .. (extra ~= 0 and signed(extra) or ""), range = st.range, properties = st.properties, melee = melee, atk = atk, skill = st.skill }
  end
  -- casting: skills "Casting" + the class's casting stat mod; DC = the spell's DC - that
  local cl = CLASSES[c.class]
  n.casting = bonus(c, "Casting") + ((cl and cl.casting) and mod(stat(c, cl.casting)) or 0)
  n.spells = {}
  for i, sp in ipairs(c.spells or {}) do
    local base = (sp.name or ""):match("^(.-) %(") or sp.name or ""
    local dc = DC_OF[base]
    n.spells[#n.spells + 1] = { index = i, name = sp.name, lost = sp.lost == true, dc = dc and (dc - n.casting) or nil, base_dc = dc,
      color = sp.color, icon = sp.icon }
  end
  n.notes = notes_of(c)
  return n
end

-- ---- characters: reading and changing ----

-- what a character's equipped items add and set: catalog entries' stats.adds
-- ({ to, add }) and stats.sets ({ to, value }) (the magic item panel's)
local function gear_effects(type_id)
  local adds, sets = {}, {}
  local h = inv.holder(inv.key_of_type(type_id))
  for _, it in ipairs(h and h.items or {}) do
    local st = it.equipped and type(it.stats) == "table" and it.stats or nil
    if st then
      for _, a in ipairs(type(st.adds) == "table" and st.adds or {}) do
        if type(a) == "table" and type(a.add) == "number" and type(a.to) == "string" then adds[#adds + 1] = { name = it.name, add = a.add, to = a.to } end
      end
      for _, x in ipairs(type(st.sets) == "table" and st.sets or {}) do
        if type(x) == "table" and type(x.value) == "number" and type(x.to) == "string" then sets[#sets + 1] = { name = it.name, value = x.value, to = x.to } end
      end
    end
  end
  return adds, sets
end

local function characters()
  local all = dm.campaign.data().characters or {}
  for id, c in pairs(all) do
    if type(c) == "table" then c.gear_adds, c.gear_sets = gear_effects(id) end
  end
  return all
end
local function character(type_id) return characters()[type_id] end

local function find_type(id)
  for _, t in ipairs(dm.campaign.pawn_types()) do if t.id == id then return t end end
end

local function name_of(type_id)
  local t = find_type(type_id)
  return t and t.name or type_id
end

-- what can be changed, and the kind of value it takes
local FIELDS = {
  hp = "number", max_hp = "number", xp = "number", class = "string", note = "string",
  follower = "boolean", share = "number",
  ["stats.str"] = "number", ["stats.dex"] = "number", ["stats.con"] = "number",
  ["stats.int"] = "number", ["stats.wis"] = "number", ["stats.cha"] = "number",
  ["bio.race"] = "string", ["bio.alignment"] = "string", ["bio.deity"] = "string", ["bio.age"] = "string",
  ["bio.height"] = "string", ["bio.background"] = "string", ["bio.occupation"] = "string", ["bio.languages"] = "table",
  skills = "table", spells = "table",
}
FIELDS.reserve = "number"; FIELDS.present = "boolean"
-- a follower's hire date (an in-game date number): pay day every 7 days after it
FIELDS.hired = "number"
-- hp lost since the last reset (user): every drop adds to it, healing does
-- not take it off. only shown; nothing changes hp by itself
FIELDS.lost = "number"
local DM_ONLY = { follower = true, share = true, reserve = true, present = true, hired = true }

local function clean_list(v, fields)
  local out = {}
  for _, x in ipairs(v) do
    if type(x) == "table" then
      local r = {}
      for f, kind in pairs(fields) do
        if kind == "any" then r[f] = (type(x[f]) == "number" or type(x[f]) == "string") and x[f] or ""
        elseif type(x[f]) == kind then r[f] = x[f] end
      end
      out[#out + 1] = r
    end
  end
  return out
end

local on_level_up -- the sheet's floating text (below)
local hired_text -- a hire date as the step names it (the calendar part, below)

local function apply_set(type_id, field, value, who)
  local kind = FIELDS[field]
  if not kind then return false, "it can not change that" end
  if type(value) ~= kind then return false, field .. " must be a " .. kind end
  if field == "skills" then value = clean_list(value, { name = "string", add = "any", to = "string" }) end
  if field == "spells" then value = clean_list(value, { name = "string", lost = "boolean", color = "string", icon = "string" }) end
  if field == "bio.languages" then
    local l = {}
    for _, x in ipairs(value) do if type(x) == "string" and x ~= "" then l[#l + 1] = x end end
    value = l
  end
  if kind == "number" then
    value = math.floor(value * 100 + 0.5) / 100
    if field ~= "reserve" and field ~= "xp" then value = math.max(0, value) end
    if field == "hp" then value = math.max(0, math.min(value, max_hp_of(character(type_id) or {}) or value)) end
  end
  local shown = kind == "table" and "" or (" " .. tostring(value))
  if field == "hired" and hired_text then shown = " " .. hired_text(value >= 1 and value or nil) end
  local label = field:gsub("^stats%.", ""):gsub("^bio%.", ""):gsub("_", " ")
  local before = level_of(character(type_id) or {})
  dm.campaign.edit((who and (who .. ": ") or "") .. name_of(type_id) .. "'s " .. label .. shown, function(d)
    d.characters = d.characters or {}
    local c = d.characters[type_id] or {}
    d.characters[type_id] = c
    local a, b = field:match("^(%w+)%.(%w+)$")
    if field == "hired" and value < 1 then value = nil end -- no hire date
    if field == "hp" then
      local before_hp = c.hp or max_hp_of(c) or value
      if value < before_hp then c.lost = (c.lost or 0) + (before_hp - value) end
    end
    if a then c[a] = c[a] or {}; c[a][b] = value else c[field] = value end
  end)
  local after = level_of(character(type_id) or {})
  if after > before and on_level_up then on_level_up(type_id, after) end
  return true
end

-- the DM's copy changes it; a player's goes to the DM
local function set(type_id, field, value)
  if dm.is_dm() then return apply_set(type_id, field, value) end
  if dm.send("set", { char = type_id, field = field, value = value }) then return true end
  return false, "not joined"
end

local function report(ok, why) if not ok and why then dm.status("barrowmaze: " .. why, "warning") end end

local guild_action -- the guild hall's (below)
local calendar_action -- the calendar's (below)
local spend -- spending's (below)

dm.on("player_action", function(player, action, a)
  if action == "guild" then return guild_action(player, a) end
  if action == "calendar" then return calendar_action(player, a) end
  if action == "spend" then
    local t = type(a.char) == "string" and find_type(a.char)
    if not t or t.side ~= "Player" then return false, "that is not a player's character" end
    return spend(a.char, type(a.rows) == "table" and a.rows or { { gp = a.gp, kind = a.kind } }, player)
  end
  if action ~= "set" then return false, "it has no action " .. action end
  local t = type(a.char) == "string" and find_type(a.char)
  if not t then return false, "which character?" end
  if t.side ~= "Player" then return false, "that is not a player's character" end
  if not character(a.char) then return false, "that pawn has no character yet" end
  if DM_ONLY[a.field] then return false, "only the DM changes that" end
  return apply_set(a.char, a.field, a.value, player)
end)

-- the combat addon's health: a character's hp is the sheet's
dm.provide {
  hp = function(type_id)
    local c = character(type_id)
    if not c or not c.max_hp then return nil end
    local max = max_hp_of(c)
    return math.min(c.hp or max, max), max, 0
  end,
  set_hp = function(type_id, value)
    local t = find_type(type_id)
    if type(value) ~= "number" or not character(type_id) or not t or not (dm.is_dm() or t.side == "Player") then return false end
    set(type_id, "hp", math.floor(value))
    return true
  end,
  -- the sheet's numbers, for other addons
  numbers = function(type_id)
    local c = character(type_id)
    return c and numbers(type_id, c) or nil
  end,
}

-- ---- the sheet ----

local function editable(type_id)
  local t = find_type(type_id)
  return t and (dm.is_dm() or t.side == "Player")
end

local function field_box(type_id, label, value, field, opts)
  opts = opts or {}
  if not editable(type_id) or (DM_ONLY[field] and not dm.is_dm()) then
    return { kind = "text", text = label .. " " .. tostring(value or ""), style = "body" }
  end
  if FIELDS[field] == "number" then
    return { kind = "number", label = label, value = value or 0, min = opts.min or 0, max = opts.max or 9999999, relative = opts.relative,
      tip = opts.tip, on_change = function(v) report(set(type_id, field, v)) end }
  end
  if opts.dropdown then
    return { kind = "choice", style = "dropdown", label = label, options = opts.dropdown, value = value or "", tip = opts.tip,
      on_change = function(v) report(set(type_id, field, v)) end }
  end
  return { kind = "textbox", label = label, value = value or "", suggestions = opts.suggestions, tip = opts.tip,
    on_change = function(v) report(set(type_id, field, v)) end }
end

local function header(type_id, c, n)
  local line = c.class .. (n.level > 0 and (" " .. n.level) or "") .. (n.title and (" · " .. n.title) or "")
  return { kind = "text", text = name_of(type_id) .. " · " .. line, style = "strong" }
end

local function hp_part(type_id, c)
  local row = { kind = "row",
    field_box(type_id, "hp (of " .. fmt(max_hp_of(c) or 0) .. ")", c.hp or max_hp_of(c) or 0, "hp", { relative = true, max = max_hp_of(c) or 9999 }),
    field_box(type_id, bonus(c, "HP") ~= 0 and ("max hp, " .. signed(bonus(c, "HP")) .. " from skills") or "max hp", c.max_hp or 0, "max_hp", { min = 0 }) }
  if (c.lost or 0) <= 0 then return row end
  -- what was lost, for the players to rest it back (user: the app never heals by itself)
  local lost = { kind = "row",
    { kind = "text", text = "lost " .. fmt(c.lost) .. " HP · recovers " .. level_of(c) .. " a day", style = "muted",
      tip = "every drop in hp adds to it; healing does not take it off" } }
  if editable(type_id) then
    lost[#lost + 1] = { kind = "button", label = "reset", style = "quiet", tip = "lost back to 0 (hp does not change)",
      on_click = function() report(set(type_id, "lost", 0)) end }
  end
  return { kind = "column", row, lost }
end

local function stat_text(label, value, tip) return { kind = "text", text = label .. " " .. value, style = "strong", tip = tip } end

-- the sheet's sections, folded or not (the app keeps it by section key)
local function sheet_section(key, title, description, folded)
  return { kind = "section", key = "sheet-" .. key, title = title, description = description, collapsible = true, collapsed = folded or false }
end

-- ---- the calendar's days, and the grave ----

local bury_forms = {}
local bury

local function calendar() return dm.campaign.data().calendar or {} end

local MONTHS = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }
local WEEKDAYS = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" }
local function idiv(a, b) return math.floor(a / b) end
-- a date number's year, month and day of the month
local function ymd(serial)
  local z = serial - 25569 + 719468
  local era = idiv((z >= 0 and z or z - 146096), 146097)
  local doe = z - era * 146097
  local yoe = idiv((doe - idiv(doe, 1460) + idiv(doe, 36524) - idiv(doe, 146096)), 365)
  local doy = doe - (365 * yoe + idiv(yoe, 4) - idiv(yoe, 100))
  local mp = idiv((5 * doy + 2), 153)
  local d = doy - idiv((153 * mp + 2), 5) + 1
  local m = mp < 10 and mp + 3 or mp - 9
  return yoe + era * 400 + (m <= 2 and 1 or 0), m, d
end
-- a year, month and day as a date number
local function serial_ymd(y, m, d)
  y = m <= 2 and y - 1 or y
  local mm = m <= 2 and m + 9 or m - 3
  local era = idiv(y, 400)
  local yoe = y - era * 400
  local doy = idiv((153 * mm + 2), 5) + d - 1
  local doe = yoe * 365 + idiv(yoe, 4) - idiv(yoe, 100) + doy
  return era * 146097 + doe - 719468 + 25569
end

-- the in-game calendar (user, Dec 14): every month is days 1 to 28 and
-- starts on a Sunday, so a month is a 4 x 7 grid. days are kept as the
-- workbook's date numbers (883 is Jun 1), which already skip the 29th to the
-- 31st; counting goes by the calendar's own days: the day after the 28th is
-- the next month's 1st
local function cal_index(serial)
  local y, m, d = ymd(serial)
  return (y * 12 + m - 1) * 28 + math.min(d, 28) - 1
end
local function cal_serial(i)
  local months = idiv(i, 28)
  return serial_ymd(idiv(months, 12), months % 12 + 1, i % 28 + 1)
end
local function next_day(serial) return cal_serial(cal_index(serial) + 1) end
-- 0 for Sunday: the day of the month says it
local function weekday(serial) local _, _, d = ymd(serial); return (math.min(d, 28) - 1) % 7 end

-- an in-game date as "Sun Jun 1"
local function date_of(serial)
  if type(serial) ~= "number" then return "?" end
  local _, m, d = ymd(serial)
  return WEEKDAYS[weekday(serial) + 1] .. " " .. MONTHS[m] .. " " .. d
end
hired_text = function(v) return v and date_of(v) or "none" end

-- "Jun 1" as its month and day (days 1 to 28), or nil
local function month_day(text)
  local mon, d = tostring(text):match("^%s*(%a%a%a)%a*%.?%s+(%d+)%s*$")
  if not mon then return nil end
  local m
  for i, name in ipairs(MONTHS) do if name:lower() == mon:lower() then m = i end end
  d = tonumber(d)
  if not m or d < 1 or d > 28 then return nil end
  return m, d
end

-- "Jun 1" (any year: the workbook's is 1902) as a date number
local function serial_of(text)
  local m, d = month_day(text)
  if not m then return nil end
  return serial_ymd(m <= 2 and 1903 or 1902, m, d)
end

-- the latest day: the last one ended (its index and date number)
local function latest()
  local days, at = calendar(), nil
  for i, day in ipairs(days) do if day.ended then at = i end end
  return at, at and days[at].day or nil
end
local function current_day() local _, day = latest(); return day end

-- the day being played: the one after the last ended (nil before the calendar starts)
local function playing_day()
  local days = calendar()
  local at = latest() or 0
  if days[at + 1] then return days[at + 1].day end
  return days[at] and next_day(days[at].day) or nil
end

-- "Jun 1" as the date number of that day nearest the day being played (the
-- calendar runs past a year; the year is never typed)
local function serial_near(text)
  local m, d = month_day(text)
  if not m then return nil end
  local here = playing_day() or serial_of("Jun 1")
  local y = ymd(here)
  local best
  for yy = y - 1, y + 1 do
    local sv = serial_ymd(yy, m, d)
    if not best or math.abs(cal_index(sv) - cal_index(here)) < math.abs(cal_index(best) - cal_index(here)) then best = sv end
  end
  return best
end

-- the campaign's day count (the grave's "death day": 1 is the first day)
local function day_count(serial)
  local first = calendar()[1]
  return (first and type(first.day) == "number" and type(serial) == "number") and (cal_index(serial) - cal_index(first.day) + 1) or nil
end

-- the most days a character's calendar entries count (its "day")
local function days_lived(names)
  local most = 0
  for _, day in ipairs(calendar()) do
    local list = {}
    for _, v in ipairs(day.characters or {}) do list[#list + 1] = v end
    for _, v in ipairs(day.followers or {}) do list[#list + 1] = v end
    for _, v in ipairs(list) do
      local e = type(v) == "table" and v or nil
      local who, n
      if e then who, n = tostring(e.name or ""), tonumber(e.day)
      else who, n = tostring(v):match("^(.-) Day (%d+)$"); n = tonumber(n) end
      if who and n then
        for _, name in ipairs(names) do
          local first = (name or ""):match("^(%S+)")
          if first and who:lower():sub(1, #first) == first:lower() then most = math.max(most, n) end
        end
      end
    end
  end
  return most
end

bury = function(type_id, cause, method)
  local c = character(type_id)
  if not c or not dm.is_dm() then return end
  local name = name_of(type_id)
  local entry = { name = name, level = level_of(c), class = c.class, race = c.bio and c.bio.race or "",
    days = days_lived({ name, c.sheet_name }), death_day = day_count(current_day()), cause = cause, method = method, hp = c.max_hp, stats = c.stats }
  dm.campaign.edit(name .. " goes to the grave", function(d)
    d.grave = d.grave or {}
    d.grave[#d.grave + 1] = entry
    d.characters[type_id] = nil
  end)
  dm.status(name .. " goes to the grave", "info")
end

-- skills: a number added to one of these, or a note (ADV on Perception)
local SKILL_TARGETS = { "Attack", "Melee", "Ranged", "DMG", "MEL DMG", "RNG DMG", "AC", "HP", "Casting", "STR", "DEX", "CON", "INT", "WIS", "CHA" }
local skill_pick = nil
local adding = nil -- adding a talent: { entry, option }
local custom = nil -- adding a custom bonus: { name, bonus, add, to, what, on }
local draw_sheet

-- the targets, with one typed before that is not among them ("str")
local function to_options(cur)
  for _, t in ipairs(SKILL_TARGETS) do if cur and t:lower() == tostring(cur):lower() then return SKILL_TARGETS end end
  if (cur or "") == "" then return SKILL_TARGETS end
  local l = { cur }
  for _, t in ipairs(SKILL_TARGETS) do l[#l + 1] = t end
  return l
end

local function skill_line(s)
  if type(s.add) == "number" then return signed(s.add) .. " to " .. (s.to or "?") end
  local add = tostring(s.add or "")
  return (add ~= "" and add or "a note") .. ((s.to or "") ~= "" and (" on " .. s.to) or "")
end

-- "+2 distributable stats": how many points, or nil
local function distributable(text)
  local k = tostring(text or ""):match("^%+(%d+) distributable stats?$")
  return k and tonumber(k) or nil
end

-- the distributable stats picker (user, a drawing like Baldur's Gate's):
-- a row per stat, a column per point, one tick in each column (both in one
-- row: +2 to it); the score after them shown as they change. cols[k] is the
-- stat key column k went to. score(key) is the score before them
local function stat_picker(points, cols, score, on_change)
  local headers = { "stat" }
  for k = 1, points do headers[#headers + 1] = "+1" end
  local cells = {}
  for _, key in ipairs(STATS) do
    local add = 0
    for k = 1, points do if cols[k] == key then add = add + 1 end end
    local before = score(key)
    cells[#cells + 1] = { text = STAT_LABEL[key], sub = add > 0 and (before .. " → " .. (before + add)) or tostring(before),
      color = add > 0 and "#f2c94c" or nil, tip = "before " .. before .. (add > 0 and (", after " .. (before + add)) or "") }
    for k = 1, points do
      local on = cols[k] == key
      cells[#cells + 1] = { check = on, tip = on and "take this +1 off" or ("this +1 to " .. STAT_LABEL[key]),
        on_click = function()
          cols[k] = (cols[k] ~= key) and key or nil
          on_change()
        end }
    end
  end
  local widths = { 90 }
  for k = 1, points do widths[#widths + 1] = 40 end
  local items = { { kind = "grid", columns = points + 1, headers = headers, items = cells, widths = widths } }
  local left = 0
  for k = 1, points do if not cols[k] then left = left + 1 end end
  items[#items + 1] = { kind = "row",
    { kind = "text", text = left == 0 and "all placed" or (left .. " left to place"), style = "muted" },
    { kind = "button", label = "clear", style = "quiet", enabled = left < points, on_click = function()
      for k = 1, points do cols[k] = nil end
      on_change()
    end } }
  return items, left == 0
end

-- the points placed, as named bonuses: one per stat (+2 when both went there)
local function picked_skills(name, points, cols)
  local out, at = {}, {}
  for k = 1, points do
    local key = cols[k]
    if key then
      if at[key] then out[at[key]].add = out[at[key]].add + 1
      else out[#out + 1] = { name = name, add = 1, to = STAT_LABEL[key] }; at[key] = #out end
    end
  end
  return out
end

-- the picked skill's editor, pinned under the sheet: its name, then a bonus
-- (a number to one of SKILL_TARGETS) or a note (what, and on what)
-- adding a talent from the class's table: pick it, then which one if it is
-- a choice ("+2 STR/DEX/CON"); it becomes skills that count
local function talent_adder(type_id, c)
  local list = class_talents(c.class)
  local items = { { kind = "section", title = "add a talent", description = (c.class or "no class") .. "'s talents" } }
  if #list == 0 then
    items[#items + 1] = { kind = "text", text = "this class has no talent table: add a custom bonus", style = "muted" }
  else
    items[#items + 1] = { kind = "choice", style = "dropdown", label = "talent", options = list, value = adding.entry or "",
      on_change = function(v) adding.entry = v; adding.option = nil; adding.cols = nil; draw_sheet(type_id) end }
  end
  local opts = adding.entry and or_options(adding.entry)
  if opts then
    items[#items + 1] = { kind = "choice", label = "which one?", options = opts, value = adding.option or "",
      on_change = function(v) adding.option = v; draw_sheet(type_id) end }
  end
  local picked = opts and adding.option or (not opts and adding.entry) or nil
  -- distributable stats: placed on the picker first
  local points = distributable(picked)
  local ready = picked ~= nil
  if points then
    adding.cols = adding.cols or {}
    local picker
    picker, ready = stat_picker(points, adding.cols, function(key) return stat(c, key) end, function() draw_sheet(type_id) end)
    for _, x in ipairs(picker) do items[#items + 1] = x end
  end
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "add it", style = "primary", enabled = ready,
      tip = (not picked) and ("pick a talent" .. (opts and " and which one" or "")) or ((not ready) and "place every +1 first" or nil),
      on_click = function()
        local l = {}
        for _, x in ipairs(c.skills or {}) do l[#l + 1] = x end
        for _, sk in ipairs(points and picked_skills(picked, points, adding.cols) or talent_skills(picked)) do l[#l + 1] = sk end
        adding = nil
        report(set(type_id, "skills", l))
      end },
    { kind = "button", label = "cancel", style = "quiet", on_click = function() adding = nil; draw_sheet(type_id) end } }
  return items
end

-- a custom bonus (roleplay and the like): filled in, then added
local function custom_adder(type_id, c)
  local f = custom
  local function redraw() draw_sheet(type_id) end
  local items = {
    { kind = "section", title = "add a custom bonus" },
    { kind = "textbox", label = "name", value = f.name, on_change = function(v) f.name = v; redraw() end },
    { kind = "choice", label = "it is", options = { "a bonus", "a note" }, value = f.bonus and "a bonus" or "a note",
      on_change = function(v) f.bonus = v == "a bonus"; redraw() end },
  }
  if f.bonus then
    items[#items + 1] = { kind = "row",
      { kind = "number", label = "adds", value = f.add, min = -20, max = 20, on_change = function(v) f.add = v end },
      { kind = "choice", style = "dropdown", label = "to", options = SKILL_TARGETS, value = f.to, on_change = function(v) f.to = v end } }
  else
    items[#items + 1] = { kind = "row",
      { kind = "textbox", label = "what", value = f.what, placeholder = "ADV", on_change = function(v) f.what = v end },
      { kind = "textbox", label = "on", value = f.on, placeholder = "Perception", on_change = function(v) f.on = v end } }
  end
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "add it", style = "primary", enabled = (f.name or "") ~= "", tip = (f.name or "") == "" and "give it a name" or nil,
      on_click = function()
        local l = {}
        for _, x in ipairs(c.skills or {}) do l[#l + 1] = x end
        if f.bonus then l[#l + 1] = { name = f.name, add = f.add, to = f.to }
        else l[#l + 1] = { name = f.name, add = f.what ~= "" and f.what or "note", to = f.on } end
        custom = nil
        report(set(type_id, "skills", l))
      end },
    { kind = "button", label = "cancel", style = "quiet", on_click = function() custom = nil; redraw() end } }
  return items
end

local function skill_editor(type_id, c)
  if adding then return talent_adder(type_id, c) end
  if custom then return custom_adder(type_id, c) end
  local skills = c.skills or {}
  local s = skills[skill_pick or 0]
  if not s or not editable(type_id) then return nil end
  local i = skill_pick
  local function save(field, v)
    local l = {}
    for j, x in ipairs(skills) do l[j] = { name = x.name, add = x.add, to = x.to } end
    if field then l[i][field] = v end
    report(set(type_id, "skills", l))
  end
  local bonus = type(s.add) == "number"
  local items = {
    { kind = "section", title = "skill: " .. (s.name ~= "" and s.name or "(no name)") },
    { kind = "textbox", label = "name", value = s.name or "", on_change = function(v) save("name", v) end },
    { kind = "choice", label = "it is", options = { "a bonus", "a note" }, value = bonus and "a bonus" or "a note", on_change = function(v)
      local l = {}
      for j, x in ipairs(skills) do l[j] = { name = x.name, add = x.add, to = x.to } end
      if v == "a bonus" then l[i].add = 1; l[i].to = "Attack" else l[i].add = "ADV"; l[i].to = "" end
      report(set(type_id, "skills", l))
    end },
  }
  if bonus then
    items[#items + 1] = { kind = "row",
      { kind = "number", label = "adds", value = s.add, min = -20, max = 20, on_change = function(v) save("add", v) end },
      { kind = "choice", style = "dropdown", label = "to", options = to_options(s.to), value = s.to or "", on_change = function(v) save("to", v) end } }
  else
    items[#items + 1] = { kind = "row",
      { kind = "textbox", label = "what", value = tostring(s.add or ""), placeholder = "ADV", on_change = function(v) save("add", v) end },
      { kind = "textbox", label = "on", value = s.to or "", placeholder = "Perception", on_change = function(v) save("to", v) end } }
  end
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "remove it", style = "danger", on_click = function()
      local l = {}
      for j, x in ipairs(skills) do if j ~= i then l[#l + 1] = x end end
      skill_pick = nil
      report(set(type_id, "skills", l))
    end },
    { kind = "button", label = "done", style = "quiet", on_click = function() skill_pick = nil; draw_sheet(type_id) end } }
  return items
end

-- what is picked on the sheet, pinned under it: a number's math, a spell
local look = nil -- { kind = "math", what = "ac" | "melee" | "ranged" | "damage" | "speed" | stat } | { kind = "spell", index }
local overriding = false -- attributes as boxes, the final score typed (user)

local SPELL_COLORS = { { "red", "#e05a50" }, { "orange", "#e8934a" }, { "yellow", "#f2c94c" }, { "green", "#62c66e" }, { "blue", "#5ca9f2" }, { "purple", "#a98af2" } }
local SPELL_ICONS = { "flame", "bolt", "heart", "eye", "skull", "shield", "star", "moon", "book" }
local function spell_hex(name) for _, x in ipairs(SPELL_COLORS) do if x[1] == name then return x[2] end end end

local function clear_picks() look = nil; skill_pick = nil; adding = nil; custom = nil end
local function pick(kind, what)
  local same = look and look.kind == kind and look.what == what
  clear_picks()
  if not same then look = { kind = kind, what = what } end
end

-- a number and how it is added up: { title, { { label, value } ... }, note }
local function math_of(c, n, what)
  local function add(l, parts) for _, x in ipairs(parts) do l[#l + 1] = x end end
  if what == "ac" then
    local l = {}
    if #n.armour == 0 then l[#l + 1] = { "no armour", 10, true } end
    for _, a in ipairs(n.armour) do l[#l + 1] = { a.name, (a.stats or {}).mod or 0, true } end
    l[#l + 1] = { "DEX mod" .. (n.ac_cap and (" (Dex Cap " .. n.ac_cap .. ")") or ""), n.ac_dex }
    add(l, bonus_parts(c, "AC"))
    local ac_set, by = set_by(c, "AC")
    if ac_set then
      l[#l + 1] = { by .. " sets " .. ac_set .. (n.ac_worked and (" (higher than " .. n.ac_worked .. ")") or ""), nil }
      return "AC " .. n.ac, l, "an item that sets AC: the higher of the two counts"
    end
    return "AC " .. n.ac, l
  elseif what == "melee" or what == "ranged" then
    local l = { what == "melee" and { "STR mod", n.mods.str } or { "DEX mod", n.mods.dex } }
    add(l, bonus_parts(c, what == "melee" and "Melee" or "Ranged"))
    add(l, bonus_parts(c, "Attack"))
    return what .. " " .. signed(what == "melee" and n.melee or n.ranged), l, "a weapon's own attack bonus adds to it"
  elseif what == "melee dmg" or what == "ranged dmg" then
    local melee = what == "melee dmg"
    local l = {}
    for _, x in ipairs(bonus_parts(c, "DMG")) do l[#l + 1] = { x[1] .. " (all)", x[2] } end
    for _, x in ipairs(bonus_parts(c, melee and "MEL DMG" or "RNG DMG")) do l[#l + 1] = { x[1], x[2] } end
    if #l == 0 then l[1] = { "no bonus", 0 } end
    return what .. " " .. signed(melee and n.mel_dmg or n.rng_dmg), l, "on top of the weapon's dice and its own bonus"
  elseif what == "speed" then
    local l = { { "carrying " .. fmt(n.weight) .. " of " .. fmt(n.capacity) .. " lb", nil } }
    for _, st in ipairs(n.load_steps) do l[#l + 1] = { st[1] .. "' under " .. fmt(st[2]) .. " lb", nil } end
    return "speed " .. n.speed .. "'", l, "carrying: (STR" .. (c.class == "Fighter" and " + CON mod" or "") .. " + 3) x 10"
  elseif STAT_LABEL[what] then
    local l = { { "typed", base_stat(c, what), true } }
    add(l, bonus_parts(c, STAT_LABEL[what]))
    local title = STAT_LABEL[what] .. " " .. stat(c, what) .. " (" .. signed(mod(stat(c, what))) .. ")"
    local set, by = set_by(c, STAT_LABEL[what])
    if set then
      local worked = base_stat(c, what) + bonus(c, STAT_LABEL[what])
      l[#l + 1] = { by .. " sets " .. set .. (set > worked and (" (higher than " .. worked .. ")") or ""), nil }
      return title, l, "an item that sets it: the higher of the two counts"
    end
    return title, l
  end
end

local function math_footer(c, n, what)
  local title, parts, note = math_of(c, n, what)
  if not title then return nil end
  local list = {}
  for _, x in ipairs(parts) do
    list[#list + 1] = { text = x[1], right = x[2] and { { kind = "text", text = x[3] and fmt(x[2]) or signed(x[2]), style = "strong" } } or nil }
  end
  local items = { { kind = "section", title = title }, { kind = "list", items = list } }
  if note then items[#items + 1] = { kind = "text", text = note, style = "hint" } end
  return items
end

local function spell_footer(type_id, c, n, i)
  local sp
  for _, x in ipairs(n.spells) do if x.index == i then sp = x end end
  if not sp then return nil end
  local can = editable(type_id)
  local function save(change)
    local l = {}
    for j, x in ipairs(c.spells or {}) do l[j] = { name = x.name, lost = x.lost, color = x.color, icon = x.icon } end
    change(l)
    report(set(type_id, "spells", l))
  end
  local items = { { kind = "section", title = sp.name, description = sp.dc and ("DC " .. sp.dc .. " (the table's " .. sp.base_dc .. " - casting mod " .. n.casting .. ")") or "no DC in the spell table" } }
  local info = SPELL_INFO[(sp.name or ""):match("^(.-) %(") or sp.name or ""]
  if info then
    items[#items + 1] = { kind = "text", text = info.list .. " spell level " .. info.tier .. " · range " .. info.range .. " · " .. info.duration, style = "muted" }
    items[#items + 1] = { kind = "text", text = info.description }
  end
  if not can then return items end
  local colors, icons = { "none" }, { "none" }
  for _, x in ipairs(SPELL_COLORS) do colors[#colors + 1] = x[1] end
  for _, x in ipairs(SPELL_ICONS) do icons[#icons + 1] = x end
  items[#items + 1] = { kind = "toggle", label = "lost", value = sp.lost, tip = "lost for now (failed a roll). nothing resets it",
    on_change = function(v) save(function(l) l[i].lost = v end) end }
  items[#items + 1] = { kind = "choice", label = "color", options = colors, value = sp.color or "none",
    on_change = function(v) save(function(l) l[i].color = v ~= "none" and v or nil end) end }
  items[#items + 1] = { kind = "choice", label = "icon", options = icons, value = sp.icon or "none",
    on_change = function(v) save(function(l) l[i].icon = v ~= "none" and v or nil end) end }
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "remove", style = "danger", on_click = function() look = nil; save(function(l) table.remove(l, i) end) end },
    { kind = "button", label = "done", style = "quiet", on_click = function() look = nil; draw_sheet(type_id) end } }
  return items
end

-- overview: hp, xp and class, the numbers that matter (click one for its
-- math), carrying, attacks (user: concise, the details on click)
local function overview(type_id, c, n)
  local items = { sheet_section("overview", "overview"), header(type_id, c, n), hp_part(type_id, c),
    { kind = "row",
      field_box(type_id, "xp", c.xp or 0, "xp", { relative = true }),
      field_box(type_id, "class", c.class or "", "class", { dropdown = CLASS_NAMES }) },
    { kind = "text", text = (n.next_xp and ("level " .. (n.level + 1) .. " at " .. fmt(n.next_xp) .. " xp") or (n.level > 0 and "top level" or "no level (no class)"))
      .. " · " .. (c.follower and ("follower, share " .. fmt(c.share or 0.5)) or ("bank " .. fmt(c.reserve or 0) .. " gp")), style = "muted" } }
  -- a follower's hire date (user: typed; pay day every 7 days after it, on the calendar)
  if c.follower then
    local shown = type(c.hired) == "number" and date_of(c.hired) or ""
    if dm.is_dm() then
      items[#items + 1] = { kind = "textbox", label = "hired", value = shown, placeholder = "Jun 1",
        tip = "the in-game day they were hired: pay day every 7 days after it (a gold corner on the calendar). empty: none",
        on_change = function(v)
          v = v:match("^%s*(.-)%s*$")
          if v == "" then report(set(type_id, "hired", -1)); return end
          local sv = serial_near(v)
          if not sv then report(false, "type the hire date as a month and a day, like Jun 1 (days 1 to 28)"); return end
          report(set(type_id, "hired", sv))
        end }
    elseif shown ~= "" then
      items[#items + 1] = { kind = "text", text = "hired " .. shown, style = "muted" }
    end
  end
  local function cell(what, text, label, icon, tip)
    return { text = text, sub = label, icon = icon, tip = tip or "click: how it adds up", active = look and look.kind == "math" and look.what == what,
      on_click = function() pick("math", what); draw_sheet(type_id) end }
  end
  -- melee and ranged, each with its damage beside it (user: damage split)
  items[#items + 1] = { kind = "grid", columns = 3, items = {
    cell("ac", tostring(n.ac), "AC", "shield"),
    cell("melee", signed(n.melee), "melee", "crosshair"),
    cell("melee dmg", signed(n.mel_dmg), "melee dmg", "sword"),
    cell("speed", n.speed .. "'", "speed"),
    cell("ranged", signed(n.ranged), "ranged", "crosshair"),
    cell("ranged dmg", signed(n.rng_dmg), "ranged dmg", "sword"),
  } }
  items[#items + 1] = { kind = "text", text = "carrying " .. fmt(n.weight) .. " / " .. fmt(n.capacity) .. " lb", style = "body" }
  local steps = {}
  for _, st in ipairs(n.load_steps) do steps[#steps + 1] = st[1] .. "' <" .. fmt(st[2]) end
  items[#items + 1] = { kind = "text", text = table.concat(steps, " · ") .. " lb", style = "hint" }
  local list = {}
  for _, a in ipairs(n.attacks) do
    list[#list + 1] = { text = a.name, tip = table.concat({ a.range or "", a.properties or "" }, " · "):gsub("^ · ", ""):gsub(" · $", ""),
      parts = { { kind = "icon", icon = "crosshair", text = signed(a.hit), tip = "to hit" }, { kind = "icon", icon = "sword", text = a.damage, tip = "damage" } } }
  end
  items[#items + 1] = { kind = "list", items = list, empty = "no weapons (add them to the inventory)" }
  return items
end

-- attributes: the true scores; override turns them into boxes where the
-- final score is typed (the bonuses are taken off for the typed one)
local function attributes(type_id, c)
  local can = editable(type_id)
  local items = { sheet_section("attributes", "attributes") }
  if overriding and can then
    local rows = { { kind = "row" }, { kind = "row" } }
    for i, s in ipairs(STATS) do
      local extra = stat(c, s) - base_stat(c, s)
      local r = rows[i <= 3 and 1 or 2]
      r[#r + 1] = { kind = "number", label = STAT_LABEL[s], value = stat(c, s), min = 1, max = 40,
        tip = extra ~= 0 and ("with " .. signed(extra) .. " from skills") or nil,
        on_change = function(v) report(set(type_id, "stats." .. s, math.max(1, v - extra))) end }
    end
    items[#items + 1] = rows[1]
    items[#items + 1] = rows[2]
    items[#items + 1] = { kind = "row", { kind = "button", label = "done", style = "quiet", on_click = function() overriding = false; draw_sheet(type_id) end },
      { kind = "text", text = "type the final score: house rules (rerolls, swaps) are yours", style = "hint" } }
  else
    local cells = {}
    for _, s in ipairs(STATS) do
      local v = stat(c, s)
      cells[#cells + 1] = { text = STAT_LABEL[s] .. " " .. signed(mod(v)), sub = tostring(v), tip = "click: how it adds up",
        active = look and look.kind == "math" and look.what == s, on_click = function() pick("math", s); draw_sheet(type_id) end }
    end
    items[#items + 1] = { kind = "grid", columns = 3, items = cells }
    if can then
      items[#items + 1] = { kind = "button", label = "override", style = "quiet", tip = "type the scores yourself",
        on_click = function() overriding = true; draw_sheet(type_id) end }
    end
  end
  return items
end

local function skills_part(type_id, c, n)
  local can = editable(type_id)
  local items = { sheet_section("skills", "skills and talents", "bonuses count on the sheet; the rest are notes") }
  local list = {}
  for i, s in ipairs(c.skills or {}) do
    list[#list + 1] = { text = (s.name ~= "" and s.name or "(no name)"), sub = skill_line(s), active = skill_pick == i,
      on_click = can and function() local was = skill_pick; clear_picks(); skill_pick = (was ~= i) and i or nil; draw_sheet(type_id) end or nil }
  end
  items[#items + 1] = { kind = "list", items = list, empty = "none" }
  if can then
    items[#items + 1] = { kind = "row",
      { kind = "button", label = "add a talent", style = "primary", on_click = function() clear_picks(); adding = {}; draw_sheet(type_id) end },
      { kind = "button", label = "add a custom bonus", tip = "for roleplay and the like: a number to something, or a note", on_click = function()
        clear_picks()
        custom = { name = "", bonus = true, add = 1, to = "Attack", what = "", on = "" }
        draw_sheet(type_id)
      end } }
  end
  if #n.notes > 0 then items[#items + 1] = { kind = "text", text = table.concat(n.notes, "\n"), style = "hint" } end
  return items
end

-- spells as cells: the name, the DC under it; a color and icon of the
-- player's own (the icon in the bottom right); a lost one is gray (user).
-- a sort and filters are only a view, kept while the app runs, one per
-- character, cleared by the x; the grey "edit" shows the saved order and
-- lets the cells drag into a new one, saved (user, Dec 14)
local spell_view = {} -- type id -> { sort = "name" | "DC" | "color", color, icon }
local spell_editing = nil -- the type id whose spells are being reordered
local SORTS = { "name", "DC", "color" }

local function spells_part(type_id, c, n)
  local can = editable(type_id)
  local editing = can and spell_editing == type_id
  if not editing and spell_editing == type_id then spell_editing = nil end
  local view = spell_view[type_id] or {}
  local items = { sheet_section("spells", "spells", "casting mod " .. signed(n.casting)) }
  local function redraw() draw_sheet(type_id) end
  local function set_view(k, v)
    view[k] = v
    spell_view[type_id] = view
    redraw()
  end
  -- the colors and icons these spells have: the filters offer only those
  local has_color, has_icon = {}, {}
  for _, sp in ipairs(n.spells) do
    local raw = (c.spells or {})[sp.index] or {}
    if raw.color and spell_hex(raw.color) then has_color[raw.color] = true end
    if raw.icon then has_icon[raw.icon] = true end
  end
  if #n.spells > 1 and not editing then
    local filtered = view.sort or view.color or view.icon
    local row = { kind = "row",
      { kind = "choice", label = "sort", options = SORTS, value = view.sort or "", tip = "only how they show here; edit changes the order for good",
        on_change = function(v) set_view("sort", view.sort ~= v and v or nil) end } }
    if filtered then
      row[#row + 1] = { kind = "button", label = "✕", style = "quiet", tip = "clear the sort and filters",
        on_click = function() spell_view[type_id] = nil; redraw() end }
    end
    if can then
      row[#row + 1] = { kind = "button", label = "edit", style = "quiet", tip = "drag the spells into a new order (saved)",
        on_click = function() spell_editing = type_id; spell_view[type_id] = nil; redraw() end }
    end
    items[#items + 1] = row
    local colors = {}
    for _, x in ipairs(SPELL_COLORS) do if has_color[x[1]] then colors[#colors + 1] = x[1] end end
    if #colors > 0 then
      table.insert(colors, 1, "all")
      items[#items + 1] = { kind = "choice", label = "color filter", options = colors, value = view.color or "all",
        on_change = function(v) set_view("color", v ~= "all" and v or nil) end }
    end
    local icons = {}
    for _, x in ipairs(SPELL_ICONS) do if has_icon[x] then icons[#icons + 1] = x end end
    if #icons > 0 then
      table.insert(icons, 1, "all")
      items[#items + 1] = { kind = "choice", label = "icon filter", options = icons, value = view.icon or "all",
        on_change = function(v) set_view("icon", v ~= "all" and v or nil) end }
    end
  elseif editing then
    items[#items + 1] = { kind = "row",
      { kind = "text", text = "drag a spell onto another to move it there", style = "muted" },
      { kind = "button", label = "done", style = "quiet", on_click = function() spell_editing = nil; redraw() end } }
  end
  -- the cells: the saved order, or the view's
  local shown = {}
  for _, sp in ipairs(n.spells) do
    local raw = (c.spells or {})[sp.index] or {}
    if editing or ((not view.color or raw.color == view.color) and (not view.icon or raw.icon == view.icon)) then
      shown[#shown + 1] = { sp = sp, color = raw.color, icon = raw.icon }
    end
  end
  if not editing and view.sort then
    local rank = {}
    for k, x in ipairs(SPELL_COLORS) do rank[x[1]] = k end
    table.sort(shown, function(a, b)
      local ka, kb
      if view.sort == "DC" then ka, kb = a.sp.dc or math.huge, b.sp.dc or math.huge
      elseif view.sort == "color" then ka, kb = rank[a.color] or 99, rank[b.color] or 99
      else ka, kb = 0, 0 end
      if ka ~= kb then return ka < kb end
      if a.sp.name:lower() ~= b.sp.name:lower() then return a.sp.name:lower() < b.sp.name:lower() end
      return a.sp.index < b.sp.index
    end)
  end
  local cells = {}
  for _, x in ipairs(shown) do
    local sp = x.sp
    local i = sp.index
    local icon = (not sp.lost) and x.icon or nil
    cells[#cells + 1] = { text = sp.name, sub = (sp.dc and ("DC " .. sp.dc) or "no DC") .. (sp.lost and " · lost" or ""), dim = sp.lost,
      fill = (not sp.lost) and spell_hex(x.color) or nil, tip = sp.name,
      style = icon and { icons = { { icon = icon, x = 0.86, y = 0.74, size = 12 } } } or nil,
      active = look and look.kind == "spell" and look.what == i, on_click = function() pick("spell", i); draw_sheet(type_id) end }
  end
  local move = nil
  if editing then
    move = function(from, to)
      if from == to then return end
      local l = {}
      for k, x in ipairs(c.spells or {}) do l[k] = { name = x.name, lost = x.lost, color = x.color, icon = x.icon } end
      local moved = table.remove(l, from)
      if not moved then return end
      table.insert(l, to, moved)
      -- the picked spell stays picked where it went
      if look and look.kind == "spell" then
        local w = look.what
        if w == from then w = to
        elseif from < w and w <= to then w = w - 1
        elseif to <= w and w < from then w = w + 1 end
        look.what = w
      end
      report(set(type_id, "spells", l))
    end
  end
  if #cells > 0 then items[#items + 1] = { kind = "grid", columns = 3, items = cells, on_move = move }
  elseif #n.spells > 0 then items[#items + 1] = { kind = "text", text = "no spell has that", style = "muted" }
  else items[#items + 1] = { kind = "text", text = "no spells", style = "muted" } end
  if can and not editing then
    local spells = c.spells or {}
    items[#items + 1] = { kind = "textbox", placeholder = "add a spell", suggestions = SPELL_NAMES, value = "", on_change = function(v)
      v = v:match("^%s*(.-)%s*$")
      if v == "" then return end
      local l = {}
      for _, x in ipairs(spells) do l[#l + 1] = x end
      l[#l + 1] = { name = v, lost = false }
      report(set(type_id, "spells", l))
    end }
  end
  return items
end

local function background_part(type_id, c)
  local can = editable(type_id)
  local items = { sheet_section("background", "background", nil, true) }
  local bio = c.bio or {}
  local races = {}
  for _, r in ipairs(rules.races) do races[#races + 1] = r.name end
  items[#items + 1] = { kind = "row", field_box(type_id, "race", bio.race, "bio.race", { dropdown = races }),
    field_box(type_id, "alignment", bio.alignment, "bio.alignment", { suggestions = { "Good", "Neutral", "Evil" } }) }
  items[#items + 1] = { kind = "row", field_box(type_id, "deity", bio.deity, "bio.deity"), field_box(type_id, "age", bio.age, "bio.age"),
    field_box(type_id, "height", bio.height, "bio.height") }
  items[#items + 1] = field_box(type_id, "background", bio.background, "bio.background")
  items[#items + 1] = field_box(type_id, "occupation", bio.occupation, "bio.occupation")
  if can then
    items[#items + 1] = { kind = "textbox", label = "languages", value = table.concat(bio.languages or {}, ", "), on_change = function(v)
      local l = {}
      for part in v:gmatch("[^,]+") do part = part:match("^%s*(.-)%s*$"); if part ~= "" then l[#l + 1] = part end end
      report(set(type_id, "bio.languages", l))
    end }
  else
    items[#items + 1] = { kind = "text", text = "languages " .. table.concat(bio.languages or {}, ", ") }
  end
  return items
end

local function dm_part(type_id, c)
  if not dm.is_dm() then return {} end
  local items = { sheet_section("dm", "for the DM", nil, true) }
  items[#items + 1] = { kind = "row",
    { kind = "toggle", label = "follower", value = c.follower == true, on_change = function(v) report(set(type_id, "follower", v)) end },
    field_box(type_id, "share", c.share or 0.5, "share", { tip = "a follower's share of the loot, against each player character's 1 (0.5 in the workbook)" }) }
  local f = bury_forms[type_id] or {}
  bury_forms[type_id] = f
  items[#items + 1] = { kind = "row",
    { kind = "textbox", label = "killed by", value = f.cause or "", placeholder = "Giant Toad", on_change = function(v) f.cause = v end },
    { kind = "textbox", label = "how", value = f.method or "", placeholder = "Eaten", on_change = function(v) f.method = v end } }
  items[#items + 1] = { kind = "button", label = "to the grave", style = "danger", tip = "the character goes to the grave (its pawn type and things stay)",
    on_click = function() bury(type_id, f.cause or "", f.method or ""); bury_forms[type_id] = nil end }
  return items
end

-- one sheet window: clicking another character's pawn switches it (user)
local sheet, sheet_type
-- XP typed on the sheet past a level: gold text over the sheet's title
on_level_up = function(type_id, lv)
  if sheet and sheet_type == type_id and sheet.shown() then sheet.float(name_of(type_id) .. ": level " .. lv .. "!", "#f2c94c") end
  level_toast(name_of(type_id), lv)
end

draw_sheet = function(type_id)
  if not sheet or type_id ~= sheet_type then return end
  local c = character(type_id)
  if not c then sheet.hide(); return end
  local n = numbers(type_id, c)
  sheet.title(name_of(type_id))
  local left, right = {}, {}
  local function into(t, part) for _, x in ipairs(part) do t[#t + 1] = x end end
  into(left, overview(type_id, c, n))
  into(left, attributes(type_id, c))
  into(right, skills_part(type_id, c, n))
  into(right, spells_part(type_id, c, n))
  into(right, background_part(type_id, c))
  into(right, dm_part(type_id, c))
  sheet.set {
    { kind = "row",
      { kind = "column", width = 290, table.unpack(left) },
      { kind = "column", width = 290, table.unpack(right) } },
  }
  local foot = skill_editor(type_id, c)
  if not foot and look and look.kind == "math" then foot = math_footer(c, n, look.what) end
  if not foot and look and look.kind == "spell" then foot = spell_footer(type_id, c, n, look.what) end
  if not foot then look = nil end
  sheet.footer(foot)
end

local function open_sheet(type_id)
  sheet = sheet or dm.panel { id = "sheet", title = "character", width = 620 }
  if type_id ~= sheet_type then skill_pick = nil; adding = nil; custom = nil; look = nil; overriding = false end
  sheet_type = type_id
  draw_sheet(type_id)
  sheet.show()
end

dm.on("pawn_opened", function(p)
  if sheet and sheet.shown() and p.hero and p.template ~= sheet_type and character(p.template) then open_sheet(p.template) end
end)

dm.on("map_changed", function()
  if sheet and sheet.shown() then draw_sheet(sheet_type) end
end)

-- a new character for a pawn type (the DM)
local function make_character(type_id)
  dm.campaign.edit("barrowmaze character for " .. name_of(type_id), function(d)
    d.characters = d.characters or {}
    d.characters[type_id] = d.characters[type_id] or { class = "Fighter", xp = 0, hp = 1, max_hp = 1,
      stats = { str = 10, dex = 10, con = 10, int = 10, wis = 10, cha = 10 }, skills = {}, spells = {}, bio = { languages = { "Common" } } }
  end)
end

dm.pawn_menu.section {
  title = "barrowmaze",
  build = function(p)
    if not p.hero then return { { kind = "text", text = "characters are heroes (one of a kind)", style = "muted" } } end
    local c = character(p.template)
    if not c then
      if not dm.is_dm() then return { { kind = "text", text = "no character", style = "muted" } } end
      return { { kind = "button", label = "make a character", on_click = function() make_character(p.template) end } }
    end
    local n = numbers(p.template, c)
    -- the equipment section (drawn after this one) shows these: to hit and
    -- damage with this character's bonuses (user: not repeated here)
    local shown = {}
    for _, a in ipairs(n.attacks) do if a.id then shown[tostring(a.id)] = { hit = signed(a.hit), damage = a.damage } end end
    equip.show_numbers(inv.key_of_type(p.template), shown)
    return {
      header(p.template, c, n),
      hp_part(p.template, c),
      { kind = "row", { kind = "icon", icon = "shield", text = "AC " .. n.ac, tip = "armour class" }, stat_text("speed", n.speed .. "'") },
      { kind = "button", label = "open sheet", style = "primary", on_click = function() open_sheet(p.template) end },
    }
  end,
  order = 10, -- above inventory and equipment (user)
}

-- ---- importing the workbook (tools/barrowmaze_xlsm.py state) ----

local function simple(s) return (s or ""):lower():gsub("[^%a%d]", "") end

local function distance(a, b)
  if #a == 0 then return #b end
  if #b == 0 then return #a end
  local prev = {}
  for j = 0, #b do prev[j] = j end
  for i = 1, #a do
    local cur = { [0] = i }
    for j = 1, #b do
      local cost = a:sub(i, i) == b:sub(j, j) and 0 or 1
      cur[j] = math.min(prev[j] + 1, cur[j - 1] + 1, prev[j - 1] + cost)
    end
    prev = cur
  end
  return prev[#b]
end

-- the hero pawn type whose name is nearest (a typo or two apart at most)
local function best_type(name, types)
  local best, bestd = nil, 3
  for _, t in ipairs(types) do
    local d = distance(simple(name), simple(t.name))
    if d < bestd then best, bestd = t, d end
  end
  return best
end

local import_panel
local pending -- { data, pick = { [sheet name] = type id or "" } }

local function apply_import()
  local data = pending.data
  local holders, chars = {}, {}
  for _, ch in ipairs(data.characters) do
    local type_id = pending.pick[ch.name]
    if type_id and type_id ~= "" then
      chars[type_id] = { class = ch.class, xp = ch.xp, hp = ch.hp, max_hp = ch.max_hp, follower = ch.follower, share = ch.follower and 0.5 or nil,
        note = ch.note ~= "" and ch.note or nil, stats = ch.stats, skills = ch.skills, spells = ch.spells, bio = ch.bio, sheet_name = ch.name }
      holders[type_id] = { items = ch.items, money = { gp = ch.gp or 0 } }
    end
  end
  -- the bank's reserves are under the workbook's short names (a first name)
  for who, gp in pairs((data.bank or {}).reserve or {}) do
    local best, bestd = nil, 3
    for id, c in pairs(chars) do
      local s, w = simple(c.sheet_name), simple(who)
      local dist = s:sub(1, #w) == w and 0 or distance(w, s)
      if dist < bestd then best, bestd = id, dist end
    end
    if best then chars[best].reserve = gp end
  end
  dm.campaign.edit("import the Barrowmaze workbook", function(d)
    d.characters = d.characters or {}
    for id, c in pairs(chars) do d.characters[id] = c; scores_apart(c) end
    d.stats_apart = true
    d.group_pot = (data.bank or {}).group_pot or d.group_pot
    d.found = data.found
    d.loot_log = data.loot_log
    d.grave = data.grave
    d.calendar = data.calendar
  end)
  inv.set_config({ currencies = { "gp" }, coins_per_weight = 100, groups = { "equipped", "gear", "loot" }, equipped = "equipped", unit = "lb" }, "inventory rules for Barrowmaze")
  inv.add_catalog_items(rules.shop, "the workbook's shop into the item catalog")
  dm.campaign.edit("the shop is in the catalog", function(d) d.shop_copied = true end)
  inv.import(holders, "import the Barrowmaze inventories")
  local n = 0
  for _ in pairs(chars) do n = n + 1 end
  dm.status("imported " .. n .. " characters, the bank, the loot log, grave and calendar", "success")
  pending = nil
end

local open_part -- the bank, calendar, loot log or grave (below)

local function draw_import()
  if not import_panel then return end
  local hub = { kind = "row",
    { kind = "button", label = "sell loot", on_click = function() open_part("bank") end },
    { kind = "button", label = "loot manager", on_click = function() open_part("loot") end },
    { kind = "button", label = "spending", on_click = function() open_part("spending") end },
    { kind = "button", label = "calendar", on_click = function() open_part("calendar") end },
    { kind = "button", label = "loot log", on_click = function() open_part("log") end },
    { kind = "button", label = "grave", on_click = function() open_part("grave") end },
    { kind = "button", label = "guild hall", on_click = function() open_part("guild") end },
    { kind = "button", label = "spell catalog", on_click = function() open_part("spells") end } }
  if dm.is_dm() then hub[#hub + 1] = { kind = "button", label = "magic item", on_click = function() open_part("magic") end } end
  if not dm.is_dm() then import_panel.set { hub }; return end
  local items = {
    hub,
    { kind = "section", title = "the workbook", description = "make the import file with tools/barrowmaze_xlsm.py state Barrowmaze.xlsm barrowmaze-import.json" },
    { kind = "button", label = "import from the workbook", style = "primary", on_click = function()
      dm.files.open_text { title = "the Barrowmaze import (json)", extensions = { "json" }, on_open = function(text, name)
        local data = dm.json.decode(text)
        if type(data) ~= "table" or type(data.characters) ~= "table" then dm.status(name .. " is not a Barrowmaze import", "warning"); return end
        local heroes = {}
        for _, t in ipairs(dm.campaign.pawn_types()) do if t.hero then heroes[#heroes + 1] = t end end
        pending = { data = data, pick = {} }
        for _, ch in ipairs(data.characters) do
          local t = best_type(ch.name, heroes)
          pending.pick[ch.name] = t and t.id or ""
        end
        draw_import()
      end }
    end },
  }
  if pending then
    local heroes, names, by_name = {}, { "(skip)" }, {}
    for _, t in ipairs(dm.campaign.pawn_types()) do
      if t.hero then heroes[#heroes + 1] = t; names[#names + 1] = t.name; by_name[t.name] = t.id end
    end
    items[#items + 1] = { kind = "section", title = "whose pawn is each character?", description = "matched by name; change any that are wrong. a pawn's character, things and hp are replaced" }
    for _, ch in ipairs(pending.data.characters) do
      local cur = pending.pick[ch.name]
      local curname = "(skip)"
      for _, t in ipairs(heroes) do if t.id == cur then curname = t.name end end
      items[#items + 1] = { kind = "choice", label = ch.name .. " (" .. ch.class .. ")", options = names, value = curname,
        on_change = function(v) pending.pick[ch.name] = by_name[v] or ""; draw_import() end }
    end
    items[#items + 1] = { kind = "row",
      { kind = "button", label = "import", style = "primary", on_click = function() apply_import(); draw_import() end },
      { kind = "button", label = "cancel", style = "quiet", on_click = function() pending = nil; draw_import() end } }
  end
  import_panel.set(items)
end

-- ---- the bank: loot sold for gold and XP (the Party sheet's bank block and
-- its Banking macro) ----

local function round(x) return x >= 0 and math.floor(x + 0.5) or -math.floor(-x + 0.5) end

-- the characters whose pawn types are here, by name
local function party()
  local out = {}
  for id, c in pairs(characters()) do
    local t = find_type(id)
    if t then out[#out + 1] = { id = id, c = c, name = t.name } end
  end
  table.sort(out, function(a, b) return a.name < b.name end)
  return out
end

-- the loot is everyone's loot group. each player character here is a share
-- of 1, each follower here its own share (user: no player shares box).
-- followers take their part as XP; the rest is split between the player
-- characters here, into their banks and as XP (the workbook's XP is
-- earned + frivolous spending, at most earned + bank: spending is its own
-- panel now, so selling gives the earned part and spending the rest)
local panels = {}
local level_float

-- a level up: gold text rising over a button of that panel (user: who levelled
-- must be clear; what a new level brings is the table's to sort out)
-- and a toast (user: both), which stays until its ✕ unless the barrowmaze
-- setting hides it after 10 s
local function level_toast(name, lv)
  dm.toast { text = name .. ": level " .. lv .. "!", color = "#f2c94c", hide_after = dm.settings.get("level_toast_hide") and 10 or nil }
end
level_float = function(panel, key, name, lv)
  local p = panels[panel]
  if p and p.shown() then p.float(name .. ": level " .. lv .. "!", "#f2c94c", key) end
  level_toast(name, lv)
end

local function bank_numbers()
  local d = dm.campaign.data()
  local b = { loot = 0, found = {}, pcs = {}, followers = {}, pot = d.group_pot or 0, ids = {} }
  local members = party()
  local shares, present = 0, 0
  for _, m in ipairs(members) do
    b.ids[#b.ids + 1] = m.id
    local h = inv.holder(inv.key_of_type(m.id))
    for _, it in ipairs(h and h.items or {}) do
      if it.group == "loot" then
        b.found[#b.found + 1] = { key = m.id .. ":" .. tostring(it.id), who = m.name, name = it.name, qty = it.qty, each_weight = it.weight, each_cost = it.cost,
          weight = it.qty * it.weight, cost = it.qty * it.cost }
        b.loot = b.loot + it.qty * it.cost
      end
    end
    -- a follower who is not here (away, or died on the trip) has no share (user)
    if m.c.follower then
      if m.c.present ~= false then shares = shares + (m.c.share or 0.5) end
    elseif m.c.present ~= false then present = present + 1 end
  end
  local whole = shares + present
  b.shares = shares
  b.whole = whole
  b.merc_share = whole > 0 and b.loot * shares / whole or 0
  b.revenue = b.loot - b.merc_share
  for _, m in ipairs(members) do
    local c = m.c
    if c.follower then
      local here = c.present ~= false
      b.followers[#b.followers + 1] = { id = m.id, name = m.name, share = c.share or 0.5, present = here,
        xp = (here and whole > 0) and round(b.loot * (c.share or 0.5) / whole) or 0 }
    else
      local here = c.present ~= false
      local p = { id = m.id, name = m.name, present = here, reserve = c.reserve or 0, share = 1 }
      p.earned = (here and present > 0) and round(b.revenue / present) or 0
      p.xp = p.earned
      p.total = p.reserve + p.earned
      b.pcs[#b.pcs + 1] = p
    end
  end
  return b
end

local function bank()
  if not dm.is_dm() then return end
  local b = bank_numbers()
  local before = {}
  for _, m in ipairs(party()) do before[m.id] = level_of(m.c) end
  local today, day = dm.today(), current_day()
  local taken = inv.take_group(b.ids, "loot", "sell the loot: out of everyone's things") or {}
  dm.campaign.edit("sell the loot (" .. fmt(b.loot) .. " gp)", function(d)
    for _, p in ipairs(b.pcs) do
      local c = d.characters[p.id]
      c.reserve = p.total
      c.xp = (c.xp or 0) + p.xp
    end
    for _, f in ipairs(b.followers) do
      local c = d.characters[f.id]
      c.xp = (c.xp or 0) + f.xp
    end
    d.loot_log = d.loot_log or {}
    for _, t in ipairs(taken) do
      d.loot_log[#d.loot_log + 1] = { date = today, day = day, name = (t.qty ~= 1 and (fmt(t.qty) .. " x ") or "") .. t.name,
        weight = t.weight, cost = t.cost, who = name_of(t.type_id) }
    end
  end)
  local up = {}
  for _, m in ipairs(party()) do
    local lv = level_of(m.c)
    if lv > (before[m.id] or 0) then
      up[#up + 1] = m.name
      level_float("bank", "sell", m.name, lv)
    end
  end
  dm.status("sold " .. fmt(b.loot) .. " gp of loot" .. (#up > 0 and (". leveled up: " .. table.concat(up, ", ") .. "!") or ""), "success")
end

local bank_pick = nil -- { kind = "loot" | "pc" | "follower", key }
-- clicking the picked one again unpicks it
local function pick_toggle(cur, kind, key)
  if cur and cur.kind == kind and cur.key == key then return nil end
  return { kind = kind, key = key }
end

local function draw_bank()
  local p = panels.bank
  if not p then return end
  local b = bank_numbers()
  local is_dm = dm.is_dm()
  local items = { { kind = "section", title = "found loot", description = "loot worth " .. fmt(b.loot) .. " gp · the DM sells it all at once" } }
  -- a cell each, the most valuable first: its value; the name on hover (user)
  local found = {}
  for _, f in ipairs(b.found) do found[#found + 1] = f end
  table.sort(found, function(x, y) if x.cost ~= y.cost then return x.cost > y.cost end return x.name < y.name end)
  local cells = {}
  for _, f in ipairs(found) do
    -- the total big, what one is worth times how many under it (user: "250x4", not "x4" under 1000)
    cells[#cells + 1] = { text = fmt(f.cost) .. " gp", sub = f.qty ~= 1 and (fmt(f.each_cost) .. "x" .. fmt(f.qty)) or nil, tip = f.name .. " (" .. f.who .. ")",
      active = bank_pick and bank_pick.kind == "loot" and bank_pick.key == f.key,
      on_click = function() bank_pick = pick_toggle(bank_pick, "loot", f.key); draw_bank() end }
  end
  if #cells > 0 then items[#items + 1] = { kind = "grid", columns = 5, items = cells }
  else items[#items + 1] = { kind = "text", text = "no loot (put found valuables in a character's loot)", style = "muted" } end

  -- player characters: a cell each, above the followers, like them (user)
  items[#items + 1] = { kind = "section", title = "player characters", description = "a share of 1 each; the ones here split what the followers do not take, into their banks and as XP" }
  local pcells = {}
  for _, pc in ipairs(b.pcs) do
    pcells[#pcells + 1] = { text = pc.name, sub = pc.present and ("+" .. fmt(pc.earned) .. " gp") or "away", dim = not pc.present,
      tip = pc.present and ("share 1 · +" .. fmt(pc.earned) .. " gp and " .. fmt(pc.xp) .. " xp · bank " .. fmt(pc.reserve) .. " → " .. fmt(pc.total)) or "not here: no share",
      active = bank_pick and bank_pick.kind == "pc" and bank_pick.key == pc.id,
      on_click = function() bank_pick = pick_toggle(bank_pick, "pc", pc.id); draw_bank() end }
  end
  if #pcells > 0 then items[#items + 1] = { kind = "grid", columns = 4, items = pcells }
  else items[#items + 1] = { kind = "text", text = "no player characters", style = "muted" } end

  -- followers: a cell each, the share under the name; click to change (user)
  items[#items + 1] = { kind = "section", title = "followers", description = "each follower's share is its own, taken as XP" }
  local fcells = {}
  for _, f in ipairs(b.followers) do
    fcells[#fcells + 1] = { text = f.name, sub = f.present and ("share " .. fmt(f.share)) or "away", dim = not f.present,
      tip = f.present and ("share " .. fmt(f.share) .. " · +" .. fmt(f.xp) .. " xp") or "not here: no share",
      active = bank_pick and bank_pick.kind == "follower" and bank_pick.key == f.id,
      on_click = function() bank_pick = pick_toggle(bank_pick, "follower", f.id); draw_bank() end }
  end
  if #fcells > 0 then items[#items + 1] = { kind = "grid", columns = 4, items = fcells }
  else items[#items + 1] = { kind = "text", text = "no followers", style = "muted" } end
  items[#items + 1] = { kind = "text", text = fmt(b.whole) .. " shares · followers take " .. fmt(round(b.merc_share)) .. " gp (as XP) · player characters " .. fmt(round(b.revenue)) .. " gp", style = "muted" }

  if is_dm then
    items[#items + 1] = { kind = "divider" }
    items[#items + 1] = { kind = "button", label = "sell the loot", key = "sell", style = "primary", enabled = b.loot > 0 and b.whole > 0, on_click = bank }
    if b.loot > 0 and b.whole == 0 then items[#items + 1] = { kind = "text", text = "nobody is here to share it", style = "refusal" } end
    items[#items + 1] = { kind = "text", text = "the loot goes into the loot log; banks and XP go up. undo takes it back (two steps)", style = "hint" }
  end
  p.set(items)

  -- what was clicked, pinned at the bottom
  local foot = nil
  if bank_pick and bank_pick.kind == "loot" then
    for _, f in ipairs(b.found) do
      if f.key == bank_pick.key then
        foot = {
          { kind = "section", title = (f.qty ~= 1 and (fmt(f.qty) .. " x ") or "") .. f.name, description = "held by " .. f.who },
          { kind = "text", text = "worth " .. fmt(f.cost) .. " gp" .. (f.qty ~= 1 and (" (" .. fmt(f.each_cost) .. " each)") or "")
            .. " · weighs " .. fmt(f.weight) .. " lb" .. (f.qty ~= 1 and (" (" .. fmt(f.each_weight) .. " each)") or ""), style = "body" },
        }
      end
    end
  elseif bank_pick and bank_pick.kind == "pc" then
    for _, pc in ipairs(b.pcs) do
      if pc.id == bank_pick.key then
        foot = { { kind = "section", title = pc.name, description = pc.present and ("+" .. fmt(pc.earned) .. " gp and " .. fmt(pc.xp) .. " xp from this loot · bank " .. fmt(pc.reserve) .. " → " .. fmt(pc.total)) or "not here: no share of this loot" } }
        if is_dm then
          foot[#foot + 1] = { kind = "toggle", label = "here", value = pc.present, tip = "at the table this session: a share of 1",
            on_change = function(v) report(set(pc.id, "present", v)) end }
        else
          foot[#foot + 1] = { kind = "text", text = pc.present and "share 1" or "away", style = "body" }
        end
      end
    end
  elseif bank_pick and bank_pick.kind == "follower" then
    for _, f in ipairs(b.followers) do
      if f.id == bank_pick.key then
        foot = { { kind = "section", title = f.name, description = f.present and ("+" .. fmt(f.xp) .. " xp from this loot") or "not here: no share of this loot" } }
        if is_dm then
          foot[#foot + 1] = { kind = "row",
            { kind = "number", label = "share", value = f.share, min = 0, max = 10, on_change = function(v) report(set(f.id, "share", v)) end },
            { kind = "toggle", label = "here", value = f.present, tip = "not here (away, or died on the trip): no share",
              on_change = function(v) report(set(f.id, "present", v)) end } }
        else
          foot[#foot + 1] = { kind = "text", text = "share " .. fmt(f.share) .. (f.present and "" or " · away"), style = "body" }
        end
      end
    end
  end
  if not foot then bank_pick = nil end
  p.footer(foot)
end

-- ---- spending: a character's own bank, any time (user: not tied to
-- selling loot). frivolous spending is XP, gp for gp; to group goes in the
-- pot ----

local SPEND_KINDS = { "spent", "frivolous", "to group", "from group" }
local spend_forms = {} -- type id -> { rows = { { gp, kind } } }

-- a spend is rows, paid in order (user): a row from the group can pay for the
-- rows after it. each row's bank and pot after it; a row of 0 gp is skipped.
-- refused at the first row that can not be paid, naming it
local function spend_plan(type_id, rows)
  local c = character(type_id)
  if not c or c.follower then return nil, "only a player character has a bank" end
  if type(rows) ~= "table" or #rows == 0 or #rows > 20 then return nil, "spend some gold" end
  local name = name_of(type_id)
  local bank, pot, xp = c.reserve or 0, dm.campaign.data().group_pot or 0, 0
  local out, any = {}, false
  for i, r in ipairs(rows) do
    local gp, kind = type(r) == "table" and r.gp, type(r) == "table" and r.kind
    local at = #rows > 1 and ("row " .. i .. ": ") or ""
    if type(gp) ~= "number" or gp < 0 then return nil, at .. "spend some gold", i end
    local ok_kind = false
    for _, k in ipairs(SPEND_KINDS) do if k == kind then ok_kind = true end end
    if not ok_kind then return nil, at .. "spent, frivolous, to group or from group", i end
    if gp > 0 then
      any = true
      if kind == "from group" then
        if gp > pot then return nil, at .. "the pot has " .. fmt(pot) .. " gp", i end
        pot, bank = pot - gp, bank + gp
      else
        if gp > bank then return nil, at .. name .. " has " .. fmt(bank) .. " gp in the bank", i end
        bank = bank - gp
        if kind == "to group" then pot = pot + gp end
        if kind == "frivolous" then xp = xp + gp end
      end
    end
    out[i] = { gp = gp, kind = kind, bank = bank, pot = pot }
  end
  if not any then return nil, "spend some gold" end
  return { rows = out, bank = bank, pot = pot, xp = xp }
end

local function spend_words(gp, kind)
  return kind == "to group" and ("puts " .. fmt(gp) .. " gp in the group pot")
    or kind == "from group" and ("takes " .. fmt(gp) .. " gp from the group pot")
    or kind == "frivolous" and ("spends " .. fmt(gp) .. " gp frivolously (+" .. fmt(gp) .. " xp)")
    or ("spends " .. fmt(gp) .. " gp")
end

spend = function(type_id, rows, who)
  local plan, why = spend_plan(type_id, rows)
  if not plan then return false, why end
  local name = name_of(type_id)
  local words = {}
  for _, r in ipairs(plan.rows) do if r.gp > 0 then words[#words + 1] = spend_words(r.gp, r.kind) end end
  local step = (who and (who .. ": ") or "") .. name .. " " .. table.concat(words, ", then ")
  local before = level_of(character(type_id))
  local today, day = dm.today(), current_day()
  -- one undo step for every row
  dm.campaign.edit(step, function(d)
    local x = d.characters[type_id]
    x.reserve = plan.bank
    x.xp = (x.xp or 0) + plan.xp
    d.group_pot = plan.pot
    d.spending_log = d.spending_log or {}
    for _, r in ipairs(plan.rows) do
      if r.gp > 0 then d.spending_log[#d.spending_log + 1] = { who = name, kind = r.kind, gp = r.gp, date = today, day = day } end
    end
    while #d.spending_log > 300 do table.remove(d.spending_log, 1) end
  end)
  local after = level_of(character(type_id))
  if after > before then
    dm.status(name .. " leveled up!", "success")
    level_float("spending", "spend-" .. type_id, name, after)
  end
  return true
end

local function draw_spending()
  local p = panels.spending
  if not p then return end
  local d = dm.campaign.data()
  local is_dm = dm.is_dm()
  local items = {}
  if is_dm then
    items[#items + 1] = { kind = "number", label = "group pot", value = d.group_pot or 0, min = 0, max = 99999999, relative = true,
      on_change = function(v) dm.campaign.edit("group pot " .. fmt(v), function(x) x.group_pot = v end) end }
  else
    items[#items + 1] = { kind = "text", text = "group pot " .. fmt(d.group_pot or 0) .. " gp", style = "body" }
  end
  for _, m in ipairs(party()) do
    if not m.c.follower then
      local f = spend_forms[m.id] or { rows = { { gp = 0, kind = "spent" } } }
      spend_forms[m.id] = f
      local lv, nxt = level_of(m.c)
      local to_next = nxt and (" · " .. fmt(nxt - (m.c.xp or 0)) .. " xp to level " .. (lv + 1)) or ""
      items[#items + 1] = { kind = "section", title = m.name .. (lv > 0 and (" (" .. lv .. ")") or ""),
        description = "bank " .. fmt(m.c.reserve or 0) .. " gp · " .. fmt(m.c.xp or 0) .. " xp" .. to_next }
      if editable(m.id) then
        -- the rows worked out in order: the bank after each, up to a row that can not be paid
        local plan, why, bad = spend_plan(m.id, f.rows)
        local bank, pot = m.c.reserve or 0, d.group_pot or 0
        for i, r in ipairs(f.rows) do
          local after
          if plan then after = plan.rows[i]
          elseif not bad or i < bad then
            -- the rows before the bad one still paid out: work them out alone
            local part = {}
            for j = 1, i do part[j] = f.rows[j] end
            local pp = spend_plan(m.id, part)
            after = pp and pp.rows[i] or nil
          end
          local row = { kind = "row",
            { kind = "number", label = "gp", value = r.gp, min = 0, max = 99999999, on_change = function(v) r.gp = v; draw_spending() end },
            { kind = "choice", options = SPEND_KINDS, value = r.kind, on_change = function(v) r.kind = v; draw_spending() end } }
          if bad == i then row[#row + 1] = { kind = "text", text = "can not pay", style = "refusal" }
          elseif after and r.gp > 0 then
            row[#row + 1] = { kind = "text", text = fmt(after.bank) .. " gp remaining" .. (r.kind == "frivolous" and (" · +" .. fmt(r.gp) .. " xp") or "")
              .. ((r.kind == "to group" or r.kind == "from group") and (" · pot → " .. fmt(after.pot)) or ""), style = "muted" }
          end
          if #f.rows > 1 then
            row[#row + 1] = { kind = "button", label = "✕", style = "quiet", on_click = function() table.remove(f.rows, i); draw_spending() end }
          end
          if i == #f.rows then
            -- where spend was (user)
            row[#row + 1] = { kind = "button", label = "new row", style = "quiet", enabled = #f.rows < 20, on_click = function()
              f.rows[#f.rows + 1] = { gp = 0, kind = "spent" }; draw_spending() end }
          end
          items[#items + 1] = row
        end
        -- spend on the last row: everything at once, one undo step
        local summary = plan and ("bank " .. fmt(bank) .. " → " .. fmt(plan.bank) .. " gp" .. (plan.xp > 0 and (" · +" .. fmt(plan.xp) .. " xp") or "")
          .. (plan.pot ~= pot and (" · pot " .. fmt(pot) .. " → " .. fmt(plan.pot)) or "")) or (bad and why or "")
        items[#items + 1] = { kind = "row",
          { kind = "button", label = "spend", key = "spend-" .. m.id, style = "primary", enabled = plan ~= nil, on_click = function()
            local rows = {}
            for i, r in ipairs(f.rows) do rows[i] = { gp = r.gp, kind = r.kind } end
            local ok, why2
            if is_dm then ok, why2 = spend(m.id, rows)
            else ok = dm.send("spend", { char = m.id, rows = rows }); why2 = ok and nil or "not joined" end
            report(ok, why2)
            if ok then f.rows = { { gp = 0, kind = "spent" } }; draw_spending() end
          end },
          { kind = "text", text = summary, style = plan and "muted" or "refusal" } }
      end
    end
  end
  items[#items + 1] = { kind = "text", text = "frivolous spending is XP, gp for gp; to group goes in the pot, from group comes out of it", style = "hint" }
  local log = d.spending_log or {}
  local list = {}
  for i = #log, math.max(1, #log - 29), -1 do
    local e = log[i]
    list[#list + 1] = { text = e.who .. ": " .. fmt(e.gp) .. " gp " .. (e.kind == "to group" and "to the pot" or e.kind == "from group" and "from the pot" or e.kind),
      right = { { kind = "text", text = (e.day and date_of(e.day) or e.date or ""), style = "muted" } } }
  end
  -- folded at first: rarely looked at (user)
  items[#items + 1] = { kind = "section", title = "spent lately", collapsible = true, collapsed = true }
  items[#items + 1] = { kind = "list", items = list, empty = "nothing yet" }
  p.set(items)
end

-- ---- the loot manager: everyone's loot group, and adding loot (user). to
-- anyone: the fastest of those who keep their speed with it, ties to the one
-- with the most room before their next drop; nobody: a warning, nothing added
-- (user: add it by hand). away characters and anyone at 0' are left out ----

local draw_loot
do
local function trim(t) return (tostring(t or ""):gsub("^%s+", ""):gsub("%s+$", "")) end
local loot_form = { name = "", qty = 1, weight = 0, cost = 0, to = "anyone" }
local ANYONE = "anyone"
-- a color per speed: 40' green, 30' yellow, 20' orange, 10' and 0' red
local function speed_color(speed)
  return ({ [40] = "#3cc85a", [30] = "#e8d23a", [20] = "#f0902a" })[speed] or "#e0403a"
end

-- the members with their load: PCs first, then followers, by name
local function loot_members()
  local out = {}
  for _, m in ipairs(party()) do
    local h = inv.holder(inv.key_of_type(m.id)) or { weight = 0, items = {} }
    local loot = {}
    for _, it in ipairs(h.items or {}) do if it.group == "loot" then loot[#loot + 1] = it end end
    local cap = capacity_of(m.c)
    local speed = speed_for(cap, h.weight or 0)
    out[#out + 1] = { id = m.id, name = m.name, follower = m.c.follower == true, away = m.c.present == false,
      weight = h.weight or 0, capacity = cap, speed = speed, loot = loot }
  end
  table.sort(out, function(a, b) if a.follower ~= b.follower then return not a.follower end return a.name < b.name end)
  return out
end

-- what one of the form's loot weighs, all of it (a catalog item weighs the catalog's)
local function loot_weight(f)
  local e = inv.lookup(f.name)
  local each = e and (e.weight or 0) or (f.weight or 0)
  return each * math.max(1, f.qty or 1), e
end

-- who takes it: { m, after, room } or nil, why
local function loot_target(members, f)
  local w = loot_weight(f)
  if f.to ~= ANYONE then
    for _, m in ipairs(members) do
      if m.name == f.to then
        local after, drop = speed_for(m.capacity, m.weight + w)
        return { m = m, after = after, room = drop and (drop - m.weight - w) or 0 }
      end
    end
    return nil, "who?"
  end
  local best
  for _, m in ipairs(members) do
    if not m.away and m.speed > 0 then
      local after, drop = speed_for(m.capacity, m.weight + w)
      if after == m.speed then
        local c = { m = m, after = after, room = drop - m.weight - w }
        if not best or c.after > best.after or (c.after == best.after and c.room > best.room) then best = c end
      end
    end
  end
  if not best then return nil, "nobody keeps their speed with " .. fmt(w) .. " lb more: pick who carries it" end
  return best
end

local function add_loot()
  local f = loot_form
  if trim(f.name or "") == "" then report(false, "the loot needs a name"); return end
  local target, why = loot_target(loot_members(), f)
  if not target then dm.status("barrowmaze: " .. why, "warning"); return end
  local e = inv.lookup(f.name)
  local qty = math.max(1, f.qty or 1)
  local ok, why2 = inv.add(inv.key_of_type(target.m.id), { name = trim(f.name), qty = qty, group = "loot",
    weight = (not e) and (f.weight or 0) or nil, cost = (not e) and (f.cost or 0) or nil })
  report(ok, why2)
  if ok then
    dm.status(target.m.name .. " takes " .. (qty ~= 1 and (fmt(qty) .. " x ") or "") .. trim(f.name)
      .. (target.after < target.m.speed and (" (" .. target.m.speed .. "' → " .. target.after .. "')") or ""), "success")
    loot_form = { name = "", qty = 1, weight = 0, cost = 0, to = f.to }
  end
end

draw_loot = function()
  local p = panels.loot
  if not p then return end
  local members = loot_members()
  local f = loot_form
  local total, lb = 0, 0
  local list = {}
  for _, m in ipairs(members) do
    local names = {}
    for _, it in ipairs(m.loot) do
      names[#names + 1] = (it.qty ~= 1 and (fmt(it.qty) .. " x ") or "") .. it.name
      total, lb = total + it.qty * it.cost, lb + it.qty * it.weight
    end
    -- a click picks who gets the next loot; again: anyone
    list[#list + 1] = { text = m.name .. (m.away and " (away)" or ""), sub = #names > 0 and table.concat(names, ", ") or "no loot", dim = m.away,
      active = f.to == m.name,
      tip = m.name .. ": " .. m.speed .. "', carrying " .. fmt(m.weight) .. " of " .. fmt(m.capacity) .. " lb",
      right = { { kind = "text", text = m.speed .. "' · " .. fmt(m.weight) .. "/" .. fmt(m.capacity) .. " lb", color = speed_color(m.speed) } },
      on_click = function() f.to = (f.to == m.name) and ANYONE or m.name; draw_loot() end }
  end
  p.set { { kind = "section", title = "everyone's loot", description = fmt(total) .. " gp · " .. fmt(lb) .. " lb · sold from sell loot" },
    { kind = "list", items = list, empty = "no characters" } }

  -- adding, pinned at the bottom
  local e = inv.lookup(f.name or "")
  local names = { ANYONE }
  for _, m in ipairs(members) do names[#names + 1] = m.name end
  local foot = { { kind = "section", title = "add loot" },
    { kind = "row",
      { kind = "textbox", label = "loot", placeholder = "a name, or one from the catalog", suggestions = inv.catalog(), value = f.name or "",
        on_change = function(v) f.name = v; draw_loot() end },
      { kind = "number", label = "how many", value = f.qty or 1, min = 1, max = 9999, on_change = function(v) f.qty = v; draw_loot() end } } }
  if e then
    foot[#foot + 1] = { kind = "text", text = "from the catalog: " .. fmt(e.weight or 0) .. " lb, " .. fmt(e.cost or 0) .. " gp each", style = "muted" }
  else
    foot[#foot + 1] = { kind = "row",
      { kind = "number", label = "lb each", value = f.weight or 0, min = 0, max = 99999, on_change = function(v) f.weight = v; draw_loot() end },
      { kind = "number", label = "gp each", value = f.cost or 0, min = 0, max = 99999999, on_change = function(v) f.cost = v; draw_loot() end } }
  end
  foot[#foot + 1] = { kind = "choice", label = "to", style = "dropdown", options = names, value = f.to, on_change = function(v) f.to = v; draw_loot() end }
  local target, why = loot_target(members, f)
  local note, style, color
  if target then
    note = target.m.name .. " takes it. After: " .. target.after .. " ft"
      .. (target.after > 0 and (", " .. fmt(target.room) .. " lb remaining to the next threshold") or "")
    color = speed_color(target.after)
  else note, style = why, "refusal" end
  foot[#foot + 1] = { kind = "row",
    { kind = "button", label = "add", style = "primary", enabled = target ~= nil and trim(f.name or "") ~= "", on_click = add_loot },
    { kind = "text", text = note, style = style, color = color } }
  p.footer(foot)
end
end

local log_all = false
local function draw_log()
  local p = panels.log
  if not p then return end
  local log = dm.campaign.data().loot_log or {}
  local total = 0
  for _, e in ipairs(log) do total = total + (e.cost or 0) end
  local items = { { kind = "text", text = #log .. " sold · worth " .. fmt(total) .. " gp", style = "strong" } }
  local list = {}
  local first = log_all and 1 or math.max(1, #log - 49)
  for i = #log, first, -1 do
    local e = log[i]
    list[#list + 1] = { text = e.name or "?", sub = (e.day and date_of(e.day) or (e.date or "")) .. (e.who and (" · " .. e.who) or "")
      .. " · " .. fmt(e.weight or 0) .. " lb · " .. fmt(e.cost or 0) .. " gp",
      right = dm.is_dm() and { { kind = "button", label = "remove", style = "quiet", on_click = function()
        dm.campaign.edit("loot log: remove " .. (e.name or "?"), function(d) table.remove(d.loot_log, i) end)
      end } } or nil }
  end
  items[#items + 1] = { kind = "list", items = list, empty = "nothing sold yet" }
  if first > 1 then items[#items + 1] = { kind = "button", label = "show all " .. #log, style = "quiet", on_click = function() log_all = true; draw_log() end } end
  p.set(items)
end

local function draw_grave()
  local p = panels.grave
  if not p then return end
  local grave = dm.campaign.data().grave or {}
  local list = {}
  for i = #grave, 1, -1 do
    local g = grave[i]
    local lv = (g.level and g.level > 0) and (" " .. g.level) or ""
    list[#list + 1] = { text = (g.name or "?") .. " · " .. ((g.race or "") ~= "" and (g.race .. " ") or "") .. (g.class or "") .. lv,
      sub = ((g.method or "") ~= "" and g.method or "died") .. ((g.cause or "") ~= "" and (" (" .. g.cause .. ")") or "")
        .. (g.death_day and (" · day " .. g.death_day .. ((calendar()[1] and type(calendar()[1].day) == "number") and (", " .. date_of(cal_serial(cal_index(calendar()[1].day) + g.death_day - 1))) or "")) or "") .. ((g.days or 0) > 0 and (" · lived " .. g.days .. (g.days == 1 and " day" or " days")) or ""),
      right = dm.is_dm() and { { kind = "button", label = "remove", style = "quiet", on_click = function()
        dm.campaign.edit("grave: remove " .. (g.name or "?"), function(d) table.remove(d.grave, i) end)
      end } } or nil }
  end
  p.set { { kind = "text", text = #grave .. (#grave == 1 and " grave" or " graves"), style = "strong" },
    { kind = "list", items = list, empty = "nobody yet" },
    { kind = "text", text = "the DM sends a character here from its sheet", style = "hint" } }
end

-- a calendar entry: { name, day } ("Ana", day 3), { name, died = true }, or
-- { name } (anything else). older data kept them as text ("Ana Day 3")
local function entry_of(v)
  if type(v) == "table" then return { name = tostring(v.name or ""), day = tonumber(v.day), died = v.died == true or nil } end
  local s = tostring(v or "")
  local who, n = s:match("^(.-) Day (%d+)$")
  if who then return { name = who, day = tonumber(n) } end
  local dead = s:match("^(.-) [Dd]ied$")
  if dead then return { name = dead, died = true } end
  return { name = s }
end
local function entries(list)
  local out = {}
  for _, v in ipairs(list or {}) do out[#out + 1] = entry_of(v) end
  return out
end
-- the next day's entry: a day on; the dead do not go on
local function next_entry(e)
  if e.died then return nil end
  return { name = e.name, day = e.day and (e.day + 1) or nil }
end

local cal_pick, cal_month = nil, nil
local cal_future = nil -- a date after the last day, picked to plan it
local cal_start = ""
local cal_search = ""
local cal_hidden = false -- the picked day's details hidden (clicked again)
local irl_editing = nil -- the day whose IRL date is being typed (override)

-- marks on a day (user: anyone marks the days that matter): a color and an icon
local MARK_COLORS = { { "red", "#e05a50" }, { "orange", "#e8934a" }, { "yellow", "#f2c94c" }, { "green", "#62c66e" }, { "blue", "#5ca9f2" }, { "purple", "#a98af2" } }
local MARK_ICONS = { "coin", "star", "skull", "sword", "house", "alert", "moon", "heart" }
local function mark_hex(name) for _, c in ipairs(MARK_COLORS) do if c[1] == name then return c[2] end end end

-- ---- the calendar's changes: by name, so players make them through the DM
-- (user: the calendar is everyone's) ----

local function day_index(days, serial)
  for i, d in ipairs(days) do if d.day == serial then return i end end
end

local function new_day(serial, lodging)
  return { day = serial, ended = false, lodging = lodging or "", characters = {}, followers = {}, notes = {} }
end

local function clean_people(list)
  if type(list) ~= "table" then return nil end
  local out = {}
  for _, e in ipairs(list) do
    if type(e) == "table" and type(e.name) == "string" and e.name ~= "" then
      out[#out + 1] = { name = e.name:sub(1, 60), day = type(e.day) == "number" and e.day > 0 and math.floor(e.day) or nil, died = e.died == true or nil }
    end
  end
  return out
end

local CAL = {}

function CAL.start(a, who)
  if #calendar() > 0 then return false, "the calendar has started" end
  if type(a.day) ~= "number" then return false, "which day?" end
  dm.campaign.edit(who .. "the calendar starts " .. date_of(a.day), function(d) d.calendar = { new_day(a.day) } end)
  return true
end

-- the day being played (the one after the latest) ends: it is made, if it is
-- not there yet, with everyone's entries one day on; the day after it too
function CAL.finish(a, who)
  local days = calendar()
  local at = latest() or 0
  local prev = days[at]
  if not days[at + 1] and not prev then return false, "no day to end" end
  local label = date_of(days[at + 1] and days[at + 1].day or next_day(prev.day))
  -- the real date it was played, when none was typed (user): the DM's today
  local today = dm.today()
  dm.campaign.edit(who .. label .. " ends", function(d)
    d.calendar = d.calendar or {}
    local before = d.calendar[at]
    if not d.calendar[at + 1] then d.calendar[at + 1] = new_day(next_day(before.day), before.lodging) end
    local day = d.calendar[at + 1]
    local function carry(from, to)
      for _, field in ipairs({ "characters", "followers" }) do
        if from and #(to[field] or {}) == 0 then
          to[field] = {}
          for _, e in ipairs(entries(from[field])) do to[field][#to[field] + 1] = next_entry(e) end
        end
      end
    end
    carry(before, day)
    if (day.lodging or "") == "" and before then day.lodging = before.lodging end
    day.ended = true
    if (day.irl or "") == "" then day.irl = today end
    if not d.calendar[at + 2] then d.calendar[at + 2] = new_day(next_day(day.day), day.lodging) end
    carry(day, d.calendar[at + 2])
  end)
  cal_pick = nil
  return true
end

-- a lodging, and the days after that had the same one (or none)
function CAL.lodging(a, who)
  local days = calendar()
  local i = day_index(days, a.day)
  if not i or type(a.value) ~= "string" then return false, "which day?" end
  local old = days[i].lodging or ""
  local v = a.value:sub(1, 60)
  dm.campaign.edit(who .. date_of(a.day) .. ": lodging " .. v, function(d)
    d.calendar[i].lodging = v
    for k = i + 1, #d.calendar do
      local l = d.calendar[k].lodging or ""
      if l ~= old and l ~= "" then break end
      d.calendar[k].lodging = v
    end
  end)
  return true
end

function CAL.ended(a, who)
  local i = day_index(calendar(), a.day)
  if not i then return false, "which day?" end
  local v = a.value == true
  -- a day not played yet can not end (user)
  if v and i > (latest() or 0) + 1 then return false, date_of(a.day) .. " has not been played yet" end
  dm.campaign.edit(who .. date_of(a.day) .. (v and ": ended" or ": not ended"), function(d) d.calendar[i].ended = v end)
  return true
end

-- the real date a day was played, "2026-12-13" ("" takes it away)
local function real_date(text)
  local y, m, d = tostring(text or ""):match("^%s*(%d%d%d%d)%-(%d%d)%-(%d%d)%s*$")
  y, m, d = tonumber(y), tonumber(m), tonumber(d)
  if not y or m < 1 or m > 12 or d < 1 then return nil end
  local days_in = { 31, (y % 4 == 0 and (y % 100 ~= 0 or y % 400 == 0)) and 29 or 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31 }
  if d > days_in[m] then return nil end
  return string.format("%04d-%02d-%02d", y, m, d)
end

function CAL.irl(a, who)
  local i = day_index(calendar(), a.day)
  if not i or type(a.value) ~= "string" then return false, "which day?" end
  local v = a.value:match("^%s*(.-)%s*$")
  if v ~= "" then
    v = real_date(v)
    if not v then return false, "type the real date like 2026-12-13" end
  end
  dm.campaign.edit(who .. date_of(a.day) .. ": IRL date " .. (v ~= "" and v or "none"), function(d) d.calendar[i].irl = v ~= "" and v or nil end)
  return true
end

function CAL.people(a, who)
  local i = day_index(calendar(), a.day)
  local list = clean_people(a.list)
  if not i or not list or (a.field ~= "characters" and a.field ~= "followers") then return false, "which day?" end
  dm.campaign.edit(who .. date_of(a.day) .. ": " .. (type(a.step) == "string" and a.step:sub(1, 80) or a.field), function(d) d.calendar[i][a.field] = list end)
  return true
end

function CAL.note(a, who)
  local i = day_index(calendar(), a.day)
  if not i or type(a.text) ~= "string" or a.text == "" then return false, "which day?" end
  local t = a.text:sub(1, 500)
  dm.campaign.edit(who .. date_of(a.day) .. ": note", function(d)
    d.calendar[i].notes = d.calendar[i].notes or {}
    table.insert(d.calendar[i].notes, t)
  end)
  return true
end

function CAL.unnote(a, who)
  local days = calendar()
  local i = day_index(days, a.day)
  if not i or type(a.index) ~= "number" or not (days[i].notes or {})[a.index] then return false, "that note is gone" end
  dm.campaign.edit(who .. date_of(a.day) .. ": remove a note", function(d) table.remove(d.calendar[i].notes, a.index) end)
  return true
end

function CAL.mark(a, who)
  local i = day_index(calendar(), a.day)
  if not i then return false, "which day?" end
  local color = (type(a.color) == "string" and mark_hex(a.color)) and a.color or nil
  local icon = nil
  for _, n in ipairs(MARK_ICONS) do if n == a.icon then icon = n end end
  dm.campaign.edit(who .. date_of(a.day) .. ": mark " .. (color or "no color") .. ", " .. (icon or "no icon"), function(d)
    d.calendar[i].color = color
    d.calendar[i].icon = icon
  end)
  return true
end

-- a note on a day after the last: the days up to it are made
function CAL.plan(a, who)
  local days = calendar()
  if #days == 0 or type(a.day) ~= "number" or a.day <= days[#days].day or cal_index(a.day) > cal_index(days[#days].day) + 3360 then return false, "which day?" end
  if type(a.text) ~= "string" or a.text == "" then return false, "write a note" end
  local t = a.text:sub(1, 500)
  dm.campaign.edit(who .. date_of(a.day) .. ": note", function(d)
    local last = d.calendar[#d.calendar]
    local serial = last.day
    while serial < a.day do
      serial = next_day(serial)
      d.calendar[#d.calendar + 1] = new_day(serial, last.lodging)
    end
    table.insert(d.calendar[#d.calendar].notes, t)
  end)
  return true
end

calendar_action = function(player, a)
  local op = type(a) == "table" and CAL[a.op]
  if not op then return false, "the calendar can not do that" end
  return op(a, player .. ": ")
end

-- a change: the DM's copy makes it, a player's goes to the DM
local function cal(op, a)
  a = a or {}
  local ok, why
  if dm.is_dm() then ok, why = CAL[op](a, "")
  else
    a.op = op
    ok = dm.send("calendar", a)
    why = (not ok) and "not joined" or nil
  end
  report(ok, why)
  return ok
end

local MONTH_NAMES = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" }

-- the day's details, pinned under the month: its mark, lodging, characters
-- and followers one per row (name, then its day), notes
local draw_calendar
local function day_footer(day, index)
  local items = {}
  local serial = day.day
  local played = index <= (latest() or 0) + 1 -- the day being played or before it
  items[#items + 1] = { kind = "section", title = date_of(serial), description = "day " .. tostring(day_count(serial)) .. (day.ended and ", ended" or "") }
  -- the real date it was played (user): grey, with a small override that
  -- turns it into a box with a today button
  if irl_editing == serial then
    items[#items + 1] = { kind = "row",
      { kind = "textbox", label = "IRL date", placeholder = "2026-12-13", value = day.irl or "", tip = "YYYY-MM-DD; empty takes it away",
        on_change = function(v) if cal("irl", { day = serial, value = v }) then irl_editing = nil end end },
      { kind = "button", label = "today", on_click = function() if cal("irl", { day = serial, value = dm.today() }) then irl_editing = nil end end },
      { kind = "button", label = "done", style = "quiet", on_click = function() irl_editing = nil; draw_calendar() end } }
  else
    items[#items + 1] = { kind = "row",
      { kind = "text", text = "IRL date: " .. (day.irl or "not set"), style = "muted" },
      { kind = "button", label = "override", style = "quiet", tip = "type the real date it was played", on_click = function() irl_editing = serial; draw_calendar() end } }
  end
  local colors = { "none" }
  for _, c in ipairs(MARK_COLORS) do colors[#colors + 1] = c[1] end
  local icons = { "none" }
  for _, n in ipairs(MARK_ICONS) do icons[#icons + 1] = n end
  items[#items + 1] = { kind = "choice", label = "mark", options = colors, value = day.color or "none",
    on_change = function(v) cal("mark", { day = serial, color = v ~= "none" and v or nil, icon = day.icon }) end }
  items[#items + 1] = { kind = "choice", options = icons, value = day.icon or "none",
    on_change = function(v) cal("mark", { day = serial, color = day.color, icon = v ~= "none" and v or nil }) end }
  items[#items + 1] = { kind = "row",
    { kind = "textbox", label = "lodging", value = day.lodging or "", tip = "the days after that had the same lodging (or none) change too",
      on_change = function(v) cal("lodging", { day = serial, value = v }) end },
    played and { kind = "toggle", label = "day ended", value = day.ended == true, on_change = function(v) cal("ended", { day = serial, value = v }) end } or nil }
  local function people(field, label)
    local list = entries(day[field])
    local function copy() local l = {}; for i, e in ipairs(list) do l[i] = { name = e.name, day = e.day, died = e.died } end; return l end
    local function save(step, l) cal("people", { day = serial, field = field, list = l, step = step }) end
    local rows = {}
    for i, e in ipairs(list) do
      rows[#rows + 1] = { text = e.name, sub = e.died and "died" or (e.day and ("day " .. e.day) or nil), right = {
        { kind = "number", value = e.day or 0, min = 0, max = 99999, tip = "their day (0: none)", on_change = function(v)
          local l = copy(); l[i].day = v > 0 and v or nil; save(e.name .. " day " .. v, l) end },
        { kind = "toggle", label = "died", value = e.died == true, on_change = function(v)
          local l = copy(); l[i].died = v or nil; save(e.name .. (v and " died" or " lives"), l) end },
        { kind = "button", label = "remove", style = "quiet", on_click = function()
          local l = copy(); table.remove(l, i); save("remove " .. e.name, l) end },
      } }
    end
    items[#items + 1] = { kind = "text", text = label, style = "muted" }
    items[#items + 1] = { kind = "list", items = rows, empty = "nobody" }
    items[#items + 1] = { kind = "textbox", placeholder = "add one: their name", value = "", on_change = function(v)
      v = v:match("^%s*(.-)%s*$")
      if v == "" then return end
      local l = copy(); l[#l + 1] = { name = v, day = 1 }; save("add " .. v, l)
    end }
  end
  people("characters", "characters")
  people("followers", "followers")
  local notes = {}
  for j, n in ipairs(day.notes or {}) do
    notes[#notes + 1] = { text = n, right = { { kind = "button", label = "remove", style = "quiet", on_click = function()
      cal("unnote", { day = serial, index = j }) end } } }
  end
  items[#items + 1] = { kind = "text", text = "notes", style = "muted" }
  items[#items + 1] = { kind = "list", items = notes, empty = "no notes" }
  items[#items + 1] = { kind = "textbox", placeholder = "add a note", value = "", on_change = function(v)
    v = v:match("^%s*(.-)%s*$")
    if v ~= "" then cal("note", { day = serial, text = v }) end
  end }
  return items
end

draw_calendar = function()
  local p = panels.calendar
  if not p then return end
  local days = calendar()
  local at = latest()
  if not cal_pick or not days[cal_pick] then cal_pick = at and math.min(at + 1, #days) or #days end
  local items = {}
  if #days == 0 then
    items[#items + 1] = { kind = "row",
      { kind = "textbox", label = "the first day", placeholder = "Jun 1", value = cal_start, on_change = function(v) cal_start = v end },
      { kind = "button", label = "start the calendar", style = "primary", on_click = function()
        local serial = serial_of(cal_start)
        if not serial then dm.status("barrowmaze: type the first day as a month and a day, like Jun 1", "warning"); return end
        cal("start", { day = serial })
      end } }
    p.set(items)
    p.footer(nil)
    return
  end
  items[#items + 1] = { kind = "text", text = at and ("latest day: " .. date_of(days[at].day) .. " (day " .. day_count(days[at].day) .. ")") or "no day has ended yet", style = "strong" }
  local playing = days[(at or 0) + 1]
  local label = playing and date_of(playing.day) or (days[at] and date_of(next_day(days[at].day)))
  items[#items + 1] = { kind = "button", label = "end " .. label, style = "primary",
    tip = "the day being played ends: everyone's day goes on one", on_click = function() cal("finish") end }
  -- searching the notes: the days that have it, to jump to (user)
  local want = cal_search:lower():match("^%s*(.-)%s*$")
  local found = {}
  if want ~= "" then
    for i, day in ipairs(days) do
      for _, n in ipairs(day.notes or {}) do
        if tostring(n):lower():find(want, 1, true) then found[#found + 1] = { i = i, note = n }; break end
      end
    end
  end
  local hit = {}
  for _, f in ipairs(found) do hit[f.i] = true end
  items[#items + 1] = { kind = "textbox", label = "search the notes", placeholder = "Wraith", value = cal_search,
    on_change = function(v) cal_search = v; draw_calendar() end }
  if want ~= "" then
    local list = {}
    for k = 1, math.min(#found, 30) do
      local f = found[k]
      local i = f.i
      list[#list + 1] = { text = date_of(days[i].day), sub = f.note, active = i == cal_pick, on_click = function()
        local yy, mm = ymd(days[i].day)
        cal_pick = i; cal_future = nil; cal_month = { yy, mm }; draw_calendar()
      end }
    end
    items[#items + 1] = { kind = "list", items = list, empty = "no note has that" }
  end
  -- the month: the picked day's, until another is shown
  local by_serial = {}
  for i, day in ipairs(days) do if type(day.day) == "number" then by_serial[day.day] = i end end
  local y, m = ymd(days[cal_pick].day)
  if cal_month then y, m = cal_month[1], cal_month[2] end
  local function shift(k)
    local mm2, yy2 = m + k, y
    if mm2 < 1 then mm2, yy2 = 12, y - 1 elseif mm2 > 12 then mm2, yy2 = 1, y + 1 end
    cal_month = { yy2, mm2 }
    draw_calendar()
  end
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "<", style = "quiet", tip = "the month before", on_click = function() shift(-1) end },
    { kind = "text", text = MONTH_NAMES[m], style = "strong" },
    { kind = "button", label = ">", style = "quiet", tip = "the month after", on_click = function() shift(1) end } }
  -- followers' pay days: every 7 days after their hire date (user), a gold
  -- corner over whatever color the day has
  local hires = {}
  for _, mem in ipairs(party()) do
    if mem.c.follower and type(mem.c.hired) == "number" then hires[#hires + 1] = { name = mem.name, at = cal_index(mem.c.hired) } end
  end
  local playing_i = (at or 0) + 1
  local cells = {}
  for dd = 1, 28 do
    local s = serial_ymd(y, m, dd)
    local i = by_serial[s]
    local day = i and days[i]
    local sub, dim = nil, true
    if day then
      dim = false
      local n = #(day.notes or {})
      if not day.ended then sub = (i == (at or 0) + 1) and "now" or "ahead"; dim = i ~= (at or 0) + 1 and not day.color
      elseif n > 0 then sub = n .. (n == 1 and " note" or " notes") end
    end
    local later = not i and s > days[#days].day
    local here = s
    local click = nil
    -- clicking the picked one again hides its details (user); again shows them
    if i then click = function()
        if cal_future == nil and cal_pick == i then cal_hidden = not cal_hidden else cal_hidden = false end
        cal_pick = i; cal_future = nil; cal_month = { y, m }; draw_calendar()
      end
    elseif later then click = function()
        if cal_future == here then cal_hidden = not cal_hidden else cal_hidden = false end
        cal_future = here; cal_month = { y, m }; draw_calendar()
      end end
    local paid = {}
    local here_i = cal_index(s)
    for _, h in ipairs(hires) do
      if here_i > h.at and (here_i - h.at) % 7 == 0 then paid[#paid + 1] = h.name end
    end
    local tip = day and (date_of(s) .. (day.notes and day.notes[1] and (": " .. day.notes[1]) or "")) or (later and (date_of(s) .. ": not reached yet") or nil)
    if #paid > 0 then tip = (tip or date_of(s)) .. "\npay day: " .. table.concat(paid, ", ") end
    local style = nil
    -- the day being played: a light blue ring (user); a search match keeps its gold one
    local now = i ~= nil and i == playing_i and not (i and hit[i])
    if now or #paid > 0 then
      style = {}
      if now then style.border = { color = "#8fd3ff", width = 2 }; style.selected_border = { color = "#8fd3ff", width = 3 } end
      if #paid > 0 then style.corners = { bottom_right = "#f2c94c" } end
    end
    cells[#cells + 1] = { text = tostring(dd), sub = sub, dim = dim,
      active = not cal_hidden and ((cal_future == nil and i ~= nil and i == cal_pick) or (cal_future ~= nil and cal_future == s)),
      fill = day and mark_hex(day.color) or nil, icon = day and day.icon or nil,
      outline = (i and hit[i]) and "#f2c94c" or nil, style = style,
      tip = tip, on_click = click }
  end
  items[#items + 1] = { kind = "grid", columns = 7, headers = WEEKDAYS, items = cells }
  p.set(items)
  if cal_hidden then p.footer(nil); return end
  if cal_future and cal_future > days[#days].day then
    local target = cal_future
    p.footer {
      { kind = "section", title = date_of(target), description = "day " .. day_count(target) .. ", not reached yet" },
      { kind = "textbox", placeholder = "add a note (plans it: the days up to it are made)", value = "", on_change = function(v)
        v = v:match("^%s*(.-)%s*$")
        if v == "" then return end
        if cal("plan", { day = target, text = v }) then
          cal_future = nil
          cal_pick = day_index(calendar(), target) -- a player's: once the DM has it
          cal_month = { ymd(target) }
        end
      end },
    }
    return
  end
  cal_future = nil
  if irl_editing and (not days[cal_pick] or days[cal_pick].day ~= irl_editing) then irl_editing = nil end
  p.footer(days[cal_pick] and day_footer(days[cal_pick], cal_pick) or nil)
end


-- the guild hall keeps its locals to itself (Lua allows 200 in the main chunk)
local draw_guild
do
-- ---- the guild hall: hirelings, rolled as the workbook's Hirelings macro
-- rolls them (agent/barrowmaze.md "Guild hall"). every roll goes in the dice
-- log as one entry ----

-- names for hires (made up here; the DM renames anyone)
local HIRE_NAMES = {
  "Aldo", "Bertil", "Caddoc", "Darian", "Edric", "Faelan", "Gareth", "Haldor", "Ivor", "Jareth", "Kaelen", "Leoric", "Marek", "Niall", "Orin", "Perrin", "Quinlan", "Roderick", "Soren", "Torin", "Ulric", "Vaelen", "Wulfric", "Xander", "Yorick", "Zephyr", "Alistair", "Bram", "Cedric", "Draven", "Eamon", "Fenris", "Gideon", "Hadrian", "Ignatius", "Jasper", "Kieran", "Lucian", "Magnus", "Nolan", "Oswin", "Percival", "Quentin", "Rowan", "Stellan", "Tristan", "Uriah", "Vance", "Warren", "Xavian", "Yael", "Zane", "Aiden", "Brennan", "Corwin", "Declan", "Evander", "Finnian", "Gavin", "Hector", "Idris", "Julian", "Kell", "Landon", "Malachi", "Nathaniel", "Oberon", "Paxton", "Quill", "Ronan", "Silas", "Theron", "Uther", "Valen", "Weston", "Xenos", "Yannick", "Zarek", "Alaric", "Bastian", "Cassian", "Dorian", "Emrys", "Fletcher", "Garrick", "Henrik", "Ingram", "Jorah", "Kendrick", "Lorne", "Maddox", "Nikolai", "Oren", "Phineas", "Rafferty", "Sebastian", "Tavian", "Ulrich", "Varian", "Wayland", "Aurelia", "Brienne", "Catelyn", "Dahlia", "Elara", "Freya", "Gwendolyn", "Helena", "Isolde", "Jocelyn", "Kiera", "Lyra", "Maeve", "Nadia", "Ophelia", "Petra", "Quinn", "Rhiannon", "Seraphina", "Thalia", "Una", "Valeria", "Willa", "Xenia", "Ysolde", "Zara", "Astrid", "Beatrice", "Celeste", "Delilah", "Evelyn", "Fiona", "Genevieve", "Hazel", "Iris", "Juliet", "Katrina", "Lillian", "Morgana", "Nora", "Octavia", "Penelope", "Rosalind", "Sylvia", "Tamsin", "Ursula", "Vivian", "Winifred", "Yvette", "Zelda", "Adeline", "Clarissa", "Daphne", "Eleanor", "Felicity", "Guinevere", "Hannah", "Imogen", "Jasmine", "Lenora", "Miriam", "Naomi", "Odette", "Philippa", "Rowena", "Sabrina", "Tabitha", "Violet", "Waverly", "Aethel", "Balin", "Caelum", "Dunstan", "Ealdred", "Faraday", "Godric", "Hrothgar", "Isembard", "Jorund", "Kael", "Lothar", "Maelor", "Njal", "Osric", "Penda", "Ragnar", "Sigurd", "Theoden", "Valkor", "Wiglaf", "Alden", "Beric", "Corin", "Daeron", "Elric", "Faramir", "Galen", "Harken", "Isen", "Jarek", "Kaelor", "Loric", "Myron", "Noric", "Orson", "Pryce", "Riven", "Sander", "Toren", "Varek", "Warden"
}

local talents_of

-- colors for classes and races in the guild hall: each its own hue, light
-- enough to read on the dark panels (settings: barrowmaze)
local CLASS_COLORS = {
  { "Barbarian", "#e05a50" }, { "Bard", "#e57cc8" }, { "Fighter", "#e8934a" }, { "Houndmaster", "#c19468" },
  { "Necromancer", "#a98af2" }, { "Priest", "#f3e9c0" }, { "Ranger", "#62c66e" }, { "Thief", "#40c2b2" },
  { "Wizard", "#5ca9f2" }, { "Choose", "#b4b4b4" }, { "MAA", "#93a7c6" }, { "Torchbearer", "#f2c94c" },
}
local RACE_COLORS = {
  { "Human", "#d6d6d6" }, { "Dwarf", "#d08f5e" }, { "Elf", "#9be3a8" }, { "Gnome", "#f19ab8" },
  { "Half-Elf", "#9fd3ea" }, { "Halfling", "#e6c47a" },
}
local function color_key(kind, name) return kind .. "_" .. name:lower():gsub("[^%w]", "") end
do
  local list = { { kind = "section", label = "level ups" },
    { kind = "toggle", key = "level_toast_hide", label = "hide level up toasts after 10 s", hint = "off: a level up toast stays until its ✕", default = false },
    { kind = "section", label = "guild hall: class colors" } }
  for _, c in ipairs(CLASS_COLORS) do list[#list + 1] = { kind = "color", key = color_key("class", c[1]), label = c[1], default = c[2] } end
  list[#list + 1] = { kind = "section", label = "guild hall: race colors" }
  for _, r in ipairs(RACE_COLORS) do list[#list + 1] = { kind = "color", key = color_key("race", r[1]), label = r[1], default = r[2] } end
  list.title = "barrowmaze"
  dm.settings.category(list)
end
local function tag(kind, name)
  if not name or name == "" then return nil end
  local col = dm.settings.get(color_key(kind, name))
  return { kind = "tag", text = name, color = (type(col) == "string" and col:match("^#%x%x%x%x%x%x$")) and col or "#cccccc" }
end

-- the race and class tables (Data.bas)
local RACE_ORDER = { "Dwarf", "Elf", "Gnome", "Half-Elf", "Halfling", "Human" }
local MERC_CLASSES = { "Barbarian", "Bard", "Fighter", "Houndmaster", "Necromancer", "Priest", "Ranger", "Thief", "Wizard", "Choose" }
local LEVEL_AT = { [0] = 0, 3, 11, 23, 39, 59, 75, 87, 95, 99, 100 }
local HP_DIE = { Wizard = 4, Thief = 4, Houndmaster = 4, Bard = 6, Priest = 6, Necromancer = 6, Barbarian = 8, Fighter = 8, Ranger = 8 }
local HEIGHT = { Dwarf = { 43, 49, 55 }, Elf = { 53, 65, 77 }, Gnome = { 34, 40, 46 }, ["Half-Elf"] = { 56, 66, 76 }, Halfling = { 30, 36, 42 }, Human = { 55, 67, 78 } }
local AGE = { Dwarf = { 18, 118, 200 }, Elf = { 100, 375, 650 }, Gnome = { 20, 110, 200 }, ["Half-Elf"] = { 20, 85, 150 }, Halfling = { 20, 85, 150 }, Human = { 18, 25, 32 } }
local RACIAL = {}
for _, r in ipairs(rules.races) do RACIAL[r.name] = r.ability end
-- racial abilities that are a choice, picked with chips before the hire
-- (user). not every "or" is one: a gnome's reroll is "an attack or
-- spellcasting check", one ability
local RACIAL_OPTS = { Elf = { { "+1 bonus to attack", "Attack" }, { "+1 bonus to casting", "Casting" } } }
local function racial_text(a)
  local opts = RACIAL_OPTS[a.race]
  local o = opts and opts[a.racial_option or 0]
  return o and o[1] or RACIAL[a.race]
end

-- the inverse of the normal distribution (Acklam's), for Excel's NORMINV
local function norm_inv(p, mean, sd)
  local a = { -3.969683028665376e+01, 2.209460984245205e+02, -2.759285104469687e+02, 1.383577518672690e+02, -3.066479806614716e+01, 2.506628277459239e+00 }
  local b = { -5.447609879822406e+01, 1.615858368580409e+02, -1.556989798598866e+02, 6.680131188771972e+01, -1.328068155288572e+01 }
  local c = { -7.784894002430293e-03, -3.223964580411365e-01, -2.400758277161838e+00, -2.549732539343734e+00, 4.374664141464968e+00, 2.938163982698783e+00 }
  local d = { 7.784695709041462e-03, 3.224671290700398e-01, 2.445134137142996e+00, 3.754408661907416e+00 }
  local x
  if p < 0.02425 then
    local q = math.sqrt(-2 * math.log(p))
    x = (((((c[1] * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) * q + c[6]) / ((((d[1] * q + d[2]) * q + d[3]) * q + d[4]) * q + 1)
  elseif p > 1 - 0.02425 then
    local q = math.sqrt(-2 * math.log(1 - p))
    x = -(((((c[1] * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) * q + c[6]) / ((((d[1] * q + d[2]) * q + d[3]) * q + d[4]) * q + 1)
  else
    local q = p - 0.5
    local r = q * q
    x = (((((a[1] * r + a[2]) * r + a[3]) * r + a[4]) * r + a[5]) * r + a[6]) * q / (((((b[1] * r + b[2]) * r + b[3]) * r + b[4]) * r + b[5]) * r + 1)
  end
  return mean + sd * x
end

local function is_merc(a) return a.stats ~= nil and a.class ~= "MAA" and a.class ~= "Torchbearer" end

-- a talent roll, as far as it is decided: its text, what is still open (or
-- nil), and how it was decided: { opts (an "or" entry's options), choose
-- (a "Choose talent" entry), copts (the chosen one's options), points
-- (distributable +1s) }
local function is_choose(text) return text == "Choose talent" or text == "Choose a talent" end
local function resolve(tab, t)
  local info = {}
  if not tab then return "talent roll " .. t.sum, "pick their class first", info end
  local function one(n) return tab[tostring(n)] or "?" end
  if t.alt and t.pick ~= "A" and t.pick ~= "B" then
    return one(t.sum) .. " OR " .. one(t.alt), "pick their talents first (A or B)", info
  end
  local text = (t.pick == "B") and one(t.alt) or one(t.sum)
  info.entry = text
  info.opts = or_options(text)
  if info.opts then
    if not (t.option and info.opts[t.option]) then return text, "pick their talents first (one of an \"or\")", info end
    text = info.opts[t.option]
  end
  if is_choose(text) then
    info.choose = true
    if not t.chosen then return text, "pick their chosen talent first", info end
    text = t.chosen
    info.copts = or_options(text)
    if info.copts then
      if not (t.chosen_option and info.copts[t.chosen_option]) then return text, "pick their chosen talent first (one of an \"or\")", info end
      text = info.copts[t.chosen_option]
    end
  end
  info.points = distributable(text)
  if info.points then
    for k = 1, info.points do
      if not STAT_LABEL[(t.cols or {})[k] or ""] then return text, "place their +1s first", info end
    end
  end
  return text, nil, info
end

-- an applicant's talents from its 2d6 sums and its class's table (a class
-- with none, like Choose, shows the sums); other races' ability first
talents_of = function(a)
  local tab = rules.talents[a.class]
  local out = {}
  if a.race ~= "Human" and a.race ~= "Half-Elf" and RACIAL[a.race] then out[#out + 1] = "Racial: " .. racial_text(a) end
  for _, t in ipairs(a.talent_rolls or {}) do out[#out + 1] = (resolve(tab, t)) end
  return out
end

-- what still has to be decided before a hire: the class, then each talent (user)
local function undecided(a)
  if a.class == "Choose" then return "pick their class first" end
  if is_merc(a) and RACIAL_OPTS[a.race] and not RACIAL_OPTS[a.race][a.racial_option or 0] then return "pick their racial ability first" end
  local tab = rules.talents[a.class]
  for _, t in ipairs(a.talent_rolls or {}) do
    local _, need = resolve(tab, t)
    if need then return need end
  end
  return nil
end

-- the +1s placed, stored as stat keys with "" for an empty column (sent as
-- json); the picker wants nil there
local function cols_of(t, points)
  local out = {}
  for k = 1, points do local v = (t.cols or {})[k]; out[k] = STAT_LABEL[v or ""] and v or nil end
  return out
end

-- an applicant's skills at the hire: the background's stat changes and every
-- talent, as named bonuses; skip_k leaves out one talent roll (the one being
-- placed on the picker)
local function applicant_skills(a, skip_k)
  local out = {}
  local fx = {}
  for st, v in pairs(a.background_stats or {}) do if STAT_LABEL[st] then fx[#fx + 1] = { st = st, v = v } end end
  table.sort(fx, function(x, y) return x.st < y.st end)
  for _, x in ipairs(fx) do out[#out + 1] = { name = "Background: " .. (a.background or "?"), add = x.v, to = STAT_LABEL[x.st] } end
  if a.race == "Dwarf" then
    -- user: the +2 HP is a bonus, rolling with advantage a note
    out[#out + 1] = { name = "Racial: +2 HP at LVL 1", add = 2, to = "HP" }
    out[#out + 1] = { name = "Racial: roll HP with advantage", add = "ADV", to = "HP rolls" }
  elseif RACIAL_OPTS[a.race] then
    local o = RACIAL_OPTS[a.race][a.racial_option or 0]
    if o then out[#out + 1] = { name = "Racial: " .. o[1], add = tonumber(o[1]:match("^%+(%d+)")), to = o[2] } end
  elseif a.race ~= "Human" and a.race ~= "Half-Elf" and RACIAL[a.race] then
    out[#out + 1] = { name = "Racial: " .. RACIAL[a.race], add = "", to = "" }
  end
  local tab = rules.talents[a.class]
  for k, t in ipairs(a.talent_rolls or {}) do
    if k ~= skip_k then
      local text, need, info = resolve(tab, t)
      if not need then
        local l = info.points and picked_skills(text, info.points, cols_of(t, info.points)) or talent_skills(text)
        for _, sk in ipairs(l) do out[#out + 1] = sk end
      end
    end
  end
  return out
end

-- an applicant as a hired character would be: stats with every bonus, hp
-- with CON's modifier and HP bonuses
local function applicant_final(a, skip_k)
  local c = { stats = a.stats, skills = applicant_skills(a, skip_k) }
  local stats = {}
  for _, st in ipairs(STATS) do stats[st] = stat(c, st) end
  local hp = a.hp and math.max(1, a.hp + mod(stats.con)) or nil
  return stats, hp and (hp + bonus(c, "HP")) or nil, c
end


-- pay grade: how many digits the gold offered has (the workbook's Len)
local function pay_grade(gold) return #tostring(math.floor(math.max(gold or 0, 0))) end

local function used_names()
  local used = {}
  for _, t in ipairs(dm.campaign.pawn_types()) do used[t.name] = true end
  for _, a in ipairs(((dm.campaign.data().guild or {}).applicants) or {}) do used[a.name or ""] = true end
  return used
end

-- rolls a list of applicants for an offer of gold; the rolls, for the log
local function find_applicants(gold)
  local parts = {}
  local function d(sides, label)
    local r = math.random(1, sides)
    parts[#parts + 1] = { label = label, expr = "d" .. sides, rolls = { r }, total = r }
    return r
  end
  local P = pay_grade(gold)
  local rolls = P + 1
  local sum = 0
  for i = 1, rolls do sum = sum + d(4, "applicants " .. i) end
  -- nobody may come (user: the workbook's "at least 1" is gone)
  local total = math.max(sum - 4, 0)
  local mercs = math.floor(total * rolls / 10)
  local maa = P > 4 and (math.floor(total * 0.3) - 1) or math.floor(total * 0.4)
  maa = math.max(0, math.min(maa, total - mercs))
  local out = {}
  for i = 1, total do
    local r = d(20, "race " .. i)
    out[i] = { race = r < 16 and "Human" or RACE_ORDER[20 - r + 1] }
  end
  for i = 1, total do
    if i <= mercs then out[i].class = MERC_CLASSES[d(10, "class " .. i)]
    elseif i <= mercs + maa then out[i].class = "MAA"
    else out[i].class = "Torchbearer" end
  end
  for i = 1, mercs do
    local a = out[i]
    -- level: d100 against the table, shifted up with the pay
    local roll = d(100, "level " .. i)
    for lv = math.max(0, 7 - P), 10 do
      if roll <= LEVEL_AT[lv] then a.level = lv - (6 - P); break end
    end
    a.level = math.max(1, math.min(a.level or 1, 10))
    -- hp: the class's die each level; a dwarf rolls twice, keeps the best
    -- (their +2 HP is a talent, added at the hire)
    local die = HP_DIE[a.class]
    if die then
      local hp = 0
      for lv = 1, a.level do
        local h = d(die, "hp " .. i .. " level " .. lv)
        if a.race == "Dwarf" then h = math.max(h, d(die, "hp " .. i .. " level " .. lv .. " (dwarf)")) end
        hp = hp + h
      end
      a.hp = hp
    end
    -- stats: 3d6 each, all six again until one is 14 or more
    local tries = 0
    repeat
      tries = tries + 1
      a.stats = {}
      local best = 0
      for _, st in ipairs(STATS) do
        local v = d(6, i .. " " .. STAT_LABEL[st] .. " try " .. tries) + d(6, i .. " " .. STAT_LABEL[st] .. " try " .. tries) + d(6, i .. " " .. STAT_LABEL[st] .. " try " .. tries)
        a.stats[st] = v
        best = math.max(best, v)
      end
    until best >= 14
    local occ = rules.occupations[d(100, "occupation " .. i)] or {}
    a.occupation, a.occupation_note = occ.name, occ.description
    local bg = rules.backgrounds[d(100, "background " .. i)] or {}
    a.background, a.background_note, a.background_stats, a.background_other = bg.name, bg.description, bg.stats, ((bg.other or "--") ~= "--" and bg.other ~= "" and bg.other or nil)
    -- talents: 2d6 on the class's table; humans two, half-elves pick one of
    -- two; other races their racial ability; one more each odd level past 1
    -- the sums are kept: a "Choose" applicant's become talents once a
    -- class is picked (user)
    local function sum(label) return d(6, label) + d(6, label) end
    a.talent_rolls = {}
    local first = { sum = sum(i .. " talent") }
    if a.race == "Half-Elf" then first.alt = sum(i .. " talent (half-elf)") end
    a.talent_rolls[1] = first
    if a.race == "Human" then a.talent_rolls[2] = { sum = sum(i .. " talent (human)") } end
    if a.level > 2 then
      for _ = 2, math.floor((a.level + 1) / 2) do
        local t = { sum = sum(i .. " talent (level)") }
        if a.race == "Half-Elf" then t.alt = sum(i .. " talent (level, half-elf)") end
        a.talent_rolls[#a.talent_rolls + 1] = t
      end
    end
    a.talents = talents_of(a)
    local h = HEIGHT[a.race]
    local inches = math.floor(norm_inv(d(100, "height " .. i) / 100.01, h[2], (h[3] - h[1]) / 6) + 0.5)
    a.height = math.floor(inches / 12) .. "' " .. (inches % 12) .. "\""
    local ag = AGE[a.race]
    a.age = math.floor(norm_inv(d(100, "age " .. i) / 100.01, ag[2], (ag[3] - ag[1]) / 6) + 0.5)
  end
  -- names
  local used = used_names()
  local free = {}
  for _, n in ipairs(HIRE_NAMES) do if not used[n] then free[#free + 1] = n end end
  for i, a in ipairs(out) do
    if #free > 0 then a.name = table.remove(free, math.random(1, #free)) else a.name = "Hireling " .. i end
  end
  return out, parts, { pay = P, total = total, mercs = mercs, maa = maa, torch = total - mercs - maa }
end

local function roll_guild(gold, who)
  local list, parts, count = find_applicants(gold)
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. count.total .. " applicants for " .. fmt(gold) .. " gp", function(d)
    d.guild = { gold = gold, applicants = list, count = count }
  end)
  dice.log_batch("guild hall, " .. fmt(gold) .. " gp: " .. count.total .. " applicants", parts)
  return true
end

-- a "Choose" applicant's class: its talents read that class's table, and
-- its hp is rolled with that class's die (the workbook leaves it to roll)
local function choose_class(index, class, who)
  local g = dm.campaign.data().guild or {}
  local a = (g.applicants or {})[index]
  if not a then return false, "that applicant is gone" end
  if not a.talent_rolls or a.class == "MAA" or a.class == "Torchbearer" then return false, "only a mercenary picks a class" end
  if not rules.talents[class] or not HP_DIE[class] then return false, "no class " .. tostring(class) end
  local parts, hp = {}, nil
  if not a.hp_rolled then
    hp = 0
    for lv = 1, a.level or 1 do
      local r = math.random(1, HP_DIE[class])
      parts[#parts + 1] = { label = (a.name or "") .. " hp level " .. lv, expr = "d" .. HP_DIE[class], rolls = { r }, total = r }
      if a.race == "Dwarf" then
        local r2 = math.random(1, HP_DIE[class])
        parts[#parts + 1] = { label = (a.name or "") .. " hp level " .. lv .. " (dwarf)", expr = "d" .. HP_DIE[class], rolls = { r2 }, total = r2 }
        r = math.max(r, r2)
      end
      hp = hp + r
    end
  end
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. (a.name or "?") .. " is a " .. class, function(d)
    local x = d.guild.applicants[index]
    x.class = class
    x.talents = talents_of(x)
    if hp then x.hp = hp; x.hp_rolled = true end
  end)
  if #parts > 0 then dice.log_batch("guild hall: " .. (a.name or "?") .. "'s hp as a " .. class, parts) end
  return true
end

-- swapping two stats, once per mercenary (user's house rule; undo takes it back)
local function swap_stats(index, s1, s2, who)
  local a = ((dm.campaign.data().guild or {}).applicants or {})[index]
  if not a or not is_merc(a) then return false, "only a mercenary swaps stats" end
  if a.swapped then return false, (a.name or "?") .. " has swapped stats already" end
  if not STAT_LABEL[s1] or not STAT_LABEL[s2] or s1 == s2 then return false, "pick two different stats" end
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. (a.name or "?") .. " swaps " .. STAT_LABEL[s1] .. " and " .. STAT_LABEL[s2], function(d)
    local x = d.guild.applicants[index]
    x.stats[s1], x.stats[s2] = x.stats[s2], x.stats[s1]
    x.swapped = { s1, s2 }
  end)
  return true
end

-- an "A OR B" talent: which one
local function pick_talent(index, k, pick, who)
  local a = ((dm.campaign.data().guild or {}).applicants or {})[index]
  local t = a and (a.talent_rolls or {})[k]
  if not t or not t.alt then return false, "that talent has no choice" end
  if a.class == "Choose" then return false, "pick their class first" end
  if pick ~= "A" and pick ~= "B" then return false, "A or B" end
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. (a.name or "?") .. " takes talent " .. pick, function(d)
    local x = d.guild.applicants[index]
    local r = x.talent_rolls[k]
    r.pick, r.option, r.chosen, r.chosen_option, r.cols = pick, nil, nil, nil, nil
    x.talents = talents_of(x)
  end)
  return true
end

-- a talent entry that is a choice itself: which option
local function pick_option(index, k, option, who)
  local a = ((dm.campaign.data().guild or {}).applicants or {})[index]
  local t = a and (a.talent_rolls or {})[k]
  local tab = a and rules.talents[a.class]
  if not t or not tab then return false, "that talent has no choice" end
  if t.alt and t.pick ~= "A" and t.pick ~= "B" then return false, "pick A or B first" end
  local text = (t.pick == "B") and tab[tostring(t.alt)] or tab[tostring(t.sum)]
  local opts = text and or_options(text)
  if not opts or type(option) ~= "number" or not opts[option] then return false, "that talent has no such choice" end
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. (a.name or "?") .. " takes " .. opts[option], function(d)
    local x = d.guild.applicants[index]
    local r = x.talent_rolls[k]
    r.option, r.chosen, r.chosen_option, r.cols = option, nil, nil, nil
    x.talents = talents_of(x)
  end)
  return true
end


-- a racial ability that is a choice (an elf's +1 to attack or casting)
local function pick_racial(index, option, who)
  local a = ((dm.campaign.data().guild or {}).applicants or {})[index]
  local opts = a and is_merc(a) and RACIAL_OPTS[a.race]
  if not opts then return false, "their racial ability has no choice" end
  if type(option) ~= "number" or not opts[option] then return false, "that racial ability has no such choice" end
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. (a.name or "?") .. " takes " .. opts[option][1], function(d)
    local x = d.guild.applicants[index]
    x.racial_option = option
    x.talents = talents_of(x)
  end)
  return true
end

-- "Choose talent": one from the class's table (no "Choose" and no
-- distributable stats in the list, user), then its option if it has any
local function pick_chosen(index, k, chosen, option, who)
  local a = ((dm.campaign.data().guild or {}).applicants or {})[index]
  local t = a and (a.talent_rolls or {})[k]
  local tab = a and rules.talents[a.class]
  if not t or not tab then return false, "that talent has no choice" end
  local _, _, info = resolve(tab, t)
  if not info.choose then return false, "that talent is not a choice of talent" end
  local ok = false
  for _, e in ipairs(class_talents(a.class, true)) do if e == chosen then ok = true end end
  if not ok then return false, a.class .. " has no talent " .. tostring(chosen) end
  local opts = or_options(chosen)
  if option ~= nil and not (opts and type(option) == "number" and opts[option]) then return false, "that talent has no such choice" end
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. (a.name or "?") .. " takes " .. ((opts and option) and opts[option] or chosen), function(d)
    local r = d.guild.applicants[index].talent_rolls[k]
    r.chosen, r.chosen_option, r.cols = chosen, option, nil
    d.guild.applicants[index].talents = talents_of(d.guild.applicants[index])
  end)
  return true
end

-- distributable stats: where each +1 goes (stat keys, "" for none yet)
local function place_points(index, k, cols, who)
  local a = ((dm.campaign.data().guild or {}).applicants or {})[index]
  local t = a and (a.talent_rolls or {})[k]
  local tab = a and rules.talents[a.class]
  if not t or not tab or type(cols) ~= "table" then return false, "that talent has no +1s" end
  local text, _, info = resolve(tab, t)
  if not info.points then return false, "that talent has no +1s" end
  local l = {}
  for i = 1, info.points do
    local v = cols[i]
    if v ~= nil and v ~= "" and not STAT_LABEL[v] then return false, "no stat " .. tostring(v) end
    l[i] = (v and STAT_LABEL[v]) and v or ""
  end
  dm.campaign.edit((who and (who .. ": ") or "") .. "the guild hall: " .. (a.name or "?") .. "'s " .. text, function(d)
    local x = d.guild.applicants[index]
    x.talent_rolls[k].cols = l
    x.talents = talents_of(x)
  end)
  return true
end

-- a hire: a pawn type of its own (a Player hero) and a follower's character
local function hire(index, who)
  local g = dm.campaign.data().guild or {}
  local a = (g.applicants or {})[index]
  if not a then return false, "that applicant is gone" end
  local name = (a.name or ""):match("^%s*(.-)%s*$")
  if name == "" then return false, "give them a name" end
  local open = undecided(a)
  if open then return false, open end
  local stats, hp, xp, skills = {}, 1, 0, {}
  local full = 1
  if a.class == "MAA" or a.class == "Torchbearer" then
    for _, st in ipairs(STATS) do stats[st] = a.class == "MAA" and 12 or 10 end
  else
    -- the rolled scores; the background's changes and the talents are named
    -- bonuses on top (user)
    for _, st in ipairs(STATS) do stats[st] = (a.stats or {})[st] or 10 end
    local final, max, c = applicant_final(a)
    skills = c.skills
    hp = math.max(1, (a.hp or 0) + mod(final.con))
    full = max or hp
    xp = (rules.levels[a.level or 1] or {}).xp or 0
  end
  local id, why = dm.campaign.add_pawn_type { name = name, side = "Player", hero = true }
  if not id then return false, why end
  local hired_on = playing_day() -- pay day every 7 days from the day being played
  dm.campaign.edit((who and (who .. ": ") or "") .. "hire " .. name, function(d)
    d.characters = d.characters or {}
    d.characters[id] = { class = a.class, xp = xp, hp = full, max_hp = hp, follower = true, share = 0.5, stats = stats, skills = skills, spells = {}, hired = hired_on,
      note = a.background_other, bio = { race = a.race, background = a.background, occupation = a.occupation, height = a.height,
        age = a.age and tostring(a.age) or nil, languages = { "Common" } } }
    if d.guild and d.guild.applicants then table.remove(d.guild.applicants, index) end
  end)
  dm.status("hired " .. name .. ": place their pawn from the pawn panel", "success")
  return true
end

-- the offers the workbook's Guild sheet lets you pick (its I2 list)
local OFFERS = { "0", "10", "100", "1000", "10000", "100000" }
local guild_form = { gold = 100 }
local guild_pick = nil
local swap_form = {} -- { index, a, b }: the two stats picked to swap

draw_guild = function()
  local p = panels.guild
  if not p then return end
  local g = dm.campaign.data().guild or {}
  local P = pay_grade(guild_form.gold)
  local function send(op, a)
    if dm.is_dm() then
      if op == "roll" then return roll_guild(a.gold) end
      if op == "hire" then return hire(a.index) end
      if op == "name" then
        dm.campaign.edit("the guild hall: rename to " .. a.name, function(d) d.guild.applicants[a.index].name = a.name end)
        return true
      end
      if op == "class" then return choose_class(a.index, a.class) end
      if op == "swap" then return swap_stats(a.index, a.a, a.b) end
      if op == "talent" then return pick_talent(a.index, a.k, a.pick) end
      if op == "option" then return pick_option(a.index, a.k, a.option) end
      if op == "chosen" then return pick_chosen(a.index, a.k, a.chosen, a.option) end
      if op == "racial" then return pick_racial(a.index, a.option) end
      if op == "points" then return place_points(a.index, a.k, a.cols) end
    end
    if dm.send("guild", { op = op, gold = a.gold, index = a.index, name = a.name, class = a.class, a = a.a, b = a.b, k = a.k, pick = a.pick, option = a.option,
      chosen = a.chosen, cols = a.cols }) then return true end
    return false, "not joined"
  end
  local items = {
    { kind = "row",
      { kind = "choice", label = "gold offered", options = OFFERS, value = tostring(math.floor(guild_form.gold)), on_change = function(v) guild_form.gold = tonumber(v) or 0; draw_guild() end },
      { kind = "button", label = "find applicants", style = "primary", on_click = function()
        guild_pick = nil
        report(send("roll", { gold = guild_form.gold }))
      end } },
    { kind = "text", text = "pay grade " .. P .. " (its digits): " .. (P + 1) .. "d4-4 applicants, " .. (P + 1) .. "0% of them classed, mercenaries level " .. math.max(1, P - 5) .. " to " .. math.min(10, P + 4), style = "muted" },
  }
  local list = {}
  for i, a in ipairs(g.applicants or {}) do
    local line = (a.level and ("level " .. a.level) or "") .. (a.hp and (" · hp " .. a.hp) or (HP_DIE[a.class] == nil and a.level and " · hp: roll" or ""))
    local st = {}
    if a.stats then for _, s2 in ipairs(STATS) do st[#st + 1] = STAT_LABEL[s2] .. " " .. a.stats[s2] end end
    list[#list + 1] = { text = (a.name or "?") .. (line ~= "" and (" · " .. line) or ""), sub = #st > 0 and table.concat(st, " ") or "no stats (" .. (a.class == "MAA" and "12s" or "10s") .. " when hired)",
      active = guild_pick == i, on_click = function() guild_pick = (guild_pick ~= i) and i or nil; draw_guild() end,
      right = { tag("race", a.race), tag("class", a.class),
        { kind = "button", label = "hire", enabled = undecided(a) == nil, tip = undecided(a),
          on_click = function() report(send("hire", { index = i })); guild_pick = nil end } } }
  end
  if g.count then
    items[#items + 1] = { kind = "section", title = "applicants for " .. fmt(g.gold or 0) .. " gp",
      description = g.count.total .. " came: " .. g.count.mercs .. " mercenaries, " .. g.count.maa .. " men-at-arms, " .. g.count.torch .. " torchbearers. every roll is in the dice log" }
  end
  items[#items + 1] = { kind = "list", items = list, empty = g.count and "nobody came" or "nobody yet: offer some gold" }
  -- the picked applicant, pinned at the bottom (user: readable on a TV)
  local list_items = items
  items = {}
  local a = guild_pick and (g.applicants or {})[guild_pick]
  if swap_form.index ~= guild_pick then swap_form = {} end
  if a then
    local idx = guild_pick
    items[#items + 1] = { kind = "section", title = a.name or "?", description = "click hire to take them on: the background and talents become named bonuses on their sheet" }
    items[#items + 1] = { kind = "textbox", label = "name", value = a.name or "", on_change = function(v)
      v = v:match("^%s*(.-)%s*$")
      if v ~= "" then report(send("name", { index = idx, name = v })) end
    end }
    -- big enough to read from across the table (user: a TV)
    items[#items + 1] = { kind = "row", tag("race", a.race), tag("class", a.class),
      { kind = "text", text = (a.level and ("level " .. a.level) or "") .. (a.hp and (" · hp " .. a.hp) or ""), style = "strong" } }
    if a.class == "Choose" then
      local classes = {}
      for _, c in ipairs(MERC_CLASSES) do if c ~= "Choose" then classes[#classes + 1] = c end end
      items[#items + 1] = { kind = "choice", label = "pick a class (talents follow the rolls below, hp is rolled)", options = classes, value = "",
        on_change = function(v) report(send("class", { index = idx, class = v })) end }
    end
    if a.occupation then items[#items + 1] = { kind = "text", text = "occupation: " .. a.occupation .. (a.occupation_note and (" (" .. a.occupation_note .. ")") or "") } end
    if a.background then
      local fx = {}
      for st, v in pairs(a.background_stats or {}) do fx[#fx + 1] = signed(v) .. " " .. STAT_LABEL[st] end
      table.sort(fx)
      items[#items + 1] = { kind = "text", text = "background: " .. a.background .. (#fx > 0 and (" (" .. table.concat(fx, ", ") .. ")") or "")
        .. (a.background_note and (": " .. a.background_note) or "") .. (a.background_other and (" · " .. a.background_other) or "") }
    end
    if a.stats then
      local st = {}
      for _, s2 in ipairs(STATS) do st[#st + 1] = STAT_LABEL[s2] .. " " .. a.stats[s2] end
      items[#items + 1] = { kind = "text", text = table.concat(st, "  "), style = "strong" }
    end
    if (a.talents and #a.talents > 0) or (a.talent_rolls and #a.talent_rolls > 0) then
      items[#items + 1] = { kind = "text", text = "talents", style = "muted" }
      local tab = rules.talents[a.class]
      local tl = {}
      -- a list for the rows so far, then a picker (a grid) when one comes
      local function flush()
        if #tl > 0 then items[#items + 1] = { kind = "list", items = tl }; tl = {} end
      end
      local function chips(label, opts, value, on_pick)
        tl[#tl + 1] = { text = label, right = { { kind = "choice", options = opts, value = value or "",
          on_change = function(v) for oi, o in ipairs(opts) do if o == v then on_pick(oi) end end end } } }
      end
      if a.race ~= "Human" and a.race ~= "Half-Elf" and RACIAL[a.race] then
        tl[#tl + 1] = { text = "Racial: " .. RACIAL[a.race] }
        local ro = is_merc(a) and RACIAL_OPTS[a.race]
        if ro then
          local labels = {}
          for _, o in ipairs(ro) do labels[#labels + 1] = o[1] end
          chips("   which one?", labels, ro[a.racial_option or 0] and ro[a.racial_option][1], function(oi) report(send("racial", { index = idx, option = oi })) end)
        end
      end
      for k, roll in ipairs(a.talent_rolls or {}) do
        local text, _, info = resolve(tab, roll)
        if roll.alt and tab then
          -- "A OR B": chips to pick one; the full text of both stays readable
          local settled = roll.pick == "A" or roll.pick == "B"
          tl[#tl + 1] = { text = settled and info.entry or ("A: " .. (tab[tostring(roll.sum)] or "?") .. "   B: " .. (tab[tostring(roll.alt)] or "?")),
            right = { { kind = "choice", options = { "A", "B" }, value = roll.pick or "", tip = "which of the two",
              on_change = function(v) report(send("talent", { index = idx, k = k, pick = v })) end } } }
        else
          tl[#tl + 1] = { text = info.entry or text }
        end
        -- an entry that is a choice itself: a chip for each option, under it
        if info.opts then
          chips("   which one?", info.opts, roll.option and info.opts[roll.option], function(oi) report(send("option", { index = idx, k = k, option = oi })) end)
        end
        -- "Choose talent": one from the class's table, then its option
        if info.choose then
          tl[#tl + 1] = { text = "   which talent?", right = { { kind = "choice", style = "dropdown", options = class_talents(a.class, true), value = roll.chosen or "",
            on_change = function(v) report(send("chosen", { index = idx, k = k, chosen = v })) end } } }
          if info.copts then
            chips("   which one?", info.copts, roll.chosen_option and info.copts[roll.chosen_option],
              function(oi) report(send("chosen", { index = idx, k = k, chosen = roll.chosen, option = oi })) end)
          end
        end
        -- distributable stats: the sheet's picker, scores before these +1s
        if info.points and a.stats then
          flush()
          local cols = cols_of(roll, info.points)
          local before = applicant_final(a, k)
          local picker = stat_picker(info.points, cols, function(key) return before[key] end, function()
            local l = {}
            for n = 1, info.points do l[n] = cols[n] or "" end
            report(send("points", { index = idx, k = k, cols = l }))
          end)
          for _, x in ipairs(picker) do items[#items + 1] = x end
        end
      end
      flush()
    end
    if is_merc(a) then
      if a.swapped then
        items[#items + 1] = { kind = "text", text = "swapped " .. STAT_LABEL[a.swapped[1]] .. " and " .. STAT_LABEL[a.swapped[2]] .. " (once only; undo takes it back)", style = "muted" }
      else
        swap_form.index = idx
        local labels, by = {}, {}
        for _, st in ipairs(STATS) do labels[#labels + 1] = STAT_LABEL[st]; by[STAT_LABEL[st]] = st end
        items[#items + 1] = { kind = "row",
          { kind = "text", text = "Swap two stats:", style = "strong" },
          { kind = "choice", style = "dropdown", options = labels, value = swap_form.a and STAT_LABEL[swap_form.a] or "", on_change = function(v) swap_form.a = by[v]; draw_guild() end },
          { kind = "choice", style = "dropdown", options = labels, value = swap_form.b and STAT_LABEL[swap_form.b] or "", on_change = function(v) swap_form.b = by[v]; draw_guild() end },
          { kind = "button", label = "OK", style = "primary", enabled = swap_form.a ~= nil and swap_form.b ~= nil and swap_form.a ~= swap_form.b,
            on_click = function()
              local ok, why = send("swap", { index = idx, a = swap_form.a, b = swap_form.b })
              report(ok, why)
              swap_form = {}
            end } }
      end
    end
    local still = undecided(a)
    if still then items[#items + 1] = { kind = "text", text = "to hire: " .. still, style = "hint" } end
    if a.height then items[#items + 1] = { kind = "text", text = a.height .. " tall · " .. tostring(a.age) .. " years old", style = "muted" } end
    -- the scores as they will be, changing with each pick (user: checked before the hire)
    if is_merc(a) and a.class ~= "Choose" then
      local final, max = applicant_final(a)
      local st = {}
      for _, s2 in ipairs(STATS) do
        local d = final[s2] - a.stats[s2]
        st[#st + 1] = STAT_LABEL[s2] .. " " .. final[s2] .. (d ~= 0 and (" (" .. signed(d) .. ")") or "")
      end
      items[#items + 1] = { kind = "text", text = "after hire: " .. table.concat(st, "  ") .. (max and ("  · hp " .. max) or ""), style = "strong",
        tip = "the rolled scores with the background and the talents picked so far; hp with CON's modifier" }
    end
  end
  p.set(list_items)
  p.footer(items)
end

-- players use the guild through the DM
guild_action = function(player, a)
  if a.op == "roll" then
    if type(a.gold) ~= "number" or a.gold < 0 then return false, "offer some gold" end
    return roll_guild(a.gold, player)
  elseif a.op == "hire" then
    if type(a.index) ~= "number" then return false, "which applicant?" end
    return hire(a.index, player)
  elseif a.op == "swap" then
    if type(a.index) ~= "number" or type(a.a) ~= "string" or type(a.b) ~= "string" then return false, "which stats?" end
    return swap_stats(a.index, a.a, a.b, player)
  elseif a.op == "option" then
    if type(a.index) ~= "number" or type(a.k) ~= "number" or type(a.option) ~= "number" then return false, "which talent?" end
    return pick_option(a.index, a.k, a.option, player)
  elseif a.op == "racial" then
    if type(a.index) ~= "number" or type(a.option) ~= "number" then return false, "which ability?" end
    return pick_racial(a.index, a.option, player)
  elseif a.op == "chosen" then
    if type(a.index) ~= "number" or type(a.k) ~= "number" or type(a.chosen) ~= "string" then return false, "which talent?" end
    return pick_chosen(a.index, a.k, a.chosen, a.option, player)
  elseif a.op == "points" then
    if type(a.index) ~= "number" or type(a.k) ~= "number" or type(a.cols) ~= "table" then return false, "which talent?" end
    return place_points(a.index, a.k, a.cols, player)
  elseif a.op == "talent" then
    if type(a.index) ~= "number" or type(a.k) ~= "number" or type(a.pick) ~= "string" then return false, "which talent?" end
    return pick_talent(a.index, a.k, a.pick, player)
  elseif a.op == "class" then
    if type(a.index) ~= "number" or type(a.class) ~= "string" then return false, "which applicant?" end
    return choose_class(a.index, a.class, player)
  elseif a.op == "name" then
    local g = dm.campaign.data().guild or {}
    if type(a.index) ~= "number" or not (g.applicants or {})[a.index] or type(a.name) ~= "string" or a.name == "" then return false, "which applicant?" end
    dm.campaign.edit(player .. ": the guild hall: rename to " .. a.name:sub(1, 60), function(d) d.guild.applicants[a.index].name = a.name:sub(1, 60) end)
    return true
  end
  return false, "the guild hall has no " .. tostring(a.op)
end
end

-- ---- the spell catalog: every Barrowmaze spell (rules.spells, the
-- workbook's lists with their descriptions) in a grid; search, filters by
-- list and tier, a click shows the whole spell and adds it to a character.
-- DC 10 + the tier (user) ----

local draw_spells
do
local LIST_COLORS = { Wizard = "#5ca9f2", Priest = "#f2c94c", Necromancer = "#a98af2", Ranger = "#62c66e", Bard = "#e57cc8" }
local sp_search, sp_list, sp_tier, sp_pick, sp_to = "", "all", "all", nil, nil
-- sort: class (then spell level, then name), spell level (then name), name.
-- one that sorts nothing here (class with one class picked, spell level
-- with one tier) is greyed out and the next one sorts (user)
local SPELL_SORTS = { "spell level", "name", "class" }
local sp_sort = "class"

local function lists()
  local out, seen = {}, {}
  for _, x in ipairs(rules.spells) do if not seen[x.list] then seen[x.list] = true; out[#out + 1] = x.list end end
  return out
end

-- the characters a spell can go to: those this screen may edit
local function casters()
  local out = {}
  for _, t in ipairs(dm.campaign.pawn_types()) do
    if t.hero and t.side == "Player" and character(t.id) and editable(t.id) then out[#out + 1] = { id = t.id, name = t.name } end
  end
  table.sort(out, function(a, b) return a.name < b.name end)
  return out
end

local function add_spell(type_id, name)
  local c = character(type_id)
  if not c then return false, "who?" end
  for _, x in ipairs(c.spells or {}) do
    if x.name == name then return false, name_of(type_id) .. " has " .. name .. " already" end
  end
  local l = {}
  for _, x in ipairs(c.spells or {}) do l[#l + 1] = { name = x.name, lost = x.lost, color = x.color, icon = x.icon } end
  l[#l + 1] = { name = name, lost = false }
  local ok, why = set(type_id, "spells", l)
  if ok then dm.status(name_of(type_id) .. " learns " .. name, "success") end
  return ok, why
end

draw_spells = function()
  local p = panels.spells
  if not p then return end
  local want = (sp_search or ""):lower():match("^%s*(.-)%s*$")
  -- tiers of the list picked (a ranger's remedies go from -1)
  local tiers, seen_t = {}, {}
  for _, x in ipairs(rules.spells) do
    if (sp_list == "all" or x.list == sp_list) and not seen_t[x.tier] then seen_t[x.tier] = true; tiers[#tiers + 1] = x.tier end
  end
  table.sort(tiers)
  if sp_tier ~= "all" and not seen_t[tonumber(sp_tier)] then sp_tier = "all" end
  local tier_opts = { "all" }
  for _, t in ipairs(tiers) do tier_opts[#tier_opts + 1] = tostring(t) end
  local off = {}
  if sp_list ~= "all" then off[#off + 1] = "class" end
  if sp_tier ~= "all" then off[#off + 1] = "spell level" end
  local function is_off(k) for _, o in ipairs(off) do if o == k then return true end end return false end
  local sort = sp_sort
  if is_off(sort) then sort = is_off("spell level") and "name" or "spell level" end
  local order = {}
  for i, x in ipairs(rules.spells) do order[#order + 1] = i end
  local list_rank = {}
  for k, l in ipairs(lists()) do list_rank[l] = k end
  table.sort(order, function(i, j)
    local a, b = rules.spells[i], rules.spells[j]
    if sort == "class" and a.list ~= b.list then return list_rank[a.list] < list_rank[b.list] end
    if sort ~= "name" and a.tier ~= b.tier then return a.tier < b.tier end
    if a.name:lower() ~= b.name:lower() then return a.name:lower() < b.name:lower() end
    return i < j
  end)
  local cells, shown, picked = {}, 0, nil
  for _, i in ipairs(order) do
    local x = rules.spells[i]
    local hit = want == "" or x.name:lower():find(want, 1, true) or x.description:lower():find(want, 1, true)
    if hit and (sp_list == "all" or x.list == sp_list) and (sp_tier == "all" or tostring(x.tier) == sp_tier) then
      shown = shown + 1
      if sp_pick == i then picked = x end
      cells[#cells + 1] = { text = x.name, sub = (sp_list == "all" and (x.list .. " · ") or "") .. "level " .. x.tier .. " · DC " .. (10 + x.tier),
        tip = x.description, active = sp_pick == i, style = { fill = LIST_COLORS[x.list] or "#b4b4b4" },
        on_click = function() sp_pick = (sp_pick ~= i) and i or nil; draw_spells() end }
    end
  end
  local list_opts = { "all" }
  for _, l in ipairs(lists()) do list_opts[#list_opts + 1] = l end
  p.header {
    { kind = "textbox", label = "search", value = sp_search, placeholder = "a name or words in the description", on_change = function(v) sp_search = v; draw_spells() end },
    { kind = "row",
      { kind = "choice", style = "dropdown", label = "class", options = list_opts, value = sp_list, on_change = function(v) sp_list = v; draw_spells() end },
      { kind = "choice", style = "dropdown", label = "spell level", options = tier_opts, value = sp_tier, on_change = function(v) sp_tier = v; draw_spells() end },
      { kind = "choice", style = "dropdown", label = "sort by", options = SPELL_SORTS, disabled = off, value = sort,
        tip = #off > 0 and ("greyed out: " .. table.concat(off, " and ") .. " sorts nothing with one picked") or nil,
        on_change = function(v) sp_sort = v; draw_spells() end } },
    { kind = "text", text = shown .. " of " .. #rules.spells .. " spells", style = "muted" },
  }
  if #cells > 0 then p.set { { kind = "grid", columns = 3, items = cells } }
  else p.set { { kind = "text", text = "no spell matches", style = "muted" } } end
  -- the picked spell, whole, pinned at the bottom
  if not picked then p.footer(nil); return end
  local foot = { { kind = "section", title = picked.name, description = picked.list .. " · level " .. picked.tier .. " · DC " .. (10 + picked.tier) },
    { kind = "text", text = "range " .. picked.range .. " · " .. picked.duration, style = "muted" },
    { kind = "text", text = picked.description } }
  local who = casters()
  if #who > 0 then
    local names, by = {}, {}
    for _, w in ipairs(who) do names[#names + 1] = w.name; by[w.name] = w.id end
    if not (sp_to and by[sp_to]) then sp_to = nil end
    foot[#foot + 1] = { kind = "row",
      { kind = "choice", style = "dropdown", label = "add to", options = names, value = sp_to or "", on_change = function(v) sp_to = v; draw_spells() end },
      { kind = "button", label = "add", style = "primary", enabled = sp_to ~= nil, tip = sp_to and nil or "pick who learns it",
        on_click = function() report(add_spell(by[sp_to], picked.name)) end } }
  end
  p.footer(foot)
end
end

-- ---- a magic item (the workbook's Boon): a new catalog item from a weapon
-- or armour, with a bonus and properties, maybe given to someone ----

local draw_magic
local function new_boon(kind) return { kind = kind or "weapon", base = "", name = "", bonus = 1, props = "", give = "", effects = {}, it = "adds", to = "AC", value = 1 } end
local boon = new_boon()
-- what a magic item does while equipped (user, Dec 14): it sets a stat or AC
-- (gloves of DEX 18: the higher of that and the score with every other
-- bonus counts) or adds to anything a talent can. a weapon keeps its own
-- atk bonus too; armour's +1 AC is "adds 1 to AC"
local SET_TARGETS = { "STR", "DEX", "CON", "INT", "WIS", "CHA", "AC" }
local BOON_KINDS = { "weapon", "armour", "item" }

local function effect_line(kind, e)
  if kind == "sets" then return "sets " .. e.to .. " to " .. fmt(e.value) end
  return signed(e.add) .. " " .. e.to
end

draw_magic = function()
  local p = panels.magic
  if not p then return end
  if not dm.is_dm() then p.set { { kind = "text", text = "the DM makes magic items", style = "muted" } }; return end
  local bases, by = {}, {}
  for _, e in ipairs(inv.catalog_items()) do
    local fits = boon.kind == "item" and (e.kind ~= "weapon" and e.kind ~= "armour") or e.kind == boon.kind
    if fits then bases[#bases + 1] = e.name; by[e.name] = e end
  end
  local heroes = { "(nobody)" }
  local hero_id = {}
  for _, t in ipairs(dm.campaign.pawn_types()) do
    if t.hero and t.side == "Player" then heroes[#heroes + 1] = t.name; hero_id[t.name] = t.id end
  end
  local exists = boon.name ~= "" and inv.lookup(boon.name) ~= nil
  local base = by[boon.base]
  local placeholder = ({ weapon = "Longsword +1", armour = "Chainmail +1", item = "Gloves of Dexterity" })[boon.kind]
  local items = {
    { kind = "choice", label = "a magic", options = BOON_KINDS, value = boon.kind,
      on_change = function(v) boon = new_boon(v); draw_magic() end },
    { kind = "choice", style = "dropdown", label = "made from", options = bases, value = boon.base,
      tip = #bases == 0 and ("no " .. boon.kind .. " in the item catalog") or nil, on_change = function(v) boon.base = v; draw_magic() end },
    { kind = "textbox", label = "name", value = boon.name, placeholder = placeholder,
      on_change = function(v) boon.name = v:match("^%s*(.-)%s*$"); draw_magic() end },
  }
  local props = { kind = "textbox", label = "more properties", value = boon.props, placeholder = "sheds light", on_change = function(v) boon.props = v end }
  if boon.kind == "weapon" then
    items[#items + 1] = { kind = "row",
      { kind = "number", label = "atk bonus", value = boon.bonus, min = -10, max = 10, tip = "the weapon's own: to hit and damage", on_change = function(v) boon.bonus = v end },
      props }
  else
    items[#items + 1] = props
  end
  -- its effects while equipped: listed, then a row to add one
  local rows = {}
  for i, x in ipairs(boon.effects) do
    rows[#rows + 1] = { text = effect_line(x.kind, x), right = { { kind = "button", label = "remove", style = "quiet", on_click = function()
      table.remove(boon.effects, i)
      draw_magic()
    end } } }
  end
  items[#items + 1] = { kind = "text", text = "while equipped", style = "label" }
  items[#items + 1] = { kind = "list", items = rows, empty = boon.kind == "weapon" and "no more than its atk bonus" or "nothing yet: add what it sets or adds" }
  local targets = boon.it == "sets" and SET_TARGETS or SKILL_TARGETS
  local known = false
  for _, t in ipairs(targets) do if t == boon.to then known = true end end
  if not known then boon.to = targets[1] end
  items[#items + 1] = { kind = "row",
    { kind = "choice", options = { "sets", "adds" }, value = boon.it, on_change = function(v)
      boon.it = v
      boon.value = v == "sets" and 18 or 1
      draw_magic()
    end },
    { kind = "choice", style = "dropdown", label = boon.it == "sets" and "sets" or "adds to", options = targets, value = boon.to,
      on_change = function(v) boon.to = v; draw_magic() end },
    { kind = "number", label = boon.it == "sets" and "to" or "adds", value = boon.value, min = boon.it == "sets" and 1 or -10, max = boon.it == "sets" and 30 or 10,
      on_change = function(v) boon.value = v end },
    { kind = "button", label = "add effect", on_click = function()
      boon.effects[#boon.effects + 1] = boon.it == "sets" and { kind = "sets", to = boon.to, value = boon.value } or { kind = "adds", to = boon.to, add = boon.value }
      draw_magic()
    end } }
  items[#items + 1] = { kind = "choice", style = "dropdown", label = "give to", options = heroes, value = boon.give ~= "" and boon.give or "(nobody)",
    on_change = function(v) boon.give = v == "(nobody)" and "" or v end }
  if exists then items[#items + 1] = { kind = "text", text = "An item with this name already exists", style = "warning" } end
  local magic = boon.kind == "weapon" and boon.bonus ~= 0 or #boon.effects > 0
  items[#items + 1] = { kind = "button", label = "add it", style = "primary", enabled = base ~= nil and boon.name ~= "" and not exists and magic,
    tip = base == nil and "pick what it is made from" or (boon.name == "" and "give it a name" or ((not magic) and "add what it sets or adds" or nil)),
    on_click = function()
      local st = {}
      for k, v in pairs(base.stats or {}) do st[k] = v end
      local extra = {}
      if boon.kind == "weapon" then st.atk = (tonumber(st.atk) or 0) + boon.bonus end
      for _, kind in ipairs({ "sets", "adds" }) do
        local list = {}
        for _, y in ipairs(type(st[kind]) == "table" and st[kind] or {}) do list[#list + 1] = y end
        for _, x in ipairs(boon.effects) do
          if x.kind == kind then
            list[#list + 1] = kind == "sets" and { to = x.to, value = x.value } or { to = x.to, add = x.add }
            extra[#extra + 1] = effect_line(kind, x)
          end
        end
        st[kind] = #list > 0 and list or nil
      end
      if boon.props ~= "" then extra[#extra + 1] = boon.props end
      if #extra > 0 then st.properties = ((st.properties or "") ~= "" and (st.properties .. ", ") or "") .. table.concat(extra, ", ") end
      local id, why = inv.add_catalog_item({ name = boon.name, weight = base.weight, cost = base.cost, kind = base.kind, stats = st },
        "magic item: " .. boon.name)
      if not id then report(false, why); return end
      if boon.give ~= "" and hero_id[boon.give] then
        report(inv.add(inv.key_of_type(hero_id[boon.give]), { item = id, group = "gear" }))
      end
      dm.status("added " .. boon.name .. (boon.give ~= "" and (" to " .. boon.give .. "'s gear") or " to the item catalog"), "success")
      boon = new_boon(boon.kind)
      draw_magic()
    end }
  p.set(items)
end

local DRAW = { spells = draw_spells, loot = draw_loot, magic = draw_magic, bank = draw_bank, log = draw_log, grave = draw_grave, calendar = draw_calendar, guild = draw_guild, spending = draw_spending }
local TITLES = { spells = { "spell catalog", 560 }, loot = { "loot manager", 500 }, magic = { "magic item", 420 }, bank = { "sell loot", 520 }, spending = { "spending", 480 }, log = { "loot log", 440 }, grave = { "grave", 440 }, calendar = { "calendar", 460 }, guild = { "guild hall", 520 } }
local function open(which)
  if not panels[which] then panels[which] = dm.panel { id = which, title = TITLES[which][1], width = TITLES[which][2] } end
  DRAW[which]()
  panels[which].show()
end

-- characters from before the sheet counted stat bonuses: their scores were
-- the workbook's, bonuses in. once, take the bonuses out (the totals stay)
local function keep_scores()
  if not dm.is_dm() then return end
  local d = dm.campaign.data()
  if d.stats_apart or not d.characters or next(d.characters) == nil then return end
  dm.campaign.edit("barrowmaze: stat bonuses from skills count on the sheet", function(x)
    for _, c in pairs(x.characters) do scores_apart(c) end
    x.stats_apart = true
  end)
end

-- campaigns imported before the catalog was the DM's: their items were the
-- workbook's shop, read at start. once, the shop goes into the catalog
local function keep_shop()
  if not dm.is_dm() then return end
  local d = dm.campaign.data()
  if d.shop_copied or not d.characters or next(d.characters) == nil then return end
  inv.add_catalog_items(rules.shop, "the workbook's shop into the item catalog")
  dm.campaign.edit("the shop is in the catalog", function(x) x.shop_copied = true end)
end

-- calendars from before the 28-day months (user, Dec 14) may hold a 29th to
-- 31st the addon made by counting real days. once, the days are numbered
-- again in order from the first (the workbook's already skip those), and the
-- spending and loot logs follow their days
local function keep_calendar()
  if not dm.is_dm() then return end
  local days = calendar()
  local bad = false
  for _, day in ipairs(days) do
    if type(day.day) == "number" then local _, _, dd = ymd(day.day); if dd > 28 then bad = true end end
  end
  if not bad or type(days[1].day) ~= "number" then return end
  local first = cal_index(days[1].day)
  local moved = {}
  for k, day in ipairs(days) do if type(day.day) == "number" then moved[day.day] = cal_serial(first + k - 1) end end
  dm.campaign.edit("barrowmaze: the calendar's days in 28-day months", function(x)
    for _, day in ipairs(x.calendar) do if moved[day.day] then day.day = moved[day.day] end end
    for _, log in ipairs({ x.spending_log or {}, x.loot_log or {} }) do
      for _, e in ipairs(log) do if type(e.day) == "number" and moved[e.day] then e.day = moved[e.day] end end
    end
  end)
end

dm.on("map_changed", function()
  keep_scores()
  keep_shop()
  keep_calendar()
  for which, p in pairs(panels) do if p.shown() then DRAW[which]() end end
end)
dm.on("setting_changed", function()
  if panels.guild and panels.guild.shown() then draw_guild() end
end)

open_part = open


-- the campaign's hub: the bank, the logs, and (the DM) the import
import_panel = dm.panel { id = "barrowmaze", title = "barrowmaze", width = 420 }
dm.bar.button { id = "barrowmaze", label = "barrowmaze", tip = "the campaign: sell loot, spending, calendar, loot log, grave, guild hall" .. (dm.is_dm() and ", import" or ""), on_click = function()
  import_panel.toggle(); draw_import()
end }
