-- pathfinder 2e characters: a reference sheet for any Pathfinder 2e game.
--
-- Pathbuilder 2e (pathbuilder2e.com) is where characters are built, their
-- gear kept and their levels taken: it knows the rules, this addon does not
-- try to. Export a character there (menu > export > export json), then
-- import the file here from the pawn's menu. the pawn's type gets the
-- character, on every map.
--
-- the "build" (stats, proficiencies, gear) is replaced on each import. the
-- "play" part (hp, temp hp, focus points and spell slots used) is what
-- happens at the table; it is kept when the character is imported again.
--
-- campaign data (this addon's part of the campaign):
--   characters[pawn type id] = { build = {...}, play = { hp, temp, focus_used,
--     slots = { [caster name] = { ["1"] = used, ... } } } }
-- a new day (daily preparations) gives back every spell slot and focus
-- point; refocusing gives back one focus point (the remaster's rule).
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
    -- spells: the repertoire (spontaneous) or spellbook (prepared);
    -- prepared: what a prepared caster (wizard, cleric) has prepared, by rank
    local function by_rank(from)
      local out = {}
      for _, lvl in ipairs(from or {}) do
        if #(lvl.list or {}) > 0 then out[#out + 1] = { level = lvl.spellLevel, list = lvl.list } end
      end
      return out
    end
    b.casters[#b.casters + 1] = { name = c.name, tradition = c.magicTradition, kind = c.spellcastingType,
      ability = c.ability, prof = c.proficiency or 0, per_day = c.perDay or {}, spells = by_rank(c.spells), prepared = by_rank(c.prepared) }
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
      local function by_rank(from)
        local out = {}
        for _, lvl in ipairs(list(from)) do
          if type(lvl) == "table" then out[#out + 1] = { level = num(lvl.level, 0), list = names_of(lvl.list) } end
        end
        return out
      end
      local per_day = {}
      for i, n in ipairs(list(k.per_day)) do per_day[i] = num(n, 0) end
      c.casters[#c.casters + 1] = { name = str(k.name, "caster"), tradition = str(k.tradition, ""), kind = str(k.kind, ""),
        ability = k.ability, prof = num(k.prof, 0), per_day = per_day, spells = by_rank(k.spells), prepared = by_rank(k.prepared) }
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

-- ---- spell slots, a new day, refocusing ----

-- slots a day at a rank (0 = none or cantrips)
local function per_day(b, caster, rank)
  if rank < 1 then return 0 end
  for _, k in ipairs(b.casters) do
    if k.name == caster then return k.per_day[rank + 1] or 0 end
  end
  return 0
end

local function slots_used(play, caster, rank)
  local s = type(play.slots) == "table" and play.slots[caster]
  return (type(s) == "table" and tonumber(s[tostring(rank)])) or 0
end

local function set_slot(type_id, caster, rank, value, who)
  local c = character(type_id)
  if not c then return end
  local b = clean(c.build)
  local most = per_day(b, caster, rank)
  if most <= 0 then return end
  value = math.max(0, math.min(value, most))
  dm.campaign.edit((who and (who .. ": ") or "") .. b.name .. "'s " .. caster .. " rank " .. rank .. " slots used " .. value, function(d)
    local play = d.characters[type_id].play or {}
    d.characters[type_id].play = play
    if type(play.slots) ~= "table" then play.slots = {} end
    if type(play.slots[caster]) ~= "table" then play.slots[caster] = {} end
    play.slots[caster][tostring(rank)] = value
  end)
end

-- every spell slot and focus point back (daily preparations), or one focus
-- point back (refocus), for these characters: one undo step
local function rest(type_ids, refocus, step)
  dm.campaign.edit(step, function(d)
    for _, id in ipairs(type_ids) do
      local c = d.characters and d.characters[id]
      if c then
        c.play = c.play or {}
        if refocus then c.play.focus_used = math.max(0, (c.play.focus_used or 0) - 1)
        else c.play.focus_used = 0; c.play.slots = nil; c.play.used = nil end
      end
    end
  end)
end

local function rest_one(type_id, refocus, who)
  local c = character(type_id)
  if not c then return end
  local name = clean(c.build).name
  rest({ type_id }, refocus, (who and (who .. ": ") or "") .. name .. (refocus and " refocuses" or ": a new day"))
end

-- ---- spells: prepared mode, used prepared spells, their order, color and icon ----
-- play.prepared_caster = true: no slot tower, each prepared spell is used
-- by itself (the "Prepared Caster" box). play.used[caster][key] = true: a
-- prepared spell cast today. play.order[caster] = { key, ... }: the saved
-- order. play.marks[spell name] = { color, icon }

local SPELL_ICONS = { "flame", "bolt", "heart", "eye", "skull", "shield", "star", "moon", "book" }

local function prepared_mode(b, play) return play.prepared_caster == true end

-- a caster's spells as { key, name, rank }: what is prepared (a prepared
-- caster), else the repertoire. a spell prepared twice is two entries
local function spell_entries(c)
  local from = (#(c.prepared or {}) > 0) and c.prepared or c.spells or {}
  local out, count = {}, {}
  for _, lvl in ipairs(from) do
    local rank = lvl.level or 0
    for _, name in ipairs(lvl.list or {}) do
      local base = rank .. ":" .. name
      count[base] = (count[base] or 0) + 1
      out[#out + 1] = { key = base .. (count[base] > 1 and ("#" .. count[base]) or ""), name = name, rank = rank }
    end
  end
  return out
end

local function is_hex(v) return type(v) == "string" and v:match("^#%x%x%x%x%x%x$") ~= nil end

-- one spell change: "prepared" { value }, "used" { caster, key, value },
-- "order" { caster, keys }, "mark" { name, color, icon }. nil, why when it
-- is not one
local function spell_edit(type_id, op, data, who)
  local c = character(type_id)
  if not c then return nil, "that pawn has no character yet" end
  local name = clean(c.build).name
  local step, fn
  if op == "prepared" then
    if type(data.value) ~= "boolean" then return nil, "on or off?" end
    step = name .. (data.value and " is a prepared caster" or " uses spell slots")
    fn = function(play) play.prepared_caster = data.value or nil end
  elseif op == "used" then
    if type(data.caster) ~= "string" or type(data.key) ~= "string" or type(data.value) ~= "boolean" then return nil, "which spell?" end
    local spell = data.key:match("^%d+:(.-)#?%d*$") or data.key
    step = name .. (data.value and " used " or " got back ") .. spell
    fn = function(play)
      if type(play.used) ~= "table" then play.used = {} end
      if type(play.used[data.caster]) ~= "table" then play.used[data.caster] = {} end
      play.used[data.caster][data.key] = data.value or nil
    end
  elseif op == "order" then
    if type(data.caster) ~= "string" or type(data.keys) ~= "table" then return nil, "which order?" end
    local keys = {}
    for _, k in ipairs(data.keys) do if type(k) == "string" then keys[#keys + 1] = k end end
    step = name .. "'s spells in a new order"
    fn = function(play)
      if type(play.order) ~= "table" then play.order = {} end
      play.order[data.caster] = keys
    end
  elseif op == "mark" then
    if type(data.name) ~= "string" or data.name == "" then return nil, "which spell?" end
    local color = is_hex(data.color) and data.color or nil
    local icon
    for _, x in ipairs(SPELL_ICONS) do if x == data.icon then icon = x end end
    step = name .. "'s " .. data.name .. " look"
    fn = function(play)
      if type(play.marks) ~= "table" then play.marks = {} end
      play.marks[data.name] = (color or icon) and { color = color, icon = icon } or nil
    end
  else return nil, "no spell change " .. tostring(op) end
  dm.campaign.edit((who and (who .. ": ") or "") .. step, function(d)
    local ch = d.characters[type_id]
    ch.play = ch.play or {}
    fn(ch.play)
  end)
  return true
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
  elseif action == "slot" then
    if type(data.caster) ~= "string" or type(data.rank) ~= "number" or type(data.value) ~= "number" then return false, "which slot?" end
    if not character(data.char) then return false, "that pawn has no character yet" end
    set_slot(data.char, data.caster, math.floor(data.rank), math.floor(data.value), player)
    return true
  elseif action == "spell" then
    if type(data.op) ~= "string" then return false, "which change?" end
    local ok, why = spell_edit(data.char, data.op, data, player)
    if not ok then return false, why end
    return true
  elseif action == "rest" or action == "refocus" then
    if not character(data.char) then return false, "that pawn has no character yet" end
    rest_one(data.char, action == "refocus", player)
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

-- a slot, a new day, a refocus: the DM's own, or a player's through the DM
local function slot_change(type_id, caster, rank, v)
  if dm.is_dm() then set_slot(type_id, caster, rank, v)
  else dm.send("slot", { char = type_id, caster = caster, rank = rank, value = v }) end
end

local function spell_op(type_id, op, data)
  if dm.is_dm() then spell_edit(type_id, op, data)
  else
    local out = { char = type_id, op = op }
    for k, v in pairs(data) do out[k] = v end
    dm.send("spell", out)
  end
end

local function rest_action(type_id, refocus)
  if dm.is_dm() then rest_one(type_id, refocus)
  else dm.send(refocus and "refocus" or "rest", { char = type_id }) end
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

-- used-up counters as squares (ui spec 4.5): spell slots glow blue, focus
-- points teal, a used one is a dim box; the unused are always the left ones
-- their colors are the addon's settings (user, Dec 16): the border and the
-- hover are the picked color made lighter
dm.settings.category { title = "pathfinder",
  { kind = "section", label = "spells" },
  { kind = "color", key = "slot_color", label = "spell slot color", hint = "an unused spell slot's square", default = "#3a86ff" },
  { kind = "color", key = "focus_color", label = "focus point color", hint = "an unused focus point's square", default = "#2ec4b6" },
}

local function lighter(hex, t)
  local out = "#"
  for i = 2, 6, 2 do
    local v = tonumber(hex:sub(i, i + 1), 16) or 128
    out = out .. string.format("%02x", math.floor(v + (255 - v) * t + 0.5))
  end
  return out
end

local function square(key, fallback)
  local hex = dm.settings.get(key)
  if type(hex) ~= "string" or not hex:match("^#%x%x%x%x%x%x$") then hex = fallback end
  return { fill = hex .. "ff", border = { color = lighter(hex, 0.55), width = 1 }, hover = { fill = lighter(hex, 0.2) .. "ff" } }
end
local SLOT_LABEL = { fill = "#00000000" }
local SQUARE, LABEL_W = 22, 44

-- the focus point tracker: a click on a teal one spends one, on a dim one
-- gives one back (user, Dec 16: in place of the "focus used" box)
local function focus_row(type_id, b, play, can)
  local most = focus_max(b)
  if most == 0 then return nil end
  local used = math.min(play.focus_used or 0, most)
  local left = most - used
  local cells, widths = { { text = "focus", tip = left .. " of " .. most .. " focus points left", style = SLOT_LABEL } }, { LABEL_W }
  for k = 1, most do
    widths[#widths + 1] = SQUARE
    if k <= left then
      cells[#cells + 1] = { text = " ", style = square("focus_color", "#2ec4b6"), tip = "focus point: click to spend it",
        on_click = can and function() change(type_id, "focus_used")(used + 1) end or nil }
    else
      cells[#cells + 1] = { text = " ", dim = true, tip = "spent: click to get it back",
        on_click = can and function() change(type_id, "focus_used")(used - 1) end or nil }
    end
  end
  return { kind = "grid", columns = most + 1, widths = widths, cell_height = SQUARE, items = cells }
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

local function cell(what, text, sub, icon)
  return { text = text, sub = sub, icon = icon, tip = "click: how it adds up", active = look == what, on_click = function() pick(what) end }
end

-- ---- the sheet's tabs (user, Dec 16: like an RPG's character window) ----
-- character, gear, skills, spells, feats, lore, misc; the panel at 1.25x
-- size so it reads at a glance. it opens on the tab used last

local TABS = { "character", "gear", "skills", "spells", "feats", "lore", "misc" }
local sheet_tab = "character"

local function heading(title, description)
  return { kind = "section", title = title, description = description }
end

-- character: hp, the numbers that matter (click one for its math), the
-- attributes, the strikes
local function character_tab(type_id, b, play, can)
  local p = b.proficiencies
  local items = {
    { kind = "text", text = title_of(b), style = "strong" },
    { kind = "text", text = origin_of(b), style = "muted" },
    hp_row(type_id, b, play, can),
    { kind = "grid", columns = 4, items = {
      cell("ac", tostring(ac(b) or "?"), "AC", "shield"),
      cell("perception", signed(check(b, "wis", p.perception)), "perception", "eye"),
      cell("classdc", tostring(10 + check(b, b.keyability, p.classDC)), "class DC"),
      cell("speed", speed(b) .. " ft", "speed"),
    } },
    { kind = "grid", columns = 4, items = {
      cell("fort", signed(check(b, "con", p.fortitude)), "fortitude"),
      cell("ref", signed(check(b, "dex", p.reflex)), "reflex"),
      cell("will", signed(check(b, "wis", p.will)), "will"),
      cell("hp", tostring(max_hp(b)), "max hp", "heart"),
    } } }
  if #b.resistances > 0 then items[#items + 1] = { kind = "text", text = "resists " .. table.concat(b.resistances, ", "), style = "body" } end
  local cells = {}
  for _, k in ipairs(ABILITIES) do
    cells[#cells + 1] = cell("attr:" .. k, k:upper() .. " " .. signed(mod(b.abilities[k])), tostring(b.abilities[k]))
    if k == b.keyability then cells[#cells].icon = "star"; cells[#cells].tip = "key attribute; click: how it adds up" end
  end
  items[#items + 1] = heading("attributes")
  items[#items + 1] = { kind = "grid", columns = 6, items = cells }
  items[#items + 1] = heading("strikes")
  items[#items + 1] = strike_list(b, look, pick)
  return items
end

-- skills as cells: trained ones first, untrained dimmed
local function skills_tab(_, b)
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
  for _, sk in ipairs(list) do
    local c = cell(sk.what, sk.name, signed(sk.value) .. " · " .. (RANK_NAMES[sk.rank] or "?"))
    c.dim = sk.rank == 0
    c.tip = sk.name .. ": click for how it adds up"
    cells[#cells + 1] = c
  end
  return { { kind = "grid", columns = 3, cell_width = 150, items = cells } }
end

-- spells (user, Dec 16; ui spec 4.5): focus spells first, with the focus
-- tracker over them, then each caster with its slot tower (none for a
-- Prepared Caster, whose prepared spells are each used by themselves).
-- every spell a cell, its rank in the grey line, greyed out when it can not
-- be cast; one sort and icon filter for all of them, a saved order (edit:
-- drag), a color and icon per spell; a click pins its details
local SPELL_SORTS = { "name", "icon" }
local CELL_W = 130 -- a spell cell's least width: a wider sheet fits more columns
local ORDINALS = { "1st", "2nd", "3rd", "4th", "5th", "6th", "7th", "8th", "9th", "10th" }
local spell_view = {} -- type id -> { sort, icon } (only how they show here)
local spell_editing = nil -- the type id whose spells are being reordered

local function rank_name(rank) return rank == 0 and "cantrip" or ("rank " .. rank) end

local function slots_left(b, play, caster, rank)
  local per = per_day(b, caster, rank)
  return math.max(0, per - math.min(slots_used(play, caster, rank), per)), per
end

local function focus_left(b, play)
  local most = focus_max(b)
  return math.max(0, most - math.min(play.focus_used or 0, most))
end

-- the spells in groups: { id ("f1", "c1"), order (play.order's and
-- play.used's key), focus or caster, entries = { key, name, rank, sub, out } }
local function spell_groups(b, play)
  local groups = {}
  local fleft = focus_left(b, play)
  for i, f in ipairs(b.focus) do
    local entries = {}
    for _, name in ipairs(f.cantrips) do entries[#entries + 1] = { key = "0:" .. name, name = name, rank = 0, sub = "focus cantrip" } end
    for _, name in ipairs(f.spells) do
      local out = fleft <= 0
      entries[#entries + 1] = { key = "1:" .. name, name = name, rank = 1, sub = "focus spell" .. (out and " · no focus" or ""), out = out }
    end
    groups[#groups + 1] = { id = "f" .. i, order = "focus:" .. f.tradition, focus = f, index = i, entries = entries }
  end
  local pmode = prepared_mode(b, play)
  for ci, c in ipairs(b.casters) do
    local used = type(play.used) == "table" and type(play.used[c.name]) == "table" and play.used[c.name] or {}
    local entries = {}
    for _, e in ipairs(spell_entries(c)) do
      local out, why = false, nil
      if e.rank > 0 then
        if pmode then out, why = used[e.key] == true, "used"
        else out, why = slots_left(b, play, c.name, e.rank) <= 0, "no slots" end
      end
      entries[#entries + 1] = { key = e.key, name = e.name, rank = e.rank, sub = rank_name(e.rank) .. (out and (" · " .. why) or ""), out = out }
    end
    groups[#groups + 1] = { id = "c" .. ci, order = c.name, caster = c, index = ci, entries = entries }
  end
  return groups
end

-- one group's grid: its saved order, then the view's sort and filter; with
-- rank, only that rank's spells (a move among them keeps the rest's places)
local function spell_grid(type_id, play, g, view, editing, rank)
  local by_key, ordered, seen = {}, {}, {}
  for _, e in ipairs(g.entries) do by_key[e.key] = e end
  local saved = type(play.order) == "table" and play.order[g.order]
  for _, k in ipairs(type(saved) == "table" and saved or {}) do
    if by_key[k] and not seen[k] then ordered[#ordered + 1] = by_key[k]; seen[k] = true end
  end
  for _, e in ipairs(g.entries) do if not seen[e.key] then ordered[#ordered + 1] = e end end
  local marks = type(play.marks) == "table" and play.marks or {}
  local shown = {}
  for _, e in ipairs(ordered) do
    local mk = type(marks[e.name]) == "table" and marks[e.name] or {}
    if (rank == nil or e.rank == rank) and (editing or not view.icon or mk.icon == view.icon) then shown[#shown + 1] = { e = e, mk = mk } end
  end
  if not editing and view.sort then
    local icon_rank, pos = {}, {}
    for k, x in ipairs(SPELL_ICONS) do icon_rank[x] = k end
    for k, e in ipairs(ordered) do pos[e.key] = k end
    table.sort(shown, function(x, y)
      local kx, ky = 0, 0
      if view.sort == "icon" then kx, ky = icon_rank[x.mk.icon or ""] or 99, icon_rank[y.mk.icon or ""] or 99 end
      if kx ~= ky then return kx < ky end
      if x.e.name:lower() ~= y.e.name:lower() then return x.e.name:lower() < y.e.name:lower() end
      return pos[x.e.key] < pos[y.e.key]
    end)
  end
  if #shown == 0 then return nil end
  local cells = {}
  for _, x in ipairs(shown) do
    local e, mk = x.e, x.mk
    local what = "spell:" .. g.id .. ":" .. e.key
    local icon = (not e.out) and mk.icon or nil
    cells[#cells + 1] = { text = e.name, sub = e.sub, dim = e.out, fill = (not e.out) and mk.color or nil, tip = e.name,
      style = icon and { icons = { { icon = icon, x = 0.86, y = 0.74, size = 12 } } } or nil,
      active = look == what, on_click = function() pick(what) end }
  end
  local move = nil
  if editing then
    move = function(from, to)
      if from == to then return end
      local keys = {}
      for k, x in ipairs(shown) do keys[k] = x.e.key end
      local moved = table.remove(keys, from)
      if not moved then return end
      table.insert(keys, to, moved)
      -- back into the whole order: this rank's places, in the new order
      local mine, all, n = {}, {}, 0
      for _, k in ipairs(keys) do mine[k] = true end
      for _, e in ipairs(ordered) do
        if mine[e.key] then n = n + 1; all[#all + 1] = keys[n] else all[#all + 1] = e.key end
      end
      spell_op(type_id, "order", { caster = g.order, keys = all })
    end
  end
  return { kind = "grid", columns = 3, cell_width = CELL_W, items = cells, on_move = move }
end

-- one rank's slots: a blue square per slot; a click on a blue one uses one
-- (the rest shift left), on a dim one gives one back
local function slot_row(type_id, b, play, c, rank, can)
  local left, per = slots_left(b, play, c.name, rank)
  if per <= 0 then return nil end
  local cells, widths = {}, {}
  for k = 1, per do
    widths[k] = SQUARE
    if k <= left then
      cells[k] = { text = " ", style = square("slot_color", "#3a86ff"), tip = rank_name(rank) .. " slot: click to use it",
        on_click = can and function() slot_change(type_id, c.name, rank, per - left + 1) end or nil }
    else
      cells[k] = { text = " ", dim = true, tip = "used: click to get it back",
        on_click = can and function() slot_change(type_id, c.name, rank, per - left - 1) end or nil }
    end
  end
  return { kind = "grid", columns = per, widths = widths, cell_height = SQUARE, items = cells }
end

local function spells_tab(type_id, b, play, can)
  local groups = spell_groups(b, play)
  if #groups == 0 then return { { kind = "text", text = "no spells", style = "muted" } } end
  local items = {}
  local function redraw() draw_sheet(type_id) end
  local editing = can and spell_editing == type_id
  if not editing and spell_editing == type_id then spell_editing = nil end
  local view = spell_view[type_id] or {}
  local function set_view(k, v) view[k] = v; spell_view[type_id] = view; redraw() end
  local function caster_line(what, text, sub)
    return { kind = "list", items = { { text = text, sub = sub, tip = "click: how it adds up", active = look == what, on_click = function() pick(what) end } } }
  end
  if can then
    items[#items + 1] = { kind = "row",
      { kind = "button", label = "new day", tip = "daily preparations: every spell slot, prepared spell and focus point back",
        on_click = function() rest_action(type_id, false) end },
      focus_max(b) > 0 and { kind = "button", label = "refocus", tip = "one focus point back",
        on_click = function() rest_action(type_id, true) end } or nil }
  end
  -- focus spells: the tracker over them, in their saved order (no sort)
  local had_focus = false
  for _, g in ipairs(groups) do
    if g.focus then
      local f = g.focus
      if not had_focus then
        items[#items + 1] = heading("focus spells")
        items[#items + 1] = focus_row(type_id, b, play, can)
        had_focus = true
      end
      local m = mod(b.abilities[f.ability]) + prof(b, f.prof) + (f.item or 0)
      local pts = focus_max(b)
      items[#items + 1] = caster_line("focus:" .. g.index, f.tradition .. " focus spells",
        "DC " .. (10 + m) .. " · attack " .. signed(m) .. " · " .. pts .. " focus point" .. (pts == 1 and "" or "s"))
      items[#items + 1] = spell_grid(type_id, play, g, {}, false)
    end
  end
  -- the spells: their own sort, icon filter and edit, then each caster rank
  -- by rank: cantrips, then each rank's slots over its spells
  local casters = {}
  for _, g in ipairs(groups) do if g.caster then casters[#casters + 1] = g end end
  if #casters == 0 then return items end
  if had_focus then items[#items + 1] = { kind = "divider" } end
  items[#items + 1] = heading("spells")
  local count, has = 0, {}
  local marks = type(play.marks) == "table" and play.marks or {}
  for _, g in ipairs(casters) do
    for _, e in ipairs(g.entries) do
      count = count + 1
      local mk = marks[e.name]
      if type(mk) == "table" and mk.icon then has[mk.icon] = true end
    end
  end
  if count > 1 and not editing then
    local row = { kind = "row",
      { kind = "choice", label = "sort", options = SPELL_SORTS, value = view.sort or "", tip = "within each rank, only how they show here; edit changes the order for good",
        on_change = function(v) set_view("sort", view.sort ~= v and v or nil) end } }
    if view.sort or view.icon then
      row[#row + 1] = { kind = "button", label = "✕", style = "quiet", tip = "clear the sort and filter",
        on_click = function() spell_view[type_id] = nil; redraw() end }
    end
    if can then
      row[#row + 1] = { kind = "button", label = "edit", style = "quiet", tip = "drag the spells into a new order within their rank (saved)",
        on_click = function() spell_editing = type_id; spell_view[type_id] = nil; redraw() end }
    end
    items[#items + 1] = row
    local icons = {}
    for _, x in ipairs(SPELL_ICONS) do if has[x] then icons[#icons + 1] = x end end
    if #icons > 0 then
      table.insert(icons, 1, "all")
      items[#items + 1] = { kind = "choice", label = "icon filter", options = icons, value = view.icon or "all",
        on_change = function(v) set_view("icon", v ~= "all" and v or nil) end }
    end
  elseif editing then
    items[#items + 1] = { kind = "row",
      { kind = "text", text = "drag a spell onto another of its rank to move it there", style = "muted" },
      { kind = "button", label = "done", style = "quiet", on_click = function() spell_editing = nil; redraw() end } }
  end
  local pmode = prepared_mode(b, play)
  for _, g in ipairs(casters) do
    local c = g.caster
    local m = mod(b.abilities[c.ability]) + prof(b, c.prof)
    items[#items + 1] = caster_line("caster:" .. g.index, c.name .. ((c.kind ~= "") and (" (" .. c.kind:lower() .. ")") or ""),
      c.tradition:lower() .. " · DC " .. (10 + m) .. " · attack " .. signed(m))
    local any = {}
    for _, e in ipairs(g.entries) do any[e.rank] = true end
    for rank = 0, 10 do
      local per = rank > 0 and per_day(b, c.name, rank) or 0
      local slots = not pmode and per > 0
      if any[rank] or slots then
        local label = rank == 0 and "cantrips" or rank_name(rank)
        if slots then label = label .. " · " .. slots_left(b, play, c.name, rank) .. " of " .. per .. " slots left" end
        items[#items + 1] = { kind = "text", text = label, style = "label" }
        if slots then items[#items + 1] = slot_row(type_id, b, play, c, rank, can) end
        items[#items + 1] = spell_grid(type_id, play, g, view, editing, rank)
          or (any[rank] and { kind = "text", text = "no spell has that", style = "muted" } or nil)
      end
    end
    local book = {}
    if #(c.prepared or {}) > 0 then
      for _, lvl in ipairs(c.spells or {}) do
        for _, name in ipairs(lvl.list) do book[#book + 1] = { text = name, sub = rank_name(lvl.level or 0), tip = name } end
      end
    end
    if #book > 0 then
      items[#items + 1] = { kind = "text", text = "spellbook", style = "label" }
      items[#items + 1] = { kind = "grid", columns = 3, cell_width = CELL_W, items = book }
    end
  end
  return items
end

local function spell_footer(type_id, b, play, what)
  local gid, key = what:match("^spell:(%w+):(.+)$")
  local g, e
  for _, x in ipairs(spell_groups(b, play)) do
    if x.id == gid then
      g = x
      for _, y in ipairs(x.entries) do if y.key == key then e = y end end
    end
  end
  if not e then return nil end
  local can = editable(type_id)
  local pmode = prepared_mode(b, play)
  local desc, left
  if g.focus then
    desc = (e.rank == 0 and "focus cantrip" or "focus spell") .. " · " .. g.focus.tradition
    if e.rank > 0 then left = focus_left(b, play); desc = desc .. " · " .. left .. " focus point" .. (left == 1 and "" or "s") .. " left" end
  else
    local c = g.caster
    desc = rank_name(e.rank) .. " · " .. c.tradition:lower() .. " · " .. c.name
    if e.rank > 0 and not pmode then left = slots_left(b, play, c.name, e.rank); desc = desc .. " · " .. left .. " slots left today" end
  end
  local items = { { kind = "section", title = e.name, description = desc },
    { kind = "text", text = "no description yet: spell details come later.", style = "hint" } }
  if not can then return items end
  local act = { kind = "row" }
  if e.rank > 0 and g.caster and pmode then
    local used = type(play.used) == "table" and type(play.used[g.order]) == "table" and play.used[g.order][key] == true
    act[#act + 1] = { kind = "toggle", label = "used", value = used, tip = "cast today: a prepared spell is cast once. a new day resets it",
      on_change = function(v) spell_op(type_id, "used", { caster = g.order, key = key, value = v }) end }
  elseif e.rank > 0 then
    local what_spent = g.focus and "a focus point" or ("one " .. rank_name(e.rank) .. " slot")
    if left > 0 then
      act[#act + 1] = { kind = "button", label = "cast", style = "primary", tip = "spends " .. what_spent, on_click = function()
        if g.focus then change(type_id, "focus_used")((play.focus_used or 0) + 1)
        else slot_change(type_id, g.caster.name, e.rank, per_day(b, g.caster.name, e.rank) - left + 1) end
      end }
    else
      act[#act + 1] = { kind = "text", text = g.focus and "no focus points left: refocus" or ("no " .. rank_name(e.rank) .. " slots left: it can not be cast"), style = "muted" }
    end
  end
  act[#act + 1] = { kind = "button", label = "done", style = "quiet", on_click = function() look = nil; draw_sheet(type_id) end }
  items[#items + 1] = act
  local mk = type(play.marks) == "table" and type(play.marks[e.name]) == "table" and play.marks[e.name] or {}
  local icons = { "none" }
  for _, x in ipairs(SPELL_ICONS) do icons[#icons + 1] = x end
  items[#items + 1] = { kind = "row",
    { kind = "color", label = "color", value = mk.color, clearable = true,
      on_change = function(v) spell_op(type_id, "mark", { name = e.name, color = v, icon = mk.icon or "" }) end },
    { kind = "choice", style = "dropdown", label = "icon", options = icons, value = mk.icon or "none",
      on_change = function(v) spell_op(type_id, "mark", { name = e.name, color = mk.color or "", icon = v ~= "none" and v or "" }) end } }
  return items
end

local function feats_tab(_, b)
  if #b.feats == 0 and #b.specials == 0 then return { { kind = "text", text = "no feats", style = "muted" } } end
  local items = {}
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
  if #list > 0 then items[#items + 1] = heading("feats"); items[#items + 1] = { kind = "list", items = list } end
  if #b.specials > 0 then
    local sp = {}
    for _, x in ipairs(b.specials) do if x ~= "" then sp[#sp + 1] = x end end
    local list = {}
    for _, x in ipairs(sp) do list[#list + 1] = { text = x } end
    items[#items + 1] = heading("features")
    items[#items + 1] = { kind = "list", items = list }
  end
  return items
end

-- gear, as Pathbuilder has it (it keeps the gear: this is the last import's)
local function gear_tab(_, b)
  local items = { { kind = "text", text = "as of the last import", style = "muted" } }
  local list = {}
  for _, a in ipairs(b.armor) do
    local sub = {}
    if a.worn then sub[#sub + 1] = "worn" end
    if (a.pot or 0) > 0 then sub[#sub + 1] = "+" .. a.pot end
    if (a.res or "") ~= "" then sub[#sub + 1] = a.res end
    for _, r in ipairs(a.runes) do sub[#sub + 1] = r end
    list[#list + 1] = { text = a.name, sub = #sub > 0 and table.concat(sub, " · ") or nil }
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
    items[#items + 1] = heading("companions")
    items[#items + 1] = { kind = "text", text = table.concat(names, ", "), style = "body" }
  end
  return items
end

-- lore: who they are (ancestry, background, deity, languages)
local function lore_tab(_, b)
  local lines = {}
  local function add(label, v) if v and v ~= "" and v ~= "Not set" then lines[#lines + 1] = { text = v, sub = label } end end
  add("ancestry", b.ancestry); add("heritage", b.heritage); add("background", b.background)
  add("size", b.size); add("deity", b.deity); add("alignment", b.alignment); add("gender", b.gender); add("age", b.age)
  local items = { { kind = "list", items = lines, empty = "nothing set in Pathbuilder" } }
  if #b.languages > 0 then
    items[#items + 1] = heading("languages")
    items[#items + 1] = { kind = "text", text = table.concat(b.languages, ", "), style = "body" }
  end
  return items
end

-- misc: Pathbuilder and the sheet's own options
local function misc_tab(type_id, b, play, can)
  if not can then return {} end
  local items = { heading("Pathbuilder"),
    { kind = "text", text = "after a level up or new gear in Pathbuilder, export it again and import it here. hp, focus and spells used are kept.", style = "hint" } }
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "import again", on_click = function() import(type_id) end },
    dm.is_dm() and { kind = "button", label = "forget", style = "danger", tip = "the pawn type keeps nothing of this character",
      on_click = function() dm.campaign.edit("forget " .. b.name, function(d) d.characters[type_id] = nil end) end } or nil }
  if #b.casters > 0 then
    items[#items + 1] = heading("spells")
    items[#items + 1] = { kind = "toggle", label = "Prepared Caster", value = prepared_mode(b, play),
      tip = "no spell slots: each prepared spell is cast once, then used until a new day",
      on_change = function(v) spell_op(type_id, "prepared", { value = v }) end }
  end
  return items
end

local TAB_PARTS = { character = character_tab, gear = gear_tab, skills = skills_tab, spells = spells_tab, feats = feats_tab, lore = lore_tab, misc = misc_tab }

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
  -- the tabs this character has: spells only for a caster or focus spells,
  -- misc only for who may change it. the last used, or character
  local tabs, tab = {}, "character"
  for _, t in ipairs(TABS) do
    if (t ~= "spells" or #b.casters > 0 or #b.focus > 0) and (t ~= "misc" or can) then
      tabs[#tabs + 1] = t
      if t == sheet_tab then tab = t end
    end
  end
  sheet.header { { kind = "choice", options = tabs, value = tab, on_change = function(v)
    if v == "" then return end
    sheet_tab = v
    look = nil
    draw_sheet(type_id)
  end } }
  sheet.set(TAB_PARTS[tab](type_id, b, play, can))
  local foot = nil
  if look and look:match("^spell:") then foot = spell_footer(type_id, b, play, look)
  elseif look then foot = math_footer(b, look) end
  if not foot then look = nil end
  sheet.footer(foot)
end

local function open_sheet(type_id)
  sheet = sheet or dm.panel { id = "sheet", title = "character", width = 680, scale = 1.25 }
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

dm.on("setting_changed", function()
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

-- ---- the pathfinder menu (the DM's bar button) ----
-- everyone's new day and refocus, and Pathfinder's conditions as statuses

-- the conditions (player core names). numbered: a value (frightened 2);
-- drops: it goes down one at the end of each turn. all last until removed
local CONDITIONS = {
  { "Blinded", "#5a5a6e" }, { "Clumsy", "#e0a040", true }, { "Concealed", "#8aa0b8" }, { "Confused", "#c060d0" },
  { "Controlled", "#9050c0" }, { "Dazzled", "#f0e070" }, { "Deafened", "#7a7a8a" }, { "Doomed", "#401020", true },
  { "Drained", "#a03040", true }, { "Dying", "#e02020", true }, { "Encumbered", "#8a6a40" }, { "Enfeebled", "#c08040", true },
  { "Fascinated", "#e070c0" }, { "Fatigued", "#808060" }, { "Fleeing", "#f0a0a0" }, { "Frightened", "#b050e0", true, true },
  { "Grabbed", "#d08030" }, { "Hidden", "#506070" }, { "Immobilized", "#a07050" }, { "Invisible", "#c0d8f0" },
  { "Off-Guard", "#f0c040" }, { "Paralyzed", "#60a0e0" }, { "Petrified", "#909090" }, { "Prone", "#c0a070" },
  { "Quickened", "#50d080" }, { "Restrained", "#b06030" }, { "Sickened", "#80b040", true }, { "Slowed", "#4080c0", true },
  { "Stunned", "#f0f050", true }, { "Stupefied", "#9080d0", true }, { "Unconscious", "#303040" }, { "Undetected", "#405060" },
  { "Wounded", "#c04050", true },
}

local menu = dm.is_dm() and dm.panel { id = "menu", title = "pathfinder", width = 340 } or nil
local replacing = nil -- the names that already exist, while asking

local function all_characters()
  local ids = {}
  for id in pairs(dm.campaign.data().characters or {}) do ids[#ids + 1] = id end
  table.sort(ids)
  return ids
end

local function add_conditions()
  local list = {}
  for _, c in ipairs(CONDITIONS) do
    list[#list + 1] = { name = c[1], color = c[2], thickness = 3, turns = -1, numbered = c[3] or false, drops = c[4] or false }
  end
  local n = dm.campaign.set_statuses(list, "pathfinder conditions")
  if n then dm.status("added " .. n .. " pathfinder conditions to the statuses") end
end

local draw_menu
draw_menu = function()
  if not menu then return end
  local ids = all_characters()
  local items = {
    { kind = "section", title = "everyone", description = #ids .. (#ids == 1 and " character" or " characters") },
    { kind = "row",
      { kind = "button", label = "new day", style = "primary", tip = "daily preparations: every character's spell slots and focus points back",
        on_click = function() if #ids > 0 then rest(ids, false, "pathfinder: a new day for everyone") end end },
      { kind = "button", label = "refocus", tip = "every character gets one focus point back",
        on_click = function() if #ids > 0 then rest(ids, true, "pathfinder: everyone refocuses") end end } },
    { kind = "section", title = "conditions", description = "Pathfinder's conditions as pawn statuses" },
  }
  if replacing then
    items[#items + 1] = { kind = "text", text = "these statuses already exist and would be replaced: " .. table.concat(replacing, ", ") .. ". pawns keep them.", style = "body" }
    items[#items + 1] = { kind = "row",
      { kind = "button", label = "replace " .. #replacing, style = "danger", on_click = function() replacing = nil; add_conditions(); draw_menu() end },
      { kind = "button", label = "cancel", on_click = function() replacing = nil; draw_menu() end } }
  else
    items[#items + 1] = { kind = "text", text = "frightened, clumsy, sickened and the other numbered ones get their number; frightened drops one each turn.", style = "hint" }
    items[#items + 1] = { kind = "button", label = "add Pathfinder conditions", on_click = function()
      local have = {}
      for _, s in ipairs(dm.campaign.statuses()) do have[s.name:lower()] = s.name end
      local clash = {}
      for _, c in ipairs(CONDITIONS) do if have[c[1]:lower()] then clash[#clash + 1] = have[c[1]:lower()] end end
      if #clash > 0 then replacing = clash; draw_menu() else add_conditions() end
    end }
  end
  menu.set(items)
end

if menu then
  dm.bar.button { id = "pathfinder", label = "pathfinder", tip = "everyone's new day and refocus, Pathfinder's conditions", on_click = function()
    replacing = nil
    menu.toggle(); draw_menu()
  end }
  dm.on("map_changed", function() if menu.shown() then draw_menu() end end)
end
