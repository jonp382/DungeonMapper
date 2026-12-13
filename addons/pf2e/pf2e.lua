-- pathfinder 2e characters: a reference sheet for any Pathfinder 2e game.
--
-- Pathbuilder 2e (pathbuilder2e.com) is where characters are built, their
-- gear kept and their levels taken: it knows the rules, this addon does not
-- try to. Export a character there (menu > export > export json), then
-- import the file here from the pawn's menu. the pawn's type gets the
-- character, on every map.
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

local ABILITIES = { "str", "dex", "con", "int", "wis", "cha" }

-- ---- the rules that turn Pathbuilder's numbers into a sheet ----

local function mod(score) return math.floor(((score or 10) - 10) / 2) end
local function signed(n) return (n >= 0 and "+" or "") .. n end

-- a proficiency (0 untrained, 2 trained, 4 expert, 6 master, 8 legendary)
-- plus the level once trained
local function prof(b, rank) return (rank or 0) + ((rank or 0) > 0 and (b.level or 1) or 0) end
local function check(b, ability, rank) return mod(b.abilities[ability]) + prof(b, rank) end

local RANKS = { [0] = "U", [2] = "T", [4] = "E", [6] = "M", [8] = "L" }
local RANK_NAMES = { [0] = "untrained", [2] = "trained", [4] = "expert", [6] = "master", [8] = "legendary" }

local SKILLS = {
  { "acrobatics", "dex" }, { "arcana", "int" }, { "athletics", "str" }, { "crafting", "int" },
  { "deception", "cha" }, { "diplomacy", "cha" }, { "intimidation", "cha" }, { "medicine", "wis" },
  { "nature", "wis" }, { "occultism", "int" }, { "performance", "cha" }, { "religion", "wis" },
  { "society", "int" }, { "stealth", "dex" }, { "survival", "wis" }, { "thievery", "dex" },
}

local SAVES = { fort = { "fortitude", "con", "fortitude" }, ref = { "reflex", "dex", "reflex" }, will = { "will", "wis", "will" } }

local function max_hp(b)
  local a = b.attributes or {}
  return (a.ancestryhp or 0) + (a.bonushp or 0)
    + ((a.classhp or 0) + mod(b.abilities.con) + (a.bonushpPerLevel or 0)) * (b.level or 1)
end

local function focus_max(b) return b.focusPoints or 0 end

local function speed(b) local a = b.attributes or {} return (a.speed or 25) + (a.speedBonus or 0) end

local function ac(b) return b.acTotal and b.acTotal.acTotal end

-- a strike's damage: dice (more with striking runes), the bonus, extra dice
local function damage(w)
  local dice = ({ striking = 2, greaterStriking = 3, majorStriking = 4 })[w.striking] or 1
  local s = dice .. (w.die or "d4") .. ((w.bonus or 0) ~= 0 and signed(w.bonus) or "") .. ((w.type or "") ~= "" and (" " .. w.type) or "")
  if #(w.extra or {}) > 0 then s = s .. " + " .. table.concat(w.extra, " + ") end
  return s, dice
end

-- ---- what we keep of a Pathbuilder export: smaller to save and to send ----

