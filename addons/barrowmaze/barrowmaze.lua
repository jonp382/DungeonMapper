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
--     reserve (banked gp), present (at the table, for the bank), spent,
--     frivolous, to_group (this session's spending, until the DM banks)
--   player_shares: how many player characters the loot is split against
--     (the workbook's 3); group_pot: the party's pot
--   loot_log = { { date, day, name, weight, cost, who } }: loot sold at banking
--   grave = { { name, level, class, race, days, death_day, cause, method, hp, stats } }
--   calendar = { { day, ended, lodging, characters = { "Ana Day 3" }, followers = { }, notes = { } } }
--     (no player names: only the characters)
--     day: the in-game date as the workbook keeps it, an Excel date number
--     (883 is Sun Jun 1); the latest day is the last one ended
-- a character's things are the inventory addon's (equipped, gear, loot, gp).
local dm = ...
local inv = dm.addon("inventory")
local equip = dm.addon("equipment")

local rules = assert(dm.json.decode(assert(dm.files.bundled("rules.json"))), "rules.json is not json")
inv.register_catalog("barrowmaze", rules.shop)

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
local function bonus(c, to)
  local sum = 0
  for _, s in ipairs(c.skills or {}) do
    if type(s.add) == "number" and type(s.to) == "string" and s.to:lower() == to:lower() then sum = sum + s.add end
  end
  return sum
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

local function stat(c, s) return (c.stats and c.stats[s]) or 10 end

local function numbers(type_id, c)
  local key = inv.key_of_type(type_id)
  local h = inv.holder(key) or { weight = 0, items = {} }
  local n = { level = 0 }
  n.level, n.next_xp = level_of(c)
  n.title = title_of(c, n.level)
  local strm, dexm, conm = mod(stat(c, "str")), mod(stat(c, "dex")), mod(stat(c, "con"))
  -- carrying: (STR + CON mod for a Fighter + 3) x 10; speed by load
  n.weight = h.weight
  n.capacity = (stat(c, "str") + (c.class == "Fighter" and math.max(conm, 0) or 0) + 3) * 10
  local load = n.capacity > 0 and n.weight / n.capacity or 99
  if load < 0.5 then n.speed = 40 elseif load < 0.75 then n.speed = 30 elseif load < 0.875 then n.speed = 20 elseif load < 1 then n.speed = 10 else n.speed = 0 end
  local steps = { [40] = { 0, 0.5 }, [30] = { 0.5, 0.75 }, [20] = { 0.75, 0.875 }, [10] = { 0.875, 1 }, [0] = { 1, nil } }
  n.band = { n.capacity * steps[n.speed][1], steps[n.speed][2] and n.capacity * steps[n.speed][2] or nil }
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
  n.armour = armour
  -- to hit, attacks
  n.melee = strm + bonus(c, "Melee") + bonus(c, "Attack")
  n.ranged = dexm + bonus(c, "Ranged") + bonus(c, "Attack")
  n.attacks = {}
  for _, w in ipairs(equip.weapons(key)) do
    local st = w.stats or {}
    local atk = st.atk or 0
    local melee = (st.range or ""):sub(1, 3) == "Mel"
    local extra = atk + (melee and bonus(c, "MEL DMG") or bonus(c, "RNG DMG"))
    n.attacks[#n.attacks + 1] = { name = w.name, hit = ((st.skill == "STR") and n.melee or n.ranged) + atk,
      damage = (st.damage or "?") .. (extra ~= 0 and signed(extra) or ""), range = st.range, properties = st.properties }
  end
  -- casting: skills "Casting" + the class's casting stat mod; DC = the spell's DC - that
  local cl = CLASSES[c.class]
  n.casting = bonus(c, "Casting") + ((cl and cl.casting) and mod(stat(c, cl.casting)) or 0)
  n.spells = {}
  for i, sp in ipairs(c.spells or {}) do
    local base = (sp.name or ""):match("^(.-) %(") or sp.name or ""
    local dc = DC_OF[base]
    n.spells[#n.spells + 1] = { index = i, name = sp.name, lost = sp.lost == true, dc = dc and (dc - n.casting) or nil }
  end
  n.notes = notes_of(c)
  return n
end

-- ---- characters: reading and changing ----

local function characters() return dm.campaign.data().characters or {} end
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
FIELDS.spent = "number"; FIELDS.frivolous = "number"; FIELDS.to_group = "number"
local DM_ONLY = { follower = true, share = true, reserve = true, present = true }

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

local function apply_set(type_id, field, value, who)
  local kind = FIELDS[field]
  if not kind then return false, "it can not change that" end
  if type(value) ~= kind then return false, field .. " must be a " .. kind end
  if field == "skills" then value = clean_list(value, { name = "string", add = "any", to = "string" }) end
  if field == "spells" then value = clean_list(value, { name = "string", lost = "boolean" }) end
  if field == "bio.languages" then
    local l = {}
    for _, x in ipairs(value) do if type(x) == "string" and x ~= "" then l[#l + 1] = x end end
    value = l
  end
  if kind == "number" then
    value = math.floor(value * 100 + 0.5) / 100
    if field ~= "reserve" and field ~= "xp" then value = math.max(0, value) end
    if field == "hp" then value = math.max(0, math.min(value, (character(type_id) or {}).max_hp or value)) end
  end
  local shown = kind == "table" and "" or (" " .. tostring(value))
  local label = field:gsub("^stats%.", ""):gsub("^bio%.", ""):gsub("_", " ")
  dm.campaign.edit((who and (who .. ": ") or "") .. name_of(type_id) .. "'s " .. label .. shown, function(d)
    d.characters = d.characters or {}
    local c = d.characters[type_id] or {}
    d.characters[type_id] = c
    local a, b = field:match("^(%w+)%.(%w+)$")
    if a then c[a] = c[a] or {}; c[a][b] = value else c[field] = value end
  end)
  return true
end

-- the DM's copy changes it; a player's goes to the DM
local function set(type_id, field, value)
  if dm.is_dm() then return apply_set(type_id, field, value) end
  if dm.send("set", { char = type_id, field = field, value = value }) then return true end
  return false, "not joined"
end

local function report(ok, why) if not ok and why then dm.status("barrowmaze: " .. why, "warning") end end

dm.on("player_action", function(player, action, a)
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
    return math.min(c.hp or c.max_hp, c.max_hp), c.max_hp, 0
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
  return { kind = "textbox", label = label, value = value or "", suggestions = opts.suggestions, tip = opts.tip,
    on_change = function(v) report(set(type_id, field, v)) end }
end

local function header(type_id, c, n)
  local line = c.class .. (n.level > 0 and (" " .. n.level) or "") .. (n.title and (" · " .. n.title) or "")
  return { kind = "text", text = name_of(type_id) .. " · " .. line, style = "strong" }
end

local function hp_part(type_id, c)
  return { kind = "row",
    field_box(type_id, "hp (of " .. fmt(c.max_hp or 0) .. ")", c.hp or c.max_hp or 0, "hp", { relative = true, max = c.max_hp or 9999 }),
    field_box(type_id, "max hp", c.max_hp or 0, "max_hp", { min = 0 }) }
end

local function stat_text(label, value, tip) return { kind = "text", text = label .. " " .. value, style = "strong", tip = tip } end

local function left_column(type_id, c, n)
  local items = {
    header(type_id, c, n),
    hp_part(type_id, c),
    { kind = "row",
      field_box(type_id, "xp", c.xp or 0, "xp", { relative = true, tip = n.next_xp and ("level " .. (n.level + 1) .. " at " .. fmt(n.next_xp)) or nil }),
      field_box(type_id, "class", c.class or "", "class", { suggestions = CLASS_NAMES }) },
    { kind = "text", text = n.next_xp and ("next level at " .. fmt(n.next_xp) .. " xp") or (n.level > 0 and "top level" or "no level (no class)"), style = "muted" },
    { kind = "text", text = c.follower and ("follower · share " .. fmt(c.share or 0.5)) or ("in the bank: " .. fmt(c.reserve or 0) .. " gp"), style = "muted" },
    { kind = "section", title = "defense and attacks" },
    { kind = "row", stat_text("AC", n.ac, "worn armour's mods + DEX mod (up to the lowest Dex Cap) + skills to AC"),
      stat_text("melee", signed(n.melee), "STR mod + skills to Melee and Attack"),
      stat_text("ranged", signed(n.ranged), "DEX mod + skills to Ranged and Attack") },
  }
  local list = {}
  for _, a in ipairs(n.attacks) do
    list[#list + 1] = { text = a.name, sub = signed(a.hit) .. " · " .. a.damage .. ((a.range or "") ~= "" and (" · " .. a.range) or "")
      .. ((a.properties or "") ~= "" and (" · " .. a.properties) or "") }
  end
  items[#items + 1] = { kind = "list", items = list, empty = "no weapons (add them to the inventory)" }
  local worn = {}
  for _, a in ipairs(n.armour) do worn[#worn + 1] = a.name end
  items[#items + 1] = { kind = "text", text = #worn > 0 and ("wearing " .. table.concat(worn, ", ")) or "no armour", style = "muted" }
  items[#items + 1] = { kind = "section", title = "attributes", description = "type the score: house rules (rerolls, swaps) are yours" }
  local row1, row2 = { kind = "row" }, { kind = "row" }
  for i, s in ipairs(STATS) do
    local box = field_box(type_id, STAT_LABEL[s] .. " " .. signed(mod(stat(c, s))), stat(c, s), "stats." .. s, { min = 1, max = 30 })
    if i <= 3 then row1[#row1 + 1] = box else row2[#row2 + 1] = box end
  end
  items[#items + 1] = row1
  items[#items + 1] = row2
  items[#items + 1] = { kind = "section", title = "carrying" }
  items[#items + 1] = { kind = "row", stat_text("load", fmt(n.weight) .. " / " .. fmt(n.capacity) .. " lb", "(STR + CON mod for a Fighter + 3) x 10"),
    stat_text("speed", n.speed .. "'") }
  items[#items + 1] = { kind = "text", text = "this speed from " .. fmt(n.band[1]) .. (n.band[2] and (" to under " .. fmt(n.band[2])) or " up") .. " lb", style = "muted" }
  return items
end

-- ---- the calendar's days, and the grave ----

local bury_forms = {}
local bury

local function calendar() return dm.campaign.data().calendar or {} end

-- an in-game date (an Excel date number) as "Sun Jun 1"
local MONTHS = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }
local WEEKDAYS = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" }
local function idiv(a, b) return math.floor(a / b) end
local function date_of(serial)
  if type(serial) ~= "number" then return "?" end
  -- days since 1970-01-01, then the civil date (Howard Hinnant's days_from_civil, backwards)
  local z = serial - 25569 + 719468
  local era = idiv((z >= 0 and z or z - 146096), 146097)
  local doe = z - era * 146097
  local yoe = idiv((doe - idiv(doe, 1460) + idiv(doe, 36524) - idiv(doe, 146096)), 365)
  local doy = doe - (365 * yoe + idiv(yoe, 4) - idiv(yoe, 100))
  local mp = idiv((5 * doy + 2), 153)
  local d = doy - idiv((153 * mp + 2), 5) + 1
  local m = mp < 10 and mp + 3 or mp - 9
  return WEEKDAYS[(serial + 6) % 7 + 1] .. " " .. MONTHS[m] .. " " .. d
end

-- "Jun 1" (any year: the workbook's is 1902) as a date number
local function serial_of(text)
  local mon, d = tostring(text):match("^%s*(%a%a%a)%a*%.?%s+(%d+)%s*$")
  if not mon then return nil end
  local m
  for i, name in ipairs(MONTHS) do if name:lower() == mon:lower() then m = i end end
  if not m then return nil end
  local y = m <= 2 and 1901 or 1902
  local mm = m <= 2 and m + 9 or m - 3
  local era = idiv(y, 400)
  local yoe = y - era * 400
  local doy = idiv((153 * mm + 2), 5) + tonumber(d) - 1
  local doe = yoe * 365 + idiv(yoe, 4) - idiv(yoe, 100) + doy
  return era * 146097 + doe - 719468 + 25569
end

-- the latest day: the last one ended (its index and date number)
local function latest()
  local days, at = calendar(), nil
  for i, day in ipairs(days) do if day.ended then at = i end end
  return at, at and days[at].day or nil
end
local function current_day() local _, day = latest(); return day end

-- the campaign's day count (the grave's "death day": 1 is the first day)
local function day_count(serial)
  local first = calendar()[1]
  return (first and type(first.day) == "number" and type(serial) == "number") and (serial - first.day + 1) or nil
end

-- the most days a character's calendar entries count ("Ana Day 3")
local function days_lived(names)
  local most = 0
  for _, day in ipairs(calendar()) do
    local texts = {}
    for _, v in ipairs(day.characters or {}) do texts[#texts + 1] = v end
    for _, v in ipairs(day.followers or {}) do texts[#texts + 1] = v end
    for _, v in ipairs(texts) do
      local who, n = tostring(v):match("^(.-) Day (%d+)$")
      if who then
        for _, name in ipairs(names) do
          local first = (name or ""):match("^(%S+)")
          if first and who:lower():sub(1, #first) == first:lower() then most = math.max(most, tonumber(n)) end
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

local function right_column(type_id, c, n)
  local can = editable(type_id)
  local items = { { kind = "section", title = "skills and talents", description = "a number adds to: Melee, Ranged, Attack, AC, Casting, MEL DMG, RNG DMG. anything else is a note" } }
  local skills = c.skills or {}
  local function save_skills(list) report(set(type_id, "skills", list)) end
  local list = {}
  for i, s in ipairs(skills) do
    local right = nil
    if can then
      right = { { kind = "button", label = "remove", style = "quiet", on_click = function()
        local l = {}
        for j, x in ipairs(skills) do if j ~= i then l[#l + 1] = x end end
        save_skills(l)
      end } }
    end
    local add = type(s.add) == "number" and signed(s.add) or tostring(s.add or "")
    list[#list + 1] = { text = (s.name ~= "" and s.name or "(no name)"), sub = add .. (s.to ~= "" and (" to " .. s.to) or ""), right = right }
  end
  items[#items + 1] = { kind = "list", items = list, empty = "none" }
  if can then
    items[#items + 1] = { kind = "textbox", placeholder = "add: name, what it adds, to what (Elf Racial, 1, Casting)", value = "",
      on_change = function(v)
        local name, add, to = v:match("^%s*(.-)%s*,%s*(.-)%s*,%s*(.-)%s*$")
        if not name then dm.status("barrowmaze: type a skill as name, add, to (like Skill (1), 1, Casting)", "warning"); return end
        local l = {}
        for _, x in ipairs(skills) do l[#l + 1] = x end
        l[#l + 1] = { name = name, add = tonumber(add) or add, to = to }
        save_skills(l)
      end }
  end
  if #n.notes > 0 then items[#items + 1] = { kind = "text", text = table.concat(n.notes, "\n"), style = "hint" } end

  items[#items + 1] = { kind = "section", title = "spells", description = "casting mod " .. signed(n.casting) .. ". DC = the spell's DC - casting mod" }
  local spells = c.spells or {}
  local slist = {}
  for _, sp in ipairs(n.spells) do
    local right = {}
    if can then
      right[1] = { kind = "toggle", label = "lost", value = sp.lost, tip = "lost for now (failed a roll). nothing resets it", on_change = function(v)
        local l = {}
        for j, x in ipairs(spells) do l[j] = { name = x.name, lost = x.lost } end
        l[sp.index].lost = v
        report(set(type_id, "spells", l))
      end }
      right[2] = { kind = "button", label = "remove", style = "quiet", on_click = function()
        local l = {}
        for j, x in ipairs(spells) do if j ~= sp.index then l[#l + 1] = x end end
        report(set(type_id, "spells", l))
      end }
    end
    slist[#slist + 1] = { text = sp.name, sub = sp.dc and ("DC " .. sp.dc) or "no DC in the spell table", dim = sp.lost, right = right }
  end
  items[#items + 1] = { kind = "list", items = slist, empty = "no spells" }
  if can then
    items[#items + 1] = { kind = "textbox", placeholder = "add a spell", suggestions = SPELL_NAMES, value = "", on_change = function(v)
      v = v:match("^%s*(.-)%s*$")
      if v == "" then return end
      local l = {}
      for _, x in ipairs(spells) do l[#l + 1] = x end
      l[#l + 1] = { name = v, lost = false }
      report(set(type_id, "spells", l))
    end }
  end

  items[#items + 1] = { kind = "section", title = "biography" }
  local bio = c.bio or {}
  local races = {}
  for _, r in ipairs(rules.races) do races[#races + 1] = r.name end
  items[#items + 1] = { kind = "row", field_box(type_id, "race", bio.race, "bio.race", { suggestions = races }),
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
  if dm.is_dm() then
    items[#items + 1] = { kind = "section", title = "for the DM" }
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
  end
  return items
end

-- one sheet window: clicking another character's pawn switches it (user)
local sheet, sheet_type

local function draw_sheet(type_id)
  if not sheet or type_id ~= sheet_type then return end
  local c = character(type_id)
  if not c then sheet.hide(); return end
  local n = numbers(type_id, c)
  sheet.title(name_of(type_id))
  sheet.set {
    { kind = "row",
      { kind = "column", width = 290, table.unpack(left_column(type_id, c, n)) },
      { kind = "column", width = 290, table.unpack(right_column(type_id, c, n)) } },
  }
end

local function open_sheet(type_id)
  sheet = sheet or dm.panel { id = "sheet", title = "character", width = 620 }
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
    return {
      header(p.template, c, n),
      hp_part(p.template, c),
      { kind = "row", stat_text("AC", n.ac), stat_text("melee", signed(n.melee)), stat_text("ranged", signed(n.ranged)) },
      { kind = "row", stat_text("load", fmt(n.weight) .. "/" .. fmt(n.capacity)), stat_text("speed", n.speed .. "'") },
      { kind = "button", label = "open sheet", style = "primary", on_click = function() open_sheet(p.template) end },
    }
  end,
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
    for id, c in pairs(chars) do d.characters[id] = c end
    d.group_pot = (data.bank or {}).group_pot or d.group_pot
    d.found = data.found
    d.loot_log = data.loot_log
    d.grave = data.grave
    d.calendar = data.calendar
  end)
  inv.set_config({ currencies = { "gp" }, coins_per_weight = 100, groups = { "equipped", "gear", "loot" }, equipped = "equipped", unit = "lb" }, "inventory rules for Barrowmaze")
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
    { kind = "button", label = "bank", on_click = function() open_part("bank") end },
    { kind = "button", label = "calendar", on_click = function() open_part("calendar") end },
    { kind = "button", label = "loot log", on_click = function() open_part("log") end },
    { kind = "button", label = "grave", on_click = function() open_part("grave") end } }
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

-- the loot is everyone's loot group. followers take share / (their shares +
-- the player shares) of it each, as XP; the rest is split between the player
-- characters at the table. XP = min(earned + reserve, earned + frivolous)
local function bank_numbers()
  local d = dm.campaign.data()
  local b = { players = d.player_shares or 3, loot = 0, found = {}, pcs = {}, followers = {}, pot = d.group_pot or 0, ids = {} }
  local members = party()
  local shares, present = 0, 0
  for _, m in ipairs(members) do
    b.ids[#b.ids + 1] = m.id
    local h = inv.holder(inv.key_of_type(m.id))
    for _, it in ipairs(h and h.items or {}) do
      if it.group == "loot" then
        b.found[#b.found + 1] = { who = m.name, name = it.name, qty = it.qty, weight = it.qty * it.weight, cost = it.qty * it.cost }
        b.loot = b.loot + it.qty * it.cost
      end
    end
    if m.c.follower then shares = shares + (m.c.share or 0.5)
    elseif m.c.present ~= false then present = present + 1 end
  end
  local whole = shares + b.players
  b.shares = shares
  b.merc_share = whole > 0 and b.loot * shares / whole or 0
  b.revenue = b.loot - b.merc_share
  for _, m in ipairs(members) do
    local c = m.c
    if c.follower then
      b.followers[#b.followers + 1] = { id = m.id, name = m.name, share = c.share or 0.5,
        xp = whole > 0 and round(b.loot * (c.share or 0.5) / whole) or 0 }
    else
      local here = c.present ~= false
      local p = { id = m.id, name = m.name, present = here, reserve = c.reserve or 0,
        spent = c.spent or 0, frivolous = c.frivolous or 0, to_group = c.to_group or 0 }
      p.earned = (here and present > 0) and round(b.revenue / present) or 0
      p.xp = math.min(p.earned + p.reserve, p.earned + p.frivolous)
      p.kept = p.earned - p.spent - p.frivolous - p.to_group
      p.total = p.kept + p.reserve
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
  local taken = inv.take_group(b.ids, "loot", "bank the session: the loot is sold") or {}
  local to_group = 0
  for _, p in ipairs(b.pcs) do to_group = to_group + p.to_group end
  dm.campaign.edit("bank the session (" .. fmt(b.loot) .. " gp of loot)", function(d)
    for _, p in ipairs(b.pcs) do
      local c = d.characters[p.id]
      c.reserve = p.total
      c.xp = (c.xp or 0) + p.xp
      c.spent, c.frivolous, c.to_group = nil, nil, nil
    end
    for _, f in ipairs(b.followers) do
      local c = d.characters[f.id]
      c.xp = (c.xp or 0) + f.xp
    end
    d.group_pot = (d.group_pot or 0) + to_group
    d.loot_log = d.loot_log or {}
    for _, t in ipairs(taken) do
      d.loot_log[#d.loot_log + 1] = { date = today, day = day, name = (t.qty ~= 1 and (fmt(t.qty) .. " x ") or "") .. t.name,
        weight = t.weight, cost = t.cost, who = name_of(t.type_id) }
    end
  end)
  local up = {}
  for _, m in ipairs(party()) do
    if level_of(m.c) > (before[m.id] or 0) then up[#up + 1] = m.name end
  end
  dm.status("banked " .. fmt(b.loot) .. " gp of loot" .. (#up > 0 and (". leveled up: " .. table.concat(up, ", ") .. "!") or ""), "success")
end

local panels = {}

local function draw_bank()
  local p = panels.bank
  if not p then return end
  local b = bank_numbers()
  local is_dm = dm.is_dm()
  local items = { { kind = "section", title = "found loot", description = "everyone's loot: sold when the DM banks" } }
  local found = {}
  for _, f in ipairs(b.found) do
    found[#found + 1] = { text = (f.qty ~= 1 and (fmt(f.qty) .. " x ") or "") .. f.name, sub = f.who .. " · " .. fmt(f.weight) .. " lb · " .. fmt(f.cost) .. " gp" }
  end
  items[#items + 1] = { kind = "list", items = found, empty = "no loot (put found valuables in a character's loot)" }
  items[#items + 1] = { kind = "text", text = "loot worth " .. fmt(b.loot) .. " gp", style = "strong" }

  items[#items + 1] = { kind = "section", title = "shares", description = "each player character's share is 1, each follower's its own" }
  if is_dm then
    items[#items + 1] = { kind = "number", label = "player shares", value = b.players, min = 0, max = 50,
      tip = "how many player characters the loot is split against (3 in the workbook)",
      on_change = function(v) dm.campaign.edit("player shares " .. fmt(v), function(d) d.player_shares = v end) end }
  else
    items[#items + 1] = { kind = "text", text = "player shares " .. fmt(b.players) }
  end
  local fl = {}
  for _, f in ipairs(b.followers) do
    local right = is_dm and { { kind = "number", value = f.share, min = 0, max = 10, tip = "this follower's share",
      on_change = function(v) report(set(f.id, "share", v)) end } } or nil
    fl[#fl + 1] = { text = f.name, sub = "share " .. fmt(f.share) .. " · +" .. fmt(f.xp) .. " xp", right = right }
  end
  items[#items + 1] = { kind = "list", items = fl, empty = "no followers" }
  items[#items + 1] = { kind = "text", text = "followers take " .. fmt(round(b.merc_share)) .. " gp (as XP) · the rest is " .. fmt(round(b.revenue)) .. " gp", style = "muted" }

  items[#items + 1] = { kind = "section", title = "player characters", description = "XP = earned + frivolous spending, at most earned + reserve" }
  for _, pc in ipairs(b.pcs) do
    local can = editable(pc.id)
    local row = { kind = "row" }
    if is_dm then
      row[#row + 1] = { kind = "toggle", label = "here", value = pc.present, tip = "at the table this session: shares the loot",
        on_change = function(v) report(set(pc.id, "present", v)) end }
    end
    for _, f in ipairs({ { "spent", "spent" }, { "frivolous", "frivolous" }, { "to_group", "to group" } }) do
      if can then
        row[#row + 1] = { kind = "number", label = f[2], value = pc[f[1]], min = 0, max = 99999999, relative = true,
          on_change = function(v) report(set(pc.id, f[1], v)) end }
      else
        row[#row + 1] = { kind = "text", text = f[2] .. " " .. fmt(pc[f[1]]) }
      end
    end
    items[#items + 1] = { kind = "text", text = pc.name .. (pc.present and "" or " (away)"), style = "strong" }
    items[#items + 1] = row
    items[#items + 1] = { kind = "text", text = "earns " .. fmt(pc.earned) .. " · bank " .. fmt(pc.reserve) .. " · +" .. fmt(pc.xp) .. " xp · keeps "
      .. fmt(pc.kept) .. " · bank after " .. fmt(pc.total), style = pc.total < 0 and "warning" or "muted" }
  end

  items[#items + 1] = { kind = "section", title = "group pot" }
  if is_dm then
    items[#items + 1] = { kind = "number", label = "gp", value = b.pot, min = 0, max = 99999999, relative = true,
      on_change = function(v) dm.campaign.edit("group pot " .. fmt(v), function(d) d.group_pot = v end) end }
    items[#items + 1] = { kind = "divider" }
    items[#items + 1] = { kind = "button", label = "bank the session", style = "primary", on_click = bank }
    items[#items + 1] = { kind = "text", text = "XP and banks change, spending clears, to group goes in the pot, the loot is sold into the loot log. undo takes it back (two steps)", style = "hint" }
  else
    items[#items + 1] = { kind = "text", text = fmt(b.pot) .. " gp" }
  end
  p.set(items)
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
        .. (g.death_day and (" · day " .. g.death_day .. ((calendar()[1] and type(calendar()[1].day) == "number") and (", " .. date_of(calendar()[1].day + g.death_day - 1)) or "")) or "") .. ((g.days or 0) > 0 and (" · lived " .. g.days .. (g.days == 1 and " day" or " days")) or ""),
      right = dm.is_dm() and { { kind = "button", label = "remove", style = "quiet", on_click = function()
        dm.campaign.edit("grave: remove " .. (g.name or "?"), function(d) table.remove(d.grave, i) end)
      end } } or nil }
  end
  p.set { { kind = "text", text = #grave .. (#grave == 1 and " grave" or " graves"), style = "strong" },
    { kind = "list", items = list, empty = "nobody yet" },
    { kind = "text", text = "the DM sends a character here from its sheet", style = "hint" } }
end

-- "Ana Day 3" goes on to Day 4; "Bo Died" does not go on
local function next_entry(s)
  local who, n = tostring(s):match("^(.-) Day (%d+)$")
  if who then return who .. " Day " .. (tonumber(n) + 1) end
  if tostring(s):match("[Dd]ied$") then return nil end
  return s
end

local cal_pick, cal_all = nil, false
local cal_start = ""

-- the DM ends the day being played (the one after the latest): it is made,
-- if it is not there yet, with everyone's entries one day on
local function end_day()
  local days = calendar()
  local at = latest() or 0
  local prev = days[at]
  local nxt = days[at + 1]
  local made = not nxt
  if made then
    if not prev then return end
    nxt = { day = prev.day + 1, lodging = prev.lodging or "", characters = {}, followers = {}, notes = {} }
  end
  -- carried over where the day has none of its own
  local chars, followers = nil, nil
  if prev and #(nxt.characters or {}) == 0 then
    chars = {}
    for _, v in ipairs(prev.characters or {}) do chars[#chars + 1] = next_entry(v) end
  end
  if prev and #(nxt.followers or {}) == 0 then
    followers = {}
    for _, v in ipairs(prev.followers or {}) do followers[#followers + 1] = next_entry(v) end
  end
  dm.campaign.edit(date_of(nxt.day) .. " ends", function(d)
    d.calendar = d.calendar or {}
    if made then d.calendar[#d.calendar + 1] = nxt end
    local day = d.calendar[at + 1]
    if chars then day.characters = chars end
    if followers then day.followers = followers end
    if (day.lodging or "") == "" and prev then day.lodging = prev.lodging end
    day.ended = true
  end)
  cal_pick = nil
end

local function draw_calendar()
  local p = panels.calendar
  if not p then return end
  local days = calendar()
  local is_dm = dm.is_dm()
  local at = latest()
  if not cal_pick or not days[cal_pick] then cal_pick = at and math.min(at + 1, #days) or #days end
  local items = {}
  if #days == 0 then
    if is_dm then
      items[#items + 1] = { kind = "row",
        { kind = "textbox", label = "the first day", placeholder = "Jun 1", value = cal_start, on_change = function(v) cal_start = v end },
        { kind = "button", label = "start the calendar", style = "primary", on_click = function()
          local serial = serial_of(cal_start)
          if not serial then dm.status("barrowmaze: type the first day as a month and a day, like Jun 1", "warning"); return end
          dm.campaign.edit("the calendar starts " .. date_of(serial), function(d)
            d.calendar = { { day = serial, ended = false, lodging = "", characters = {}, followers = {}, notes = {} } }
          end)
        end } }
    else
      items[#items + 1] = { kind = "text", text = "no days yet", style = "muted" }
    end
    p.set(items)
    return
  end
  items[#items + 1] = { kind = "text", text = at and ("latest day: " .. date_of(days[at].day) .. " (day " .. day_count(days[at].day) .. ")") or "no day has ended yet", style = "strong" }
  if is_dm then
    local playing = days[(at or 0) + 1]
    local label = playing and date_of(playing.day) or (days[at] and date_of(days[at].day + 1))
    items[#items + 1] = { kind = "button", label = "end " .. label, style = "primary",
      tip = "the day being played ends: everyone's day count goes on one (Ana Day 3 is Day 4)", on_click = end_day }
  end
  local list = {}
  local first = cal_all and 1 or math.max(1, #days - 13)
  for i = #days, first, -1 do
    local day = days[i]
    local notes = day.notes or {}
    local state = day.ended and "" or ((i == (at or 0) + 1) and " · now" or " · ahead")
    list[#list + 1] = { text = date_of(day.day) .. " · day " .. tostring(day_count(day.day)) .. state,
      sub = (#notes > 0 and notes[1] or "") .. (#notes > 1 and (" (+" .. (#notes - 1) .. ")") or ""), active = i == cal_pick,
      dim = not day.ended and i ~= (at or 0) + 1, on_click = function() cal_pick = i; draw_calendar() end }
  end
  items[#items + 1] = { kind = "list", items = list, empty = "no days yet" }
  if first > 1 then items[#items + 1] = { kind = "button", label = "show all " .. #days .. " days", style = "quiet", on_click = function() cal_all = true; draw_calendar() end } end

  local day = days[cal_pick]
  if day then
    local idx = cal_pick
    local function edit_day(step, fn)
      dm.campaign.edit(date_of(day.day) .. ": " .. step, function(d) fn(d.calendar[idx]) end)
    end
    items[#items + 1] = { kind = "section", title = date_of(day.day), description = "day " .. tostring(day_count(day.day)) .. (day.ended and ", ended" or "") }
    if is_dm then
      items[#items + 1] = { kind = "row",
        { kind = "textbox", label = "lodging", value = day.lodging or "", on_change = function(v) edit_day("lodging " .. v, function(x) x.lodging = v end) end },
        { kind = "toggle", label = "day ended", value = day.ended == true, on_change = function(v) edit_day(v and "ended" or "not ended", function(x) x.ended = v end) end } }
    elseif (day.lodging or "") ~= "" then
      items[#items + 1] = { kind = "text", text = "lodging " .. day.lodging, style = "muted" }
    end
    local function list_box(label, field, tip)
      if is_dm then
        items[#items + 1] = { kind = "textbox", label = label, value = table.concat(day[field] or {}, ", "), tip = tip, on_change = function(v)
          local l = {}
          for part in v:gmatch("[^,]+") do part = part:match("^%s*(.-)%s*$"); if part ~= "" then l[#l + 1] = part end end
          edit_day(label, function(x) x[field] = l end)
        end }
      elseif #(day[field] or {}) > 0 then
        items[#items + 1] = { kind = "text", text = label .. ": " .. table.concat(day[field], ", ") }
      end
    end
    list_box("characters", "characters", "Ana Day 3, Bo Died (comma between them)")
    list_box("followers", "followers", "Cy Day 2 (comma between them)")
    local notes = {}
    for j, n in ipairs(day.notes or {}) do
      notes[#notes + 1] = { text = n, right = is_dm and { { kind = "button", label = "remove", style = "quiet", on_click = function()
        edit_day("remove a note", function(x) table.remove(x.notes, j) end) end } } or nil }
    end
    items[#items + 1] = { kind = "list", items = notes, empty = "no notes" }
    if is_dm then
      items[#items + 1] = { kind = "textbox", placeholder = "add a note", value = "", on_change = function(v)
        v = v:match("^%s*(.-)%s*$")
        if v ~= "" then edit_day("note", function(x) x.notes = x.notes or {}; x.notes[#x.notes + 1] = v end) end
      end }
    end
  end
  p.set(items)
end


local DRAW = { bank = draw_bank, log = draw_log, grave = draw_grave, calendar = draw_calendar }
local TITLES = { bank = { "bank", 560 }, log = { "loot log", 440 }, grave = { "grave", 440 }, calendar = { "calendar", 460 } }
local function open(which)
  if not panels[which] then panels[which] = dm.panel { id = which, title = TITLES[which][1], width = TITLES[which][2] } end
  DRAW[which]()
  panels[which].show()
end

dm.on("map_changed", function()
  for which, p in pairs(panels) do if p.shown() then DRAW[which]() end end
end)

open_part = open

-- the campaign's hub: the bank, the logs, and (the DM) the import
import_panel = dm.panel { id = "barrowmaze", title = "barrowmaze", width = 420 }
dm.bar.button { id = "barrowmaze", label = "barrowmaze", tip = "the campaign: bank, calendar, loot log, grave" .. (dm.is_dm() and ", import" or ""), on_click = function()
  import_panel.toggle(); draw_import()
end }
