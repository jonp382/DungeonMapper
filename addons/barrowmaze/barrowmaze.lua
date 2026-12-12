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
--   characters[type id] = { class, xp, hp, max_hp, follower, share, player,
--     stats = { str, dex, con, int, wis, cha }, skills = { { name, add, to } },
--     spells = { { name, lost } }, bio = { race, alignment, deity, age, height,
--     background, occupation, languages = { } }, note }
--     (every type is Player here: followers too, so the players see them)
--   bank, found, loot_log, grave, calendar: the rest of the workbook (kept
--     from the import for the banking, grave and calendar parts to come)
-- a character's things are the inventory addon's (gear, kept loot, gp).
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
  hp = "number", max_hp = "number", xp = "number", class = "string", note = "string", player = "string",
  follower = "boolean", share = "number",
  ["stats.str"] = "number", ["stats.dex"] = "number", ["stats.con"] = "number",
  ["stats.int"] = "number", ["stats.wis"] = "number", ["stats.cha"] = "number",
  ["bio.race"] = "string", ["bio.alignment"] = "string", ["bio.deity"] = "string", ["bio.age"] = "string",
  ["bio.height"] = "string", ["bio.background"] = "string", ["bio.occupation"] = "string", ["bio.languages"] = "table",
  skills = "table", spells = "table",
}
local DM_ONLY = { follower = true, share = true }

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
  dm.campaign.edit("import the Barrowmaze workbook", function(d)
    d.characters = d.characters or {}
    for id, c in pairs(chars) do d.characters[id] = c end
    d.bank = data.bank
    d.found = data.found
    d.loot_log = data.loot_log
    d.grave = data.grave
    d.calendar = data.calendar
  end)
  inv.set_config({ currencies = { "gp" }, coins_per_weight = 100, groups = { "equipped", "gear", "loot" }, equipped = "equipped", unit = "lb" }, "inventory rules for Barrowmaze")
  inv.import(holders, "import the Barrowmaze inventories")
  local n = 0
  for _ in pairs(chars) do n = n + 1 end
  dm.status("imported " .. n .. " characters, the loot log, grave and calendar", "success")
  pending = nil
end

local function draw_import()
  if not import_panel then return end
  local items = {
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

if dm.is_dm() then
  import_panel = dm.panel { id = "barrowmaze", title = "barrowmaze", width = 420 }
  dm.bar.button { id = "barrowmaze", label = "barrowmaze", tip = "the campaign: import the workbook", on_click = function()
    import_panel.toggle(); draw_import()
  end }
end
