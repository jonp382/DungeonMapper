-- pathfinder 2e characters (agent/barrowmaze.md "Direction").
--
-- Pathbuilder 2e (pathbuilder2e.com) is where characters are built: it knows
-- the rules, this addon does not try to. Export a character there (menu >
-- export > export json), then import the file here from the pawn's menu.
-- the pawn's type gets the character, on every map.
--
-- the "build" (stats, proficiencies, gear) is replaced on each import. the
-- "play" part (hp, temp hp, focus points used) is what happens at the table;
-- it is kept when the character is imported again.
--
-- campaign data (this addon's part of the campaign):
--   characters[pawn type id] = { build = {...}, play = { hp, temp, focus_used } }
-- players see the characters of Player pawns only (the app sees to that) and
-- change their play numbers through the DM's copy, so the DM can undo it.
local dm = ...

-- ---- the rules that turn Pathbuilder's numbers into a sheet ----

local function mod(score) return math.floor(((score or 10) - 10) / 2) end
local function signed(n) return (n >= 0 and "+" or "") .. n end

-- a proficiency (0 untrained, 2 trained, 4 expert, 6 master, 8 legendary)
-- plus the level once trained
local function prof(b, rank) return (rank or 0) + ((rank or 0) > 0 and (b.level or 1) or 0) end
local function check(b, ability, rank) return mod(b.abilities[ability]) + prof(b, rank) end

local RANKS = { [0] = "U", [2] = "T", [4] = "E", [6] = "M", [8] = "L" }

local SKILLS = {
  { "acrobatics", "dex" }, { "arcana", "int" }, { "athletics", "str" }, { "crafting", "int" },
  { "deception", "cha" }, { "diplomacy", "cha" }, { "intimidation", "cha" }, { "medicine", "wis" },
  { "nature", "wis" }, { "occultism", "int" }, { "performance", "cha" }, { "religion", "wis" },
  { "society", "int" }, { "stealth", "dex" }, { "survival", "wis" }, { "thievery", "dex" },
}

local function max_hp(b)
  local a = b.attributes or {}
  return (a.ancestryhp or 0) + (a.bonushp or 0)
    + ((a.classhp or 0) + mod(b.abilities.con) + (a.bonushpPerLevel or 0)) * (b.level or 1)
end

local function focus_max(b) return b.focusPoints or 0 end

-- what we keep of a Pathbuilder export: smaller to save and to send
local function slim(build)
  local b = {
    name = build.name, class = build.class, level = build.level or 1, ancestry = build.ancestry,
    heritage = build.heritage, background = build.background, keyability = build.keyability,
    abilities = {}, attributes = build.attributes or {}, proficiencies = build.proficiencies or {},
    focusPoints = build.focusPoints or 0, acTotal = build.acTotal, money = build.money,
    weapons = {}, lores = {}, feats = {}, focus = {}, casters = {}, languages = {},
  }
  for _, k in ipairs({ "str", "dex", "con", "int", "wis", "cha" }) do b.abilities[k] = (build.abilities or {})[k] or 10 end
  for _, w in ipairs(build.weapons or {}) do
    b.weapons[#b.weapons + 1] = { name = w.display or w.name, attack = w.attack, die = w.die, bonus = w.damageBonus,
      type = w.damageType, striking = w.str or "" }
  end
  for _, l in ipairs(build.lores or {}) do b.lores[#b.lores + 1] = { l[1], l[2] } end
  for _, f in ipairs(build.feats or {}) do b.feats[#b.feats + 1] = f[1] end
  for _, l in ipairs(build.languages or {}) do if l ~= "None selected" then b.languages[#b.languages + 1] = l end end
  for tradition, by in pairs(build.focus or {}) do
    for ability, f in pairs(by) do
      b.focus[#b.focus + 1] = { tradition = tradition, ability = ability, prof = f.proficiency or 0,
        spells = f.focusSpells or {}, cantrips = f.focusCantrips or {} }
    end
  end
  for _, c in ipairs(build.spellCasters or {}) do
    local spells = {}
    for _, lvl in ipairs(c.spells or {}) do
      if #(lvl.list or {}) > 0 then spells[#spells + 1] = { level = lvl.spellLevel, list = lvl.list } end
    end
    b.casters[#b.casters + 1] = { name = c.name, tradition = c.magicTradition, kind = c.spellcastingType,
      ability = c.ability, prof = c.proficiency or 0, per_day = c.perDay or {}, spells = spells }
  end
  return b
end

-- a stored build, whoever made it: the shapes the sheet relies on (a
-- player's copy sends one, so the DM's copy never trusts it as is)
local function clean(b)
  local function str(v, d) return type(v) == "string" and v or d end
  local function num(v, d) return type(v) == "number" and v or d end
  local function list(v) return type(v) == "table" and v or {} end
  local c = {
    name = str(b.name, "character"), class = str(b.class, ""), level = math.max(1, math.min(num(b.level, 1), 30)),
    ancestry = str(b.ancestry, ""), heritage = str(b.heritage, nil), background = str(b.background, nil),
    keyability = ({ str = 1, dex = 1, con = 1, int = 1, wis = 1, cha = 1 })[b.keyability] and b.keyability or "str",
    abilities = {}, attributes = {}, proficiencies = {}, focusPoints = num(b.focusPoints, 0),
    acTotal = type(b.acTotal) == "table" and { acTotal = num(b.acTotal.acTotal, nil) } or nil,
    money = type(b.money) == "table" and { pp = num(b.money.pp, 0), gp = num(b.money.gp, 0), sp = num(b.money.sp, 0), cp = num(b.money.cp, 0) } or nil,
    weapons = {}, lores = {}, feats = {}, focus = {}, casters = {}, languages = {},
  }
  for _, k in ipairs({ "str", "dex", "con", "int", "wis", "cha" }) do c.abilities[k] = num(list(b.abilities)[k], 10) end
  for k, v in pairs(list(b.attributes)) do if type(k) == "string" and type(v) == "number" then c.attributes[k] = v end end
  for k, v in pairs(list(b.proficiencies)) do if type(k) == "string" and type(v) == "number" then c.proficiencies[k] = v end end
  for _, w in ipairs(list(b.weapons)) do
    if type(w) == "table" then
      c.weapons[#c.weapons + 1] = { name = str(w.name, "weapon"), attack = num(w.attack, 0), die = str(w.die, "d4"),
        bonus = num(w.bonus, 0), type = str(w.type, ""), striking = str(w.striking, "") }
    end
  end
  for _, l in ipairs(list(b.lores)) do if type(l) == "table" and type(l[1]) == "string" then c.lores[#c.lores + 1] = { l[1], num(l[2], 0) } end end
  for _, f in ipairs(list(b.feats)) do if type(f) == "string" then c.feats[#c.feats + 1] = f end end
  for _, l in ipairs(list(b.languages)) do if type(l) == "string" then c.languages[#c.languages + 1] = l end end
  local function names(v) local r = {} for _, x in ipairs(list(v)) do if type(x) == "string" then r[#r + 1] = x end end return r end
  for _, f in ipairs(list(b.focus)) do
    if type(f) == "table" and c.abilities[f.ability] then
      c.focus[#c.focus + 1] = { tradition = str(f.tradition, ""), ability = f.ability, prof = num(f.prof, 0), spells = names(f.spells), cantrips = names(f.cantrips) }
    end
  end
  for _, k in ipairs(list(b.casters)) do
    if type(k) == "table" and c.abilities[k.ability] then
      local spells = {}
      for _, lvl in ipairs(list(k.spells)) do
        if type(lvl) == "table" then spells[#spells + 1] = { level = num(lvl.level, 0), list = names(lvl.list) } end
      end
      c.casters[#c.casters + 1] = { name = str(k.name, "caster"), tradition = str(k.tradition, ""), kind = str(k.kind, ""),
        ability = k.ability, prof = num(k.prof, 0), per_day = {}, spells = spells }
    end
  end
  return c
end

-- ---- campaign data ----

local function character(type_id)
  local c = dm.campaign.data().characters
  return c and c[type_id]
end

local function side_of(type_id)
  for _, t in ipairs(dm.campaign.pawn_types()) do if t.id == type_id then return t.side, t.name end end
end

-- the DM keeps an imported build, or a player's sent one
local function store_build(type_id, build, who)
  build = clean(build)
  local name = build.name or "character"
  dm.campaign.edit((who and (who .. " imports ") or "import ") .. name, function(d)
    d.characters = d.characters or {}
    local old = d.characters[type_id] or {}
    local play = old.play or {}
    if play.hp == nil then play.hp = max_hp(build) end
    d.characters[type_id] = { build = build, play = play }
  end)
end

local PLAY = { hp = true, temp = true, focus_used = true }

local function set_play(type_id, field, value, who)
  local c = character(type_id)
  if not c then return end
  local b = c.build
  if field == "hp" then value = math.max(0, math.min(value, max_hp(b)))
  elseif field == "temp" then value = math.max(0, math.min(value, 999))
  elseif field == "focus_used" then value = math.max(0, math.min(value, focus_max(b))) end
  local labels = { hp = "hp", temp = "temp hp", focus_used = "focus points used" }
  dm.campaign.edit((who and (who .. ": ") or "") .. b.name .. "'s " .. labels[field] .. " " .. value, function(d)
    d.characters[type_id].play = d.characters[type_id].play or {}
    d.characters[type_id].play[field] = value
  end)
end

-- a player imports or changes their character: only Player pawns
dm.on("player_action", function(player, action, data)
  if type(data.char) ~= "string" then return false, "which character?" end
  local side = side_of(data.char)
  if side ~= "Player" then return false, "that is not a player's pawn" end
  if action == "import" then
    if type(data.build) ~= "table" or type(data.build.abilities) ~= "table" then return false, "that is not a character" end
    store_build(data.char, data.build, player)
    return true
  elseif action == "play" then
    if not PLAY[data.field] or type(data.value) ~= "number" then return false, "it can not change that" end
    if not character(data.char) then return false, "that pawn has no character yet" end
    set_play(data.char, data.field, math.floor(data.value), player)
    return true
  end
  return false, "it has no action " .. action
end)

-- ---- importing ----

local function import(type_id)
  dm.files.open_text {
    title = "a Pathbuilder export (.json)",
    extensions = { "json", "txt" },
    on_open = function(text, file)
      local j, why = dm.json.decode(text)
      local build = type(j) == "table" and (j.build or (j.abilities and j))
      if not build or type(build.abilities) ~= "table" then
        dm.status(file .. " is not a Pathbuilder character" .. (why and (": " .. why) or ""), "warning")
        return
      end
      build = slim(build)
      if dm.is_dm() then
        store_build(type_id, build)
        dm.status("imported " .. build.name)
      elseif dm.send("import", { char = type_id, build = build }) then
        dm.status("sent " .. build.name .. " to the DM")
      else
        dm.status("could not send it (too big? the DM can import it)", "warning")
      end
    end,
  }
end

-- ---- the sheet: a summary in the pawn's menu, the whole sheet in a panel ----

local function change(type_id, field)
  return function(v)
    if dm.is_dm() then set_play(type_id, field, v)
    else dm.send("play", { char = type_id, field = field, value = v }) end
  end
end

-- the DM, or a player looking at a Player's character, may change it
local function editable(type_id)
  return dm.is_dm() or side_of(type_id) == "Player"
end

local function stat(label, value, tip) return { kind = "text", text = label .. " " .. value, style = "strong", tip = tip } end

local function title_of(b) return b.name .. " · " .. (b.ancestry or "") .. " " .. (b.class or "") .. " " .. b.level end

local function hp_part(type_id, b, play)
  local maxhp = max_hp(b)
  local items = {
    { kind = "section", title = "hit points", description = "max " .. maxhp },
    { kind = "row",
      { kind = "number", label = "hp", value = play.hp or maxhp, min = 0, max = maxhp, relative = true, on_change = change(type_id, "hp") },
      { kind = "number", label = "temp", value = play.temp or 0, min = 0, max = 999, relative = true, on_change = change(type_id, "temp") },
    },
  }
  if focus_max(b) > 0 then
    items[#items + 1] = { kind = "number", label = "focus used (of " .. focus_max(b) .. ")", value = play.focus_used or 0,
      min = 0, max = focus_max(b), on_change = change(type_id, "focus_used") }
  end
  return items
end

local function defense_part(b)
  local p, a = b.proficiencies, b.attributes or {}
  return {
    { kind = "section", title = "defenses" },
    { kind = "row",
      stat("AC", b.acTotal and b.acTotal.acTotal or "?", "from Pathbuilder, armor and shield included"),
      stat("speed", ((a.speed or 25) + (a.speedBonus or 0)) .. " ft"),
    },
    { kind = "row",
      stat("fort", signed(check(b, "con", p.fortitude))),
      stat("ref", signed(check(b, "dex", p.reflex))),
      stat("will", signed(check(b, "wis", p.will))),
    },
    { kind = "row",
      stat("perception", signed(check(b, "wis", p.perception))),
      stat("class DC", 10 + check(b, b.keyability or "str", p.classDC)),
    },
  }
end

local function attribute_part(b)
  local abil = {}
  for _, k in ipairs({ "str", "dex", "con", "int", "wis", "cha" }) do
    abil[#abil + 1] = { kind = "text", text = k:upper() .. " " .. signed(mod(b.abilities[k])), tip = "score " .. b.abilities[k] }
  end
  return {
    { kind = "section", title = "attributes" },
    { kind = "row", abil[1], abil[2], abil[3], abil[4], abil[5], abil[6] },
  }
end

local function strike_part(b)
  if #b.weapons == 0 then return {} end
  local list = {}
  for _, w in ipairs(b.weapons) do
    local dice = ({ striking = 2, greaterStriking = 3, majorStriking = 4 })[w.striking] or 1
    list[#list + 1] = { text = w.name, sub = signed(w.attack or 0) .. " · " .. dice .. (w.die or "d4")
      .. ((w.bonus or 0) ~= 0 and signed(w.bonus) or "") .. " " .. (w.type or "") }
  end
  return { { kind = "section", title = "strikes" }, { kind = "list", items = list } }
end

local function spell_part(b)
  local casting = {}
  for _, f in ipairs(b.focus) do
    local m = mod(b.abilities[f.ability])
    casting[#casting + 1] = { text = f.tradition .. " focus", sub = "DC " .. (10 + m + prof(b, f.prof)) .. " · attack " .. signed(m + prof(b, f.prof)) }
    for _, sp in ipairs(f.spells) do casting[#casting + 1] = { text = sp, dim = true } end
  end
  for _, c in ipairs(b.casters) do
    local m = mod(b.abilities[c.ability])
    casting[#casting + 1] = { text = c.name .. " (" .. (c.kind or "") .. ")", sub = "DC " .. (10 + m + prof(b, c.prof)) .. " · attack " .. signed(m + prof(b, c.prof)) }
    for _, lvl in ipairs(c.spells) do
      casting[#casting + 1] = { text = (lvl.level == 0 and "cantrips" or ("level " .. lvl.level)) .. ": " .. table.concat(lvl.list, ", "), dim = true }
    end
  end
  if #casting == 0 then return {} end
  return { { kind = "section", title = "spells" }, { kind = "list", items = casting } }
end

local function skill_part(b)
  local p = b.proficiencies
  local skills = {}
  for _, sk in ipairs(SKILLS) do
    local rank = p[sk[1]] or 0
    skills[#skills + 1] = { text = sk[1], sub = signed(check(b, sk[2], rank)) .. " " .. (RANKS[rank] or ""), dim = rank == 0 }
  end
  for _, l in ipairs(b.lores) do
    skills[#skills + 1] = { text = l[1] .. " lore", sub = signed(check(b, "int", l[2])) .. " " .. (RANKS[l[2]] or ""), dim = (l[2] or 0) == 0 }
  end
  table.sort(skills, function(x, y)
    if (x.dim == true) ~= (y.dim == true) then return not x.dim end
    return x.text < y.text
  end)
  return { { kind = "section", title = "skills" }, { kind = "list", items = skills } }
end

local function extra_part(b)
  local items = {}
  if #b.feats > 0 then
    items[#items + 1] = { kind = "section", title = "feats" }
    items[#items + 1] = { kind = "text", text = table.concat(b.feats, ", "), style = "muted" }
  end
  if #b.languages > 0 then items[#items + 1] = { kind = "text", text = "languages: " .. table.concat(b.languages, ", "), style = "muted" } end
  if b.money then
    items[#items + 1] = { kind = "text", text = string.format("%d pp %d gp %d sp %d cp", b.money.pp or 0, b.money.gp or 0, b.money.sp or 0, b.money.cp or 0),
      style = "muted", tip = "as of the last import" }
  end
  return items
end

local function append(into, from) for _, x in ipairs(from) do into[#into + 1] = x end return into end

-- the open sheets, by pawn type id
local sheets = {}

local function sheet_content(type_id)
  local c = character(type_id)
  if not c then return nil end
  local b, play = c.build, c.play or {}
  local left = { kind = "column", width = 260 }
  append(left, hp_part(type_id, b, play))
  append(left, defense_part(b))
  append(left, attribute_part(b))
  append(left, strike_part(b))
  local right = { kind = "column", width = 260 }
  append(right, skill_part(b))
  append(right, spell_part(b))
  append(right, extra_part(b))
  local content = {
    { kind = "text", text = title_of(b), style = "strong" },
  }
  if b.heritage or b.background then content[#content + 1] = { kind = "text", text = (b.heritage or "") .. " · " .. (b.background or ""), style = "muted" } end
  content[#content + 1] = { kind = "row", left, right }
  if editable(type_id) then
    content[#content + 1] = { kind = "row",
      { kind = "button", label = "import again", tip = "after a level up in Pathbuilder: the build is replaced, hp and the rest kept", on_click = function() import(type_id) end },
      dm.is_dm() and { kind = "button", label = "forget", style = "danger", on_click = function()
        dm.campaign.edit("forget " .. b.name, function(d) d.characters[type_id] = nil end)
      end } or nil,
    }
  end
  return content, b.name
end

local function draw_sheet(type_id)
  local panel = sheets[type_id]
  if not panel then return end
  local content, name = sheet_content(type_id)
  if not content then
    panel.remove()
    sheets[type_id] = nil
    return
  end
  panel.title(name)
  panel.set(content)
end

local function open_sheet(type_id)
  if not sheets[type_id] then
    sheets[type_id] = dm.panel { id = "sheet-" .. type_id, title = "character", width = 580 }
  end
  draw_sheet(type_id)
  sheets[type_id].show()
end

dm.on("map_changed", function()
  for type_id in pairs(sheets) do
    if sheets[type_id].shown() then draw_sheet(type_id) end
  end
end)

-- the pawn menu: the numbers needed at a glance, the rest one click away
local function summary(pawn)
  local c = character(pawn.template)
  if not c then
    if not editable(pawn.template) then return { { kind = "text", text = "no character", style = "muted" } } end
    return {
      { kind = "text", text = "no character yet. build it in Pathbuilder 2e, export it as json, then import it here.", style = "hint" },
      { kind = "button", label = "import from Pathbuilder", style = "primary", on_click = function() import(pawn.template) end },
    }
  end
  local b, play = c.build, c.play or {}
  local p = b.proficiencies
  local items = { { kind = "text", text = title_of(b), style = "strong" } }
  append(items, hp_part(pawn.template, b, play))
  append(items, {
    { kind = "row",
      stat("AC", b.acTotal and b.acTotal.acTotal or "?"),
      stat("perc", signed(check(b, "wis", p.perception))),
    },
    { kind = "row",
      stat("fort", signed(check(b, "con", p.fortitude))),
      stat("ref", signed(check(b, "dex", p.reflex))),
      stat("will", signed(check(b, "wis", p.will))),
    },
    { kind = "button", label = "open sheet", style = "primary", tip = "the whole sheet in a panel you can keep open", on_click = function() open_sheet(pawn.template) end },
  })
  return items
end

dm.pawn_menu.section { title = "character", build = summary }

-- other addons (the combat addon's health): a character's hp, and changing it
-- (a player's change goes through the DM, like the sheet's)
dm.provide {
  -- hp, max, temp of the pawn type's character; nil when it has none
  hp = function(type_id)
    local c = character(type_id)
    if not c then return nil end
    local play = c.play or {}
    local maxhp = max_hp(c.build)
    return math.min(play.hp or maxhp, maxhp), maxhp, play.temp or 0
  end,
  -- false when it has no character or this app may not change it
  set_hp = function(type_id, value)
    if type(value) ~= "number" or not character(type_id) or not editable(type_id) then return false end
    change(type_id, "hp")(math.floor(value))
    return true
  end,
}