local function names_of(v)
  local r = {}
  if type(v) ~= "table" then return r end
  for _, x in ipairs(v) do if type(x) == "string" then r[#r + 1] = x end end
  return r
end

local function set_text(s) return type(s) == "string" and s ~= "" and s ~= "Not set" and s ~= "None selected" and s or nil end

local function slim(build)
  local ab = build.abilities or {}
  local bd = type(ab.breakdown) == "table" and ab.breakdown or {}
  local levelled = {}
  for lv, list in pairs(type(bd.mapLevelledBoosts) == "table" and bd.mapLevelledBoosts or {}) do
    levelled[#levelled + 1] = { level = tonumber(lv) or 1, list = names_of(list) }
  end
  table.sort(levelled, function(x, y) return x.level < y.level end)
  local b = {
    name = build.name, class = build.class, level = build.level or 1, ancestry = build.ancestry,
    heritage = build.heritage, background = build.background, keyability = build.keyability,
    deity = set_text(build.deity), alignment = set_text(build.alignment), size = set_text(build.sizeName),
    gender = set_text(build.gender), age = set_text(build.age), dual = set_text(build.dualClass),
    abilities = {}, boosts = { ancestry_free = names_of(bd.ancestryFree), ancestry = names_of(bd.ancestryBoosts),
      flaws = names_of(bd.ancestryFlaws), background = names_of(bd.backgroundBoosts), class = names_of(bd.classBoosts), levelled = levelled },
    attributes = build.attributes or {}, proficiencies = build.proficiencies or {},
    focusPoints = build.focusPoints or 0, acTotal = build.acTotal, money = build.money,
    weapons = {}, armor = {}, equipment = {}, lores = {}, feats = {}, specials = names_of(build.specials),
    resistances = {}, focus = {}, casters = {}, languages = {}, companions = {},
  }
  for _, k in ipairs(ABILITIES) do b.abilities[k] = ab[k] or 10 end
  for _, w in ipairs(build.weapons or {}) do
    local extra = {}
    for _, e in ipairs(w.extraDamage or {}) do if type(e) == "string" then extra[#extra + 1] = e end end
    b.weapons[#b.weapons + 1] = { name = w.display or w.name, attack = w.attack, die = w.die, bonus = w.damageBonus,
      type = w.damageType, striking = w.str or "", pot = w.pot, prof = w.prof, runes = names_of(w.runes), extra = extra }
  end
  for _, a in ipairs(build.armor or {}) do
    b.armor[#b.armor + 1] = { name = a.display or a.name, worn = a.worn == true, pot = a.pot, res = a.res, runes = names_of(a.runes), qty = a.qty }
  end
  for _, e in ipairs(build.equipment or {}) do
    -- Pathbuilder writes an item as [name, count, ...] ("Invested" among the rest)
    if type(e) == "table" and type(e[1]) == "string" then
      local invested = false
      for i = 3, #e do if e[i] == "Invested" then invested = true end end
      b.equipment[#b.equipment + 1] = { name = e[1], qty = type(e[2]) == "number" and e[2] or 1, invested = invested }
    end
  end
  for _, r in ipairs(build.resistances or {}) do
    if type(r) == "string" then b.resistances[#b.resistances + 1] = r
    elseif type(r) == "table" and type(r[1]) == "string" then b.resistances[#b.resistances + 1] = r[1] .. (r[2] and (" " .. tostring(r[2])) or "") end
  end
  for _, l in ipairs(build.lores or {}) do b.lores[#b.lores + 1] = { l[1], l[2] } end
  -- a feat: [name, choice, type, level, ...]
  for _, f in ipairs(build.feats or {}) do
    if type(f) == "table" and type(f[1]) == "string" then
      b.feats[#b.feats + 1] = { name = f[1], choice = type(f[2]) == "string" and f[2] or nil, type = type(f[3]) == "string" and f[3] or nil,
        level = type(f[4]) == "number" and f[4] or nil }
    end
  end
  for _, l in ipairs(build.languages or {}) do if set_text(l) then b.languages[#b.languages + 1] = l end end
  for tradition, by in pairs(build.focus or {}) do
    for ability, f in pairs(by) do
      b.focus[#b.focus + 1] = { tradition = tradition, ability = ability, prof = f.proficiency or 0, item = f.itemBonus,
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
  for _, list in ipairs({ build.pets or {}, build.familiars or {} }) do
    for _, p in ipairs(list) do
      if type(p) == "table" and type(p.name) == "string" then
        b.companions[#b.companions + 1] = { name = p.name, kind = set_text(p.type) or set_text(p.animal) }
      end
    end
  end
  return b
end

-- a stored build, whoever made it: the shapes the sheet relies on (a
-- player's copy sends one, so the DM's copy never trusts it as is; builds
-- stored by older versions of this addon lack the newer parts)
local function clean(b)
  local function str(v, d) return type(v) == "string" and v or d end
  local function num(v, d) return type(v) == "number" and v or d end
  local function list(v) return type(v) == "table" and v or {} end
  local function bool(v) return v == true end
  local c = {
    name = str(b.name, "character"), class = str(b.class, ""), level = math.max(1, math.min(num(b.level, 1), 30)),
    ancestry = str(b.ancestry, ""), heritage = str(b.heritage, nil), background = str(b.background, nil),
    deity = str(b.deity, nil), alignment = str(b.alignment, nil), size = str(b.size, nil), gender = str(b.gender, nil),
    age = str(b.age, nil), dual = str(b.dual, nil),
    keyability = ({ str = 1, dex = 1, con = 1, int = 1, wis = 1, cha = 1 })[b.keyability] and b.keyability or "str",
    abilities = {}, attributes = {}, proficiencies = {}, focusPoints = num(b.focusPoints, 0),
    money = type(b.money) == "table" and { pp = num(b.money.pp, 0), gp = num(b.money.gp, 0), sp = num(b.money.sp, 0), cp = num(b.money.cp, 0) } or nil,
    weapons = {}, armor = {}, equipment = {}, lores = {}, feats = {}, specials = names_of(b.specials), resistances = names_of(b.resistances),
    focus = {}, casters = {}, languages = names_of(b.languages), companions = {},
  }
  if type(b.acTotal) == "table" then
    local a = b.acTotal
    c.acTotal = { acTotal = num(a.acTotal, nil), acProfBonus = num(a.acProfBonus, nil), acAbilityBonus = num(a.acAbilityBonus, nil),
      acItemBonus = num(a.acItemBonus, nil), shieldBonus = num(a.shieldBonus, nil) }
  end
  for _, k in ipairs(ABILITIES) do c.abilities[k] = num(list(b.abilities)[k], 10) end
  local bo = list(b.boosts)
  c.boosts = { ancestry_free = names_of(bo.ancestry_free), ancestry = names_of(bo.ancestry), flaws = names_of(bo.flaws),
    background = names_of(bo.background), class = names_of(bo.class), levelled = {} }
  for _, l in ipairs(list(bo.levelled)) do
    if type(l) == "table" then c.boosts.levelled[#c.boosts.levelled + 1] = { level = num(l.level, 1), list = names_of(l.list) } end
  end
  for k, v in pairs(list(b.attributes)) do if type(k) == "string" and type(v) == "number" then c.attributes[k] = v end end
  for k, v in pairs(list(b.proficiencies)) do if type(k) == "string" and type(v) == "number" then c.proficiencies[k] = v end end
  for _, w in ipairs(list(b.weapons)) do
    if type(w) == "table" then
      c.weapons[#c.weapons + 1] = { name = str(w.name, "weapon"), attack = num(w.attack, 0), die = str(w.die, "d4"),
        bonus = num(w.bonus, 0), type = str(w.type, ""), striking = str(w.striking, ""), pot = num(w.pot, 0), prof = str(w.prof, nil),
        runes = names_of(w.runes), extra = names_of(w.extra) }
    end
  end
  for _, a in ipairs(list(b.armor)) do
    if type(a) == "table" then
      c.armor[#c.armor + 1] = { name = str(a.name, "armor"), worn = bool(a.worn), pot = num(a.pot, 0), res = str(a.res, ""), runes = names_of(a.runes),
        qty = num(a.qty, 1) }
    end
  end
  for _, e in ipairs(list(b.equipment)) do
    if type(e) == "table" and type(e.name) == "string" then
      c.equipment[#c.equipment + 1] = { name = e.name, qty = math.max(1, num(e.qty, 1)), invested = bool(e.invested) }
    end
  end
  for _, l in ipairs(list(b.lores)) do if type(l) == "table" and type(l[1]) == "string" then c.lores[#c.lores + 1] = { l[1], num(l[2], 0) } end end
  for _, f in ipairs(list(b.feats)) do
    if type(f) == "string" then c.feats[#c.feats + 1] = { name = f } -- an older version kept names only
    elseif type(f) == "table" and type(f.name) == "string" then
      c.feats[#c.feats + 1] = { name = f.name, choice = str(f.choice, nil), type = str(f.type, nil), level = num(f.level, nil) }
    end
  end
  for _, p in ipairs(list(b.companions)) do
    if type(p) == "table" and type(p.name) == "string" then c.companions[#c.companions + 1] = { name = p.name, kind = str(p.kind, nil) } end
  end
  for _, f in ipairs(list(b.focus)) do
    if type(f) == "table" and c.abilities[f.ability] then
      c.focus[#c.focus + 1] = { tradition = str(f.tradition, ""), ability = f.ability, prof = num(f.prof, 0), item = num(f.item, 0),
        spells = names_of(f.spells), cantrips = names_of(f.cantrips) }
    end
  end
  for _, k in ipairs(list(b.casters)) do
    if type(k) == "table" and c.abilities[k.ability] then
      local spells = {}
      for _, lvl in ipairs(list(k.spells)) do
        if type(lvl) == "table" then spells[#spells + 1] = { level = num(lvl.level, 0), list = names_of(lvl.list) } end
      end
      local per_day = {}
      for i, n in ipairs(list(k.per_day)) do per_day[i] = num(n, 0) end
      c.casters[#c.casters + 1] = { name = str(k.name, "caster"), tradition = str(k.tradition, ""), kind = str(k.kind, ""),
        ability = k.ability, prof = num(k.prof, 0), per_day = per_day, spells = spells }
    end
  end
  return c
end

-- ---- a number and how it adds up: { title, { { label, value, plain } }, note } ----

local function rank_parts(b, rank, l)
  rank = rank or 0
  l[#l + 1] = { RANK_NAMES[rank] or ("rank " .. rank), rank }
  if rank > 0 then l[#l + 1] = { "level", b.level } end
  return l
end

local function boost_parts(b, k)
  local K = k:sub(1, 1):upper() .. k:sub(2)
  local bo = b.boosts
  local l, score = { { "base", 10, true } }, 10
  local function add(label, list, n)
    for _, x in ipairs(list or {}) do
      if x == K or x == k then
        local v = n
        if n > 0 and score >= 18 then v = 1 end -- a boost past 18 adds 1
        score = score + v
        l[#l + 1] = { label, v }
      end
    end
  end
  add("ancestry", bo.ancestry, 2)
  add("ancestry (free)", bo.ancestry_free, 2)
  add("ancestry flaw", bo.flaws, -2)
  add("background", bo.background, 2)
  add("class", bo.class, 2)
  for _, lv in ipairs(bo.levelled) do add("level " .. lv.level, lv.list, 2) end
  if score ~= b.abilities[k] then l[#l + 1] = { "other (items, alternate rules)", b.abilities[k] - score } end
  return l
end

local function math_of(b, what)
  local p = b.proficiencies
  local kind, key = what:match("^(%w+):(.+)$")
  if what == "ac" then
    local a = b.acTotal or {}
    local l = { { "base", 10, true } }
    if a.acProfBonus then l[#l + 1] = { "proficiency (armor or unarmored)", a.acProfBonus } end
    if a.acAbilityBonus then l[#l + 1] = { "DEX mod (up to the armor's cap)", a.acAbilityBonus } end
    if a.acItemBonus then l[#l + 1] = { "item (armor and its runes)", a.acItemBonus } end
    local note = "worked out by Pathbuilder"
    if a.shieldBonus then note = "a raised shield adds " .. signed(a.shieldBonus) end
    return "AC " .. (ac(b) or "?"), l, note
  elseif what == "perception" or SAVES[what] then
    local name, ab, field = "perception", "wis", "perception"
    if SAVES[what] then name, ab, field = SAVES[what][1], SAVES[what][2], SAVES[what][3] end
    local l = { { ab:upper() .. " mod", mod(b.abilities[ab]) } }
    rank_parts(b, p[field], l)
    return name .. " " .. signed(check(b, ab, p[field])), l
  elseif what == "classdc" then
    local l = { { "base", 10, true }, { b.keyability:upper() .. " mod (key attribute)", mod(b.abilities[b.keyability]) } }
    rank_parts(b, p.classDC, l)
    return "class DC " .. (10 + check(b, b.keyability, p.classDC)), l
  elseif what == "speed" then
    local a = b.attributes
    local l = { { "base (ancestry)", a.speed or 25, true } }
    if (a.speedBonus or 0) ~= 0 then l[#l + 1] = { "armor, feats and the rest", a.speedBonus } end
    return "speed " .. speed(b) .. " ft", l
  elseif what == "hp" then
    local a = b.attributes
    local l = { { "ancestry", a.ancestryhp or 0, true },
      { "class " .. (a.classhp or 0) .. " + CON " .. signed(mod(b.abilities.con)) .. (((a.bonushpPerLevel or 0) ~= 0) and (" + " .. a.bonushpPerLevel) or "") .. ", x level " .. b.level,
        ((a.classhp or 0) + mod(b.abilities.con) + (a.bonushpPerLevel or 0)) * b.level, true } }
    if (a.bonushp or 0) ~= 0 then l[#l + 1] = { "bonus (feats)", a.bonushp } end
    return "max hp " .. max_hp(b), l
  elseif kind == "attr" and b.abilities[key] then
    return key:upper() .. " " .. signed(mod(b.abilities[key])) .. " (score " .. b.abilities[key] .. ")", boost_parts(b, key),
      "a boost adds 2, or 1 once the score is 18"
  elseif kind == "skill" then
    for _, sk in ipairs(SKILLS) do
      if sk[1] == key then
        local l = { { sk[2]:upper() .. " mod", mod(b.abilities[sk[2]]) } }
        rank_parts(b, p[key], l)
        return key .. " " .. signed(check(b, sk[2], p[key])), l, "armor's check penalty is not in it"
      end
    end
  elseif kind == "lore" then
    local lo = b.lores[tonumber(key) or 0]
    if lo then
      local l = { { "INT mod", mod(b.abilities.int) } }
      rank_parts(b, lo[2], l)
      return lo[1] .. " lore " .. signed(check(b, "int", lo[2])), l
    end
  elseif kind == "strike" then
    local w = b.weapons[tonumber(key) or 0]
    if not w then return nil end
    local l = {}
    local pr = w.prof and p[w.prof]
    local rest = w.attack
    if pr then
      l[#l + 1] = { RANK_NAMES[pr] .. " in " .. w.prof .. " weapons", pr }
      rest = rest - pr
      if pr > 0 then l[#l + 1] = { "level", b.level }; rest = rest - b.level end
    end
    if (w.pot or 0) ~= 0 then l[#l + 1] = { "potency rune", w.pot }; rest = rest - w.pot end
    if pr then
      local s, d = mod(b.abilities.str), mod(b.abilities.dex)
      local label = (rest == s and rest == d) and "STR or DEX mod" or rest == s and "STR mod" or rest == d and "DEX mod" or "attribute and other bonuses"
      if rest ~= 0 or label ~= "attribute and other bonuses" then l[#l + 1] = { label, rest } end
    else
      l = { { "attack (Pathbuilder's)", w.attack } }
    end
    local dmg, dice = damage(w)
    local dl = { { dice .. (w.die or "d4") .. (dice > 1 and " (striking rune)" or ""), nil } }
    if (w.bonus or 0) ~= 0 then
      dl[#dl + 1] = { w.bonus == mod(b.abilities.str) and "STR mod" or "STR mod, specialization and the rest", w.bonus }
    end
    for _, e in ipairs(w.extra) do dl[#dl + 1] = { e, nil } end
    for _, x in ipairs(dl) do l[#l + 1] = { "damage: " .. x[1], x[2] } end
    return w.name .. ": " .. signed(w.attack) .. ", " .. dmg, l, "second attack " .. signed(w.attack - 5) .. ", third " .. signed(w.attack - 10)
      .. " (agile: " .. signed(w.attack - 4) .. ", " .. signed(w.attack - 8) .. ")"
  elseif kind == "caster" or kind == "focus" then
    local c = (kind == "caster" and b.casters or b.focus)[tonumber(key) or 0]
    if not c then return nil end
    local m = mod(b.abilities[c.ability])
    local l = { { c.ability:upper() .. " mod", m } }
    rank_parts(b, c.prof, l)
    if (c.item or 0) ~= 0 then l[#l + 1] = { "item", c.item } end
    local atk = m + prof(b, c.prof) + (c.item or 0)
    return (kind == "focus" and (c.tradition .. " focus") or c.name) .. ": DC " .. (10 + atk) .. ", attack " .. signed(atk), l,
      "the DC is 10 + the same"
  end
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
  local b = clean(c.build)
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

local function title_of(b)
  return b.name .. " · " .. (b.class or "") .. (b.dual and (" / " .. b.dual) or "") .. " " .. b.level
end

local function origin_of(b)
  local parts = {}
  for _, x in ipairs({ b.ancestry, b.heritage ~= b.ancestry and b.heritage or nil, b.background }) do
    if x and x ~= "" then parts[#parts + 1] = x end
  end
  return table.concat(parts, " · ")
end

local function hp_row(type_id, b, play, can)
  local maxhp = max_hp(b)
  if not can then
    return { kind = "row", { kind = "icon", icon = "heart", text = (play.hp or maxhp) .. " / " .. maxhp, tip = "hp" },
      (play.temp or 0) > 0 and { kind = "text", text = "temp " .. play.temp } or nil }
  end
  return { kind = "row",
    { kind = "number", label = "hp (of " .. maxhp .. ")", value = play.hp or maxhp, min = 0, max = maxhp, relative = true,
      tip = "-7 for damage, +5 for healing", on_change = change(type_id, "hp") },
    { kind = "number", label = "temp", value = play.temp or 0, min = 0, max = 999, relative = true, on_change = change(type_id, "temp") },
  }
end

local function focus_row(type_id, b, play, can)
  if focus_max(b) == 0 then return nil end
  if not can then return { kind = "text", text = "focus points " .. (focus_max(b) - (play.focus_used or 0)) .. " / " .. focus_max(b) } end
  return { kind = "number", label = "focus used (of " .. focus_max(b) .. ")", value = play.focus_used or 0,
    min = 0, max = focus_max(b), tip = "refocus: set it back to 0", on_change = change(type_id, "focus_used") }
end

local function strike_list(b, look, pick)
  local list = {}
  for i, w in ipairs(b.weapons) do
    local dmg = damage(w)
    list[#list + 1] = { text = w.name,
      parts = { { kind = "icon", icon = "crosshair", text = signed(w.attack or 0), tip = "to hit" }, { kind = "icon", icon = "sword", text = dmg, tip = "damage" } },
      tip = pick and "click: how it adds up" or nil, active = look == "strike:" .. i,
      on_click = pick and function() pick("strike:" .. i) end or nil }
  end
  return { kind = "list", items = list, empty = "no weapons" }
end

-- the one sheet window: clicking another character's pawn switches it
local sheet, sheet_type
local look = nil -- what was clicked: its math under the sheet ("ac", "skill:athletics", "strike:1", ...)

local draw_sheet

local function pick(what)
  look = (look ~= what) and what or nil
  draw_sheet(sheet_type)
end

local function section(key, title, description, folded)
  return { kind = "section", key = "sheet-" .. key, title = title, description = description, collapsible = true, collapsed = folded or false }
end

local function cell(what, text, sub, icon)
  return { text = text, sub = sub, icon = icon, tip = "click: how it adds up", active = look == what, on_click = function() pick(what) end }
end

-- overview: hp and focus, the numbers that matter (click one for its math),
-- the strikes
local function overview(type_id, b, play, can)
  local p = b.proficiencies
  local items = { section("overview", "overview"),
    { kind = "text", text = title_of(b), style = "strong" },
    { kind = "text", text = origin_of(b), style = "muted" },
    hp_row(type_id, b, play, can) }
  items[#items + 1] = focus_row(type_id, b, play, can)
  items[#items + 1] = { kind = "grid", columns = 4, items = {
    cell("ac", tostring(ac(b) or "?"), "AC", "shield"),
    cell("perception", signed(check(b, "wis", p.perception)), "perception", "eye"),
    cell("classdc", tostring(10 + check(b, b.keyability, p.classDC)), "class DC"),
    cell("speed", speed(b) .. " ft", "speed"),
  } }
  items[#items + 1] = { kind = "grid", columns = 4, items = {
    cell("fort", signed(check(b, "con", p.fortitude)), "fortitude"),
    cell("ref", signed(check(b, "dex", p.reflex)), "reflex"),
    cell("will", signed(check(b, "wis", p.will)), "will"),
    cell("hp", tostring(max_hp(b)), "max hp", "heart"),
  } }
  if #b.resistances > 0 then items[#items + 1] = { kind = "text", text = "resists " .. table.concat(b.resistances, ", "), style = "body" } end
  items[#items + 1] = { kind = "text", text = "strikes", style = "label" }
  items[#items + 1] = strike_list(b, look, pick)
  return items
end

local function attributes_part(b)
  local cells = {}
  for _, k in ipairs(ABILITIES) do
    cells[#cells + 1] = cell("attr:" .. k, k:upper() .. " " .. signed(mod(b.abilities[k])), tostring(b.abilities[k]))
    if k == b.keyability then cells[#cells].icon = "star"; cells[#cells].tip = "key attribute; click: how it adds up" end
  end
  return { section("attributes", "attributes"), { kind = "grid", columns = 3, items = cells } }
end

-- skills as cells: trained ones first, untrained dimmed
local function skills_part(b)
  local p = b.proficiencies
  local list = {}
  for _, sk in ipairs(SKILLS) do
    local rank = p[sk[1]] or 0
    list[#list + 1] = { what = "skill:" .. sk[1], name = sk[1], value = check(b, sk[2], rank), rank = rank }
  end
  for i, l in ipairs(b.lores) do
    list[#list + 1] = { what = "lore:" .. i, name = l[1] .. " lore", value = check(b, "int", l[2]), rank = l[2] or 0 }
  end
  table.sort(list, function(x, y)
    if (x.rank > 0) ~= (y.rank > 0) then return x.rank > 0 end
    return x.name < y.name
  end)
  local cells = {}
  for _, s in ipairs(list) do
    local c = cell(s.what, s.name, signed(s.value) .. " · " .. (RANK_NAMES[s.rank] or "?"))
    c.dim = s.rank == 0
    c.tip = s.name .. ": click for how it adds up"
    cells[#cells + 1] = c
  end
  return { section("skills", "skills"), { kind = "grid", columns = 3, items = cells } }
end

-- spells as cells, by rank; each caster's DC and attack on a line that
-- shows its math
local function spells_part(b)
  if #b.casters == 0 and #b.focus == 0 then return {} end
  local items = { section("spells", "spells") }
  local function caster_line(what, text, sub)
    return { kind = "list", items = { { text = text, sub = sub, tip = "click: how it adds up", active = look == what, on_click = function() pick(what) end } } }
  end
  for i, c in ipairs(b.casters) do
    local m = mod(b.abilities[c.ability]) + prof(b, c.prof)
    items[#items + 1] = caster_line("caster:" .. i, c.name .. ((c.kind ~= "") and (" (" .. c.kind:lower() .. ")") or ""),
      c.tradition:lower() .. " · DC " .. (10 + m) .. " · attack " .. signed(m))
    for _, lvl in ipairs(c.spells) do
      local per = c.per_day[(lvl.level or 0) + 1]
      local label = lvl.level == 0 and "cantrips" or ("rank " .. lvl.level .. ((per and per > 0) and (" · " .. per .. " a day") or ""))
      items[#items + 1] = { kind = "text", text = label, style = "label" }
      local cells = {}
      for _, name in ipairs(lvl.list) do cells[#cells + 1] = { text = name, tip = name } end
      items[#items + 1] = { kind = "grid", columns = 3, items = cells }
    end
  end
  for i, f in ipairs(b.focus) do
    local m = mod(b.abilities[f.ability]) + prof(b, f.prof) + (f.item or 0)
    items[#items + 1] = caster_line("focus:" .. i, f.tradition .. " focus spells", "DC " .. (10 + m) .. " · attack " .. signed(m) .. " · " .. focus_max(b) .. " focus points")
    local cells = {}
    for _, name in ipairs(f.cantrips) do cells[#cells + 1] = { text = name, sub = "cantrip", tip = name } end
    for _, name in ipairs(f.spells) do cells[#cells + 1] = { text = name, sub = "1 focus point", tip = name } end
    if #cells > 0 then items[#items + 1] = { kind = "grid", columns = 3, items = cells } end
  end
  return items
end

-- feats by level, then the class and ancestry features
local function feats_part(b)
  if #b.feats == 0 and #b.specials == 0 then return {} end
  local items = { section("feats", "feats and features") }
  local feats = {}
  for i, f in ipairs(b.feats) do feats[i] = f end
  table.sort(feats, function(x, y)
    if (x.level or 0) ~= (y.level or 0) then return (x.level or 0) < (y.level or 0) end
    return (x.type or "") < (y.type or "")
  end)
  local list = {}
  for _, f in ipairs(feats) do
    local sub = {}
    if f.type then sub[#sub + 1] = f.type:lower() end
    if f.level then sub[#sub + 1] = "level " .. f.level end
    list[#list + 1] = { text = f.name .. (f.choice and (" (" .. f.choice .. ")") or ""), sub = #sub > 0 and table.concat(sub, " · ") or nil }
  end
  if #list > 0 then items[#items + 1] = { kind = "list", items = list } end
  if #b.specials > 0 then
    items[#items + 1] = { kind = "text", text = "features", style = "label" }
    items[#items + 1] = { kind = "text", text = table.concat(b.specials, ", "), style = "muted" }
  end
  return items
end

-- gear, as Pathbuilder has it (it keeps the gear: this is the last import's)
local function gear_part(b)
  local items = { section("gear", "gear", "as of the last import", true) }
  local list = {}
  for _, a in ipairs(b.armor) do
    local sub = {}
    if a.worn then sub[#sub + 1] = "worn" end
    if (a.pot or 0) > 0 then sub[#sub + 1] = "+" .. a.pot end
    if (a.res or "") ~= "" then sub[#sub + 1] = a.res end
    for _, r in ipairs(a.runes) do sub[#sub + 1] = r end
    list[#list + 1] = { text = a.name, sub = #sub > 0 and table.concat(sub, " · ") or nil, parts = nil }
  end
  for _, w in ipairs(b.weapons) do
    local sub = {}
    if (w.pot or 0) > 0 then sub[#sub + 1] = "+" .. w.pot end
    if w.striking ~= "" then sub[#sub + 1] = w.striking:gsub("(%l)(%u)", "%1 %2"):lower() end
    for _, r in ipairs(w.runes) do sub[#sub + 1] = r end
    list[#list + 1] = { text = w.name, sub = #sub > 0 and table.concat(sub, " · ") or "weapon" }
  end
  for _, e in ipairs(b.equipment) do
    list[#list + 1] = { text = (e.qty > 1 and (e.qty .. " x ") or "") .. e.name, sub = e.invested and "invested" or nil }
  end
  items[#items + 1] = { kind = "list", items = list, empty = "nothing" }
  if b.money then
    local m = b.money
    items[#items + 1] = { kind = "icon", icon = "coin", text = string.format("%d pp · %d gp · %d sp · %d cp", m.pp or 0, m.gp or 0, m.sp or 0, m.cp or 0) }
  end
  if #b.companions > 0 then
    local names = {}
    for _, p in ipairs(b.companions) do names[#names + 1] = p.name .. (p.kind and (" (" .. p.kind .. ")") or "") end
    items[#items + 1] = { kind = "text", text = "companions: " .. table.concat(names, ", "), style = "body" }
  end
  return items
end

local function about_part(b)
  local items = { section("about", "background", nil, true) }
  local lines = {}
  local function add(label, v) if v and v ~= "" then lines[#lines + 1] = { text = v, sub = label } end end
  add("ancestry", b.ancestry); add("heritage", b.heritage); add("background", b.background)
  add("size", b.size); add("deity", b.deity); add("alignment", b.alignment); add("gender", b.gender); add("age", b.age)
  items[#items + 1] = { kind = "list", items = lines }
  if #b.languages > 0 then items[#items + 1] = { kind = "text", text = "languages: " .. table.concat(b.languages, ", "), style = "body" } end
  return items
end

local function pathbuilder_part(type_id, b, can)
  if not can then return {} end
  local items = { section("pathbuilder", "Pathbuilder", nil, true),
    { kind = "text", text = "after a level up or new gear in Pathbuilder, export it again and import it here. hp and focus are kept.", style = "hint" } }
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "import again", on_click = function() import(type_id) end },
    dm.is_dm() and { kind = "button", label = "forget", style = "danger", tip = "the pawn type keeps nothing of this character",
      on_click = function() dm.campaign.edit("forget " .. b.name, function(d) d.characters[type_id] = nil end) end } or nil }
  return items
end

local function math_footer(b, what)
  local title, parts, note = math_of(b, what)
  if not title then return nil end
  local list = {}
  for _, x in ipairs(parts) do
    list[#list + 1] = { text = x[1], right = x[2] and { { kind = "text", text = x[3] and tostring(x[2]) or signed(x[2]), style = "strong" } } or nil }
  end
  local items = { { kind = "section", title = title }, { kind = "list", items = list } }
  if note then items[#items + 1] = { kind = "text", text = note, style = "hint" } end
  return items
end

draw_sheet = function(type_id)
  if not sheet or type_id ~= sheet_type then return end
  local c = character(type_id)
  if not c then sheet.hide(); return end
  local b, play = clean(c.build), c.play or {}
  local can = editable(type_id)
  sheet.title(b.name)
  local left, right = {}, {}
  local function into(t, part) for _, x in ipairs(part) do t[#t + 1] = x end end
  into(left, overview(type_id, b, play, can))
  into(left, attributes_part(b))
  into(left, gear_part(b))
  into(left, about_part(b))
  into(right, skills_part(b))
  into(right, spells_part(b))
  into(right, feats_part(b))
  into(right, pathbuilder_part(type_id, b, can))
  sheet.set {
    { kind = "row",
      { kind = "column", width = 276, table.unpack(left) },
      { kind = "column", width = 276, table.unpack(right) } },
  }
  local foot = look and math_footer(b, look) or nil
  if not foot then look = nil end
  sheet.footer(foot)
end

local function open_sheet(type_id)
  sheet = sheet or dm.panel { id = "sheet", title = "character", width = 600 }
  if type_id ~= sheet_type then look = nil end
  sheet_type = type_id
  draw_sheet(type_id)
  sheet.show()
end

dm.on("pawn_opened", function(p)
  if sheet and sheet.shown() and p.template ~= sheet_type and character(p.template) then open_sheet(p.template) end
end)

dm.on("map_changed", function()
  if sheet and sheet.shown() then draw_sheet(sheet_type) end
end)

-- the pawn menu: the numbers needed at a glance, the rest one click away
local function summary(pawn)
  local c = character(pawn.template)
  local can = editable(pawn.template)
  if not c then
    if not can then return { { kind = "text", text = "no character", style = "muted" } } end
    return {
      { kind = "text", text = "no character yet. build it in Pathbuilder 2e, export it as json, then import it here.", style = "hint" },
      { kind = "button", label = "import from Pathbuilder", style = "primary", on_click = function() import(pawn.template) end },
    }
  end
  local b, play = clean(c.build), c.play or {}
  local p = b.proficiencies
  local items = { { kind = "text", text = title_of(b), style = "strong" }, hp_row(pawn.template, b, play, can) }
  items[#items + 1] = focus_row(pawn.template, b, play, can)
  items[#items + 1] = { kind = "row",
    { kind = "icon", icon = "shield", text = "AC " .. (ac(b) or "?"), tip = "armor class" },
    { kind = "icon", icon = "eye", text = "perc " .. signed(check(b, "wis", p.perception)), tip = "perception" },
    { kind = "text", text = speed(b) .. " ft", tip = "speed" } }
  items[#items + 1] = { kind = "row",
    { kind = "text", text = "fort " .. signed(check(b, "con", p.fortitude)), style = "strong" },
    { kind = "text", text = "ref " .. signed(check(b, "dex", p.reflex)), style = "strong" },
    { kind = "text", text = "will " .. signed(check(b, "wis", p.will)), style = "strong" } }
  if #b.weapons > 0 then items[#items + 1] = strike_list(b) end
  items[#items + 1] = { kind = "button", label = "open sheet", style = "primary", tip = "the whole sheet in a window you can keep open",
    on_click = function() open_sheet(pawn.template) end }
  return items
end

dm.pawn_menu.section { title = "pathfinder", build = summary, order = 10 }

-- other addons (the combat addon's health): a character's hp, and changing it
-- (a player's change goes through the DM, like the sheet's)
dm.provide {
  -- hp, max, temp of the pawn type's character; nil when it has none
  hp = function(type_id)
    local c = character(type_id)
    if not c then return nil end
    local play = c.play or {}
    local maxhp = max_hp(clean(c.build))
    return math.min(play.hp or maxhp, maxhp), maxhp, play.temp or 0
  end,
  -- false when it has no character or this app may not change it
  set_hp = function(type_id, value)
    if type(value) ~= "number" or not character(type_id) or not editable(type_id) then return false end
    change(type_id, "hp")(math.floor(value))
    return true
  end,
}
