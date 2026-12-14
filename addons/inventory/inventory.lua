-- inventory: what pawns carry (agent/barrowmaze.md "the design").
--
-- a holder is one character's or pawn's things: items, money and their
-- total weight. no rules here: other addons (barrowmaze, equipment) read a
-- holder and work out what it means (carry limits, attacks, AC).
--
-- where holders are kept:
--   a hero (one of a kind) in the campaign, under "t:<pawn type id>", so it
--   keeps its things on every map and when it is put down again
--   any other pawn in its map, under "p:<pawn id>" (a goblin's pouch)
--   a Player's where players see it; everyone else's under "dm"
-- holder: { items = { { id, item, name, qty, group, weight, cost, note } },
--           money = { gp = 12 }, next = 3 }
--   item: the catalog entry's id; name: kept too, for an item not in the
--   catalog (or no longer). weight / cost left out are the catalog's.
--
-- campaign data: config { currencies, coins_per_weight, groups, unit },
--   catalog { [id] = { name, weight, cost, kind, stats } }, catalog_next,
--   holders / dm.holders.
-- the catalog is the DM's alone: no items until the DM adds them (user: none
-- built in). names are unique (capitals, spaces and punctuation aside).
-- a ruleset addon says what a kind's stats are (item_fields), so the DM's
-- editor can show them; the stats mean nothing here.
local dm = ...

-- groups: equipped (what a character has on and uses: it counts for AC and
-- attacks), gear (carried, on standby), loot (valuables to sell)
local DEFAULT_CONFIG = { currencies = { "gp" }, coins_per_weight = 100, groups = { "equipped", "gear", "loot" }, equipped = "equipped", unit = "lb" }

local fields_of = {} -- kind -> { { key, label, type, options } } (item_fields)

local function copy(t)
  if type(t) ~= "table" then return t end
  local c = {}
  for k, v in pairs(t) do c[k] = copy(v) end
  return c
end

local function config()
  local c = copy((dm.campaign.data().config) or {})
  for k, v in pairs(DEFAULT_CONFIG) do if c[k] == nil then c[k] = copy(v) end end
  return c
end

-- ---- the catalog ----

-- names compared with capitals, spaces and punctuation not mattering ("rope
-- hemp 50ft" is "Rope, hemp (50 ft.)")
local function simple(s) return (s:lower():gsub("[^%w]", "")) end
local function trim(s) return (tostring(s or ""):match("^%s*(.-)%s*$")) end

local function catalog_of(d) return (d or dm.campaign.data()).catalog or {} end

-- the entry with a name, and its id
local function by_name(cat, name)
  if type(name) ~= "string" then return nil end
  local want = simple(name)
  if want == "" then return nil end
  for id, e in pairs(cat) do
    if type(e) == "table" and type(e.name) == "string" and simple(e.name) == want then return e, id end
  end
end

-- a carried item's entry: by its id, else by its name (older data, imports)
local function entry_of(cat, it)
  if it.item and cat[it.item] then return cat[it.item], it.item end
  return by_name(cat, it.name)
end

-- an entry by name: the entry, its name as the catalog spells it, its id
local function lookup(name)
  local e, id = by_name(catalog_of(), name)
  if e then return e, e.name, id end
end

local function catalog_names()
  local names = {}
  for _, e in pairs(catalog_of()) do if type(e) == "table" and e.name then names[#names + 1] = e.name end end
  table.sort(names, function(a, b) return a:lower() < b:lower() end)
  return names
end

-- ---- holders: whose, and where they are kept ----

local function key_of(p) return p.hero and ("t:" .. p.template) or ("p:" .. p.id) end

local function find_type(id)
  for _, t in ipairs(dm.campaign.pawn_types()) do if t.id == id then return t end end
end

local function find_pawn(id)
  for _, p in ipairs(dm.map.pawns()) do if p.id == id then return p end end
end

-- who a key belongs to: { key, name, side, campaign (true: kept in the campaign) }
local function owner(key)
  if type(key) ~= "string" then return nil end
  local kind, id = key:match("^([tp]):(.+)$")
  if kind == "t" then
    local t = find_type(id)
    if t then return { key = key, name = t.name, side = t.side, campaign = true } end
  elseif kind == "p" then
    local p = find_pawn(id)
    if p then return { key = key, name = p.name, side = p.side, campaign = false, hidden = p.hidden } end
  end
end

local function store(root, o)
  if o.side == "Player" then return root.holders end
  return root.dm and root.dm.holders
end

-- an item in a group the config does not have (an old one) is in gear, or
-- the first group
local function group_of(it, cfg)
  for _, g in ipairs(cfg.groups) do if g == it.group then return g end end
  for _, g in ipairs(cfg.groups) do if g == "gear" then return g end end
  return cfg.groups[1]
end

-- where an unequipped item goes: gear, or the first group that is not the equipped one
local function standby_group(cfg)
  for _, g in ipairs(cfg.groups) do if g == "gear" then return g end end
  for _, g in ipairs(cfg.groups) do if g ~= cfg.equipped then return g end end
  return cfg.groups[1]
end

local function raw_holder(o)
  local root = o.campaign and dm.campaign.data() or dm.map.data()
  local s = store(root, o)
  return (s and s[o.key]) or { items = {}, money = {} }
end

-- the holder with each item's catalog weight, cost, kind and stats filled in
local function holder(key)
  local o = owner(key)
  if not o then return nil end
  local h = raw_holder(o)
  local cfg = config()
  local cat = catalog_of()
  local items, weight = {}, 0
  for _, it in ipairs(h.items or {}) do
    local e, eid = entry_of(cat, it)
    e = e or {}
    local r = {
      id = it.id, item = eid, name = e.name or it.name or "?", qty = it.qty or 1, group = group_of(it, cfg), note = it.note,
      weight = it.weight or e.weight or 0, cost = it.cost or e.cost or 0,
      kind = e.kind or "item", stats = copy(e.stats), known = eid ~= nil,
      own_weight = it.weight ~= nil, own_cost = it.cost ~= nil,
    }
    r.equipped = r.group == cfg.equipped
    items[#items + 1] = r
    weight = weight + r.qty * r.weight
  end
  local money, coins = {}, 0
  for _, cur in ipairs(cfg.currencies) do
    money[cur] = (h.money and h.money[cur]) or 0
    coins = coins + money[cur]
  end
  if (cfg.coins_per_weight or 0) > 0 then weight = weight + math.floor(coins / cfg.coins_per_weight) end
  return { key = key, name = o.name, side = o.side, items = items, money = money, weight = weight,
           item_weight = weight - ((cfg.coins_per_weight or 0) > 0 and math.floor(coins / cfg.coins_per_weight) or 0), unit = cfg.unit }
end

-- ---- changes (the DM's copy makes them; a player's go through the DM) ----

local function edit_holder(o, step, change)
  local function apply(root)
    local s
    if o.side == "Player" then root.holders = root.holders or {}; s = root.holders
    else root.dm = root.dm or {}; root.dm.holders = root.dm.holders or {}; s = root.dm.holders end
    local h = s[o.key] or { items = {}, money = {} }
    h.items = h.items or {}
    h.money = h.money or {}
    change(h)
    s[o.key] = h
  end
  if o.campaign then return dm.campaign.edit(step, apply) end
  return dm.map.edit(step, apply)
end

local function item_index(h, id)
  for i, it in ipairs(h.items) do if it.id == id then return i end end
end

local FIELDS = { qty = "number", weight = "number", cost = "number", note = "string", name = "string", group = "string" }

-- the changes, by name: each checks its own arguments. who: a player's name
local ops = {}

function ops.add(o, a, who)
  -- a catalog item by its id, or a name (the catalog's item of that name, or
  -- a thing of its own)
  local cat = catalog_of()
  local e, eid
  if type(a.item) == "string" and cat[a.item] then e, eid = cat[a.item], a.item
  else e, eid = by_name(cat, a.name) end
  if e then a.name = e.name end
  if type(a.name) ~= "string" or trim(a.name) == "" then return false, "an item needs a name" end
  a.name = trim(a.name)
  local qty = type(a.qty) == "number" and math.max(1, a.qty) or 1
  edit_holder(o, (who and (who .. ": ") or "") .. o.name .. " gets " .. (qty > 1 and (qty .. " x ") or "") .. a.name, function(h)
    h.next = (h.next or #h.items) + 1
    h.items[#h.items + 1] = {
      id = h.next, item = eid, name = a.name, qty = qty ~= 1 and qty or nil,
      group = type(a.group) == "string" and a.group or nil, note = type(a.note) == "string" and a.note or nil,
      weight = type(a.weight) == "number" and a.weight or nil, cost = type(a.cost) == "number" and a.cost or nil,
    }
  end)
  return true
end

function ops.set(o, a, who)
  if not FIELDS[a.field] then return false, "it can not change that" end
  local v = a.value
  if v ~= nil and type(v) ~= FIELDS[a.field] then return false, a.field .. " must be a " .. FIELDS[a.field] end
  local h = raw_holder(o)
  local i = item_index(h, a.id)
  if not i then return false, "that item is gone" end
  if a.field == "qty" and v and v <= 0 then return ops.remove(o, a, who) end
  if a.field == "name" and (v == nil or v == "") then return false, "an item needs a name" end
  if a.field == "group" then
    local known = false
    for _, g in ipairs(config().groups) do if g == v then known = true end end
    if not known then return false, "no group " .. tostring(v) end
  end
  local name = h.items[i].name
  local labels = { cost = "value", qty = "count" }
  local step = (who and (who .. ": ") or "") .. o.name
    .. (a.field == "group" and (" moves " .. name .. " to " .. v) or ("'s " .. name .. " " .. (labels[a.field] or a.field) .. " " .. tostring(v == nil and "from the catalog" or v)))
  edit_holder(o, step, function(h2)
    local j = item_index(h2, a.id)
    if j then h2.items[j][a.field] = v end
  end)
  return true
end

function ops.remove(o, a, who)
  local h = raw_holder(o)
  local i = item_index(h, a.id)
  if not i then return false, "that item is gone" end
  edit_holder(o, (who and (who .. ": ") or "") .. o.name .. " drops " .. h.items[i].name, function(h2)
    local j = item_index(h2, a.id)
    if j then table.remove(h2.items, j) end
  end)
  return true
end

function ops.money(o, a, who)
  local cfg = config()
  local known = false
  for _, c in ipairs(cfg.currencies) do if c == a.currency then known = true end end
  if not known then return false, "no currency " .. tostring(a.currency) end
  if type(a.value) ~= "number" then return false, "money is a number" end
  local v = math.max(0, a.value)
  edit_holder(o, (who and (who .. ": ") or "") .. o.name .. "'s " .. a.currency .. " " .. v, function(h) h.money[a.currency] = v end)
  return true
end

-- gives an item (or some of a stack) to another holder: one step each side
function ops.give(o, a, who)
  local to = owner(a.to)
  if not to then return false, "who to?" end
  if to.key == o.key then return false, "it already has it" end
  if who and to.side ~= "Player" then return false, "players can only give to players' characters" end
  local h = raw_holder(o)
  local i = item_index(h, a.id)
  if not i then return false, "that item is gone" end
  local it = copy(h.items[i])
  local have = it.qty or 1
  local n = type(a.qty) == "number" and math.max(1, math.min(a.qty, have)) or have
  local step = (who and (who .. ": ") or "") .. o.name .. " gives " .. (n > 1 and (n .. " x ") or "") .. it.name .. " to " .. to.name
  edit_holder(o, step, function(h2)
    local j = item_index(h2, a.id)
    if not j then return end
    if n >= (h2.items[j].qty or 1) then table.remove(h2.items, j)
    else h2.items[j].qty = (h2.items[j].qty or 1) - n end
  end)
  edit_holder(to, step, function(h2)
    h2.next = (h2.next or #h2.items) + 1
    it.id = h2.next
    it.qty = n ~= 1 and n or nil
    h2.items[#h2.items + 1] = it
  end)
  return true
end

-- runs a change: the DM's copy at once, a player's sent to the DM
local function change(op, key, a)
  a = a or {}
  local o = owner(key)
  if not o then return false, "whose?" end
  if dm.is_dm() then return ops[op](o, a) end
  if o.side ~= "Player" then return false, "that is not a player's" end
  a.op, a.key = op, key
  if dm.send("change", a) then return true end
  return false, "not joined"
end

dm.on("player_action", function(player, action, a)
  if action ~= "change" or not ops[a.op] then return false, "it has no action " .. tostring(a.op or action) end
  local o = owner(a.key)
  if not o or o.hidden then return false, "whose?" end
  if o.side ~= "Player" then return false, "that is not a player's" end
  return ops[a.op](o, a, player)
end)

-- ---- the catalog's changes (the DM's) ----

local function catalog_list()
  local out = {}
  for id, e in pairs(catalog_of()) do
    if type(e) == "table" and e.name then
      out[#out + 1] = { id = id, name = e.name, weight = e.weight or 0, cost = e.cost or 0, kind = e.kind or "item", stats = copy(e.stats) }
    end
  end
  table.sort(out, function(a, b) return a.name:lower() < b.name:lower() end)
  return out
end

local function clean_entry(entry, base)
  local e = copy(base or {})
  if entry.name ~= nil then e.name = trim(entry.name) end
  if type(entry.weight) == "number" then e.weight = math.max(0, entry.weight) end
  if type(entry.cost) == "number" then e.cost = math.max(0, entry.cost) end
  if type(entry.kind) == "string" and entry.kind ~= "" then e.kind = entry.kind end
  if type(entry.stats) == "table" then e.stats = copy(entry.stats) end
  e.kind = e.kind or "item"
  return e
end

local function new_id(c)
  local n = (c.catalog_next or 0) + 1
  while c.catalog["c" .. n] do n = n + 1 end
  c.catalog_next = n
  return "c" .. n
end

local DUPLICATE = "An item with this name already exists"
local add_catalog, add_catalog_many, set_catalog, remove_catalog

add_catalog = function(entry, step)
  if not dm.is_dm() then return nil, "only the DM changes the catalog" end
  if type(entry) ~= "table" then return nil, "not an item" end
  local e = clean_entry(entry)
  if (e.name or "") == "" then return nil, "an item needs a name" end
  if by_name(catalog_of(), e.name) then return nil, DUPLICATE end
  local id
  dm.campaign.edit(step or ("catalog: add " .. e.name), function(c)
    c.catalog = c.catalog or {}
    id = new_id(c)
    c.catalog[id] = e
  end)
  return id
end

add_catalog_many = function(list, step)
  if not dm.is_dm() or type(list) ~= "table" then return 0 end
  local n = 0
  dm.campaign.edit(step or "catalog: add items", function(c)
    c.catalog = c.catalog or {}
    for _, entry in ipairs(list) do
      local e = type(entry) == "table" and clean_entry(entry) or nil
      if e and (e.name or "") ~= "" and not by_name(c.catalog, e.name) then
        c.catalog[new_id(c)] = e
        n = n + 1
      end
    end
  end)
  return n
end

set_catalog = function(id, entry, step)
  if not dm.is_dm() then return false, "only the DM changes the catalog" end
  local cat = catalog_of()
  if type(id) ~= "string" or not cat[id] or type(entry) ~= "table" then return false, "that item is gone" end
  local e = clean_entry(entry, cat[id])
  if (e.name or "") == "" then return false, "an item needs a name" end
  local _, other = by_name(cat, e.name)
  if other and other ~= id then return false, DUPLICATE end
  dm.campaign.edit(step or ("catalog: " .. e.name), function(c) c.catalog[id] = e end)
  return true
end

-- the holders that have an entry (the campaign's, and this map's)
local function holders_with(id)
  local out = {}
  local function scan(s)
    for key, h in pairs(s or {}) do
      for _, it in ipairs(h.items or {}) do
        if it.item == id then
          local o = owner(key)
          out[#out + 1] = o and o.name or key
          break
        end
      end
    end
  end
  local d, m = dm.campaign.data(), dm.map.data()
  scan(d.holders); scan(d.dm and d.dm.holders); scan(m.holders); scan(m.dm and m.dm.holders)
  table.sort(out)
  return out
end

remove_catalog = function(id, step)
  if not dm.is_dm() then return false, "only the DM changes the catalog" end
  local e = catalog_of()[id]
  if not e then return false, "that item is gone" end
  -- whoever has it keeps it, with the catalog's name, weight and value
  local function keep(root)
    local function each(s)
      for _, h in pairs(s or {}) do
        for _, it in ipairs(h.items or {}) do
          if it.item == id then
            it.item = nil
            it.name = e.name
            it.weight = it.weight or e.weight
            it.cost = it.cost or e.cost
          end
        end
      end
    end
    each(root.holders)
    each(root.dm and root.dm.holders)
  end
  local label = step or ("catalog: remove " .. e.name)
  dm.campaign.edit(label, function(c) c.catalog[id] = nil; keep(c) end)
  local m = dm.map.data()
  local on_map = false
  for _, s in ipairs({ m.holders or {}, (m.dm and m.dm.holders) or {} }) do
    for _, h in pairs(s) do for _, it in ipairs(h.items or {}) do if it.item == id then on_map = true end end end
  end
  if on_map then dm.map.edit(label, keep) end
  return true
end

-- older campaigns: a catalog by name, and items by name. once, the DM's copy
-- gives each entry an id (items find theirs by name, then keep it)
local function migrate()
  if not dm.is_dm() then return end
  local cat = dm.campaign.data().catalog
  if not cat then return end
  local old = false
  for _, e in pairs(cat) do if type(e) == "table" and e.name == nil then old = true end end
  if not old then return end
  dm.campaign.edit("inventory: catalog items get ids", function(c)
    local was = c.catalog
    c.catalog = {}
    for k, e in pairs(was) do
      if type(e) == "table" and e.name == nil then e.name = k end
      c.catalog[new_id(c)] = e
    end
  end)
end

-- ---- what other addons use ----

dm.provide {
  -- a pawn's holder key ("t:<type>" for a hero, "p:<pawn>" otherwise)
  key_of = function(p) return key_of(p) end,
  key_of_type = function(type_id) return "t:" .. type_id end,
  -- a holder: { key, name, side, items (catalog filled in), money, weight, item_weight, unit }
  holder = function(key) return holder(key) end,
  config = function() return config() end,
  lookup = function(name) return lookup(name) end,
  catalog = function() return catalog_names() end,
  -- every catalog entry: { { id, name, weight, cost, kind, stats } }, by name
  catalog_items = function() return catalog_list() end,
  -- the DM: a new catalog entry { name, weight, cost, kind, stats }: its id,
  -- or nil and why (a name already there)
  add_catalog_item = function(entry, step) return add_catalog(entry, step) end,
  -- the DM: many at once, one step (an import); names already there are
  -- skipped. how many were added
  add_catalog_items = function(list, step) return add_catalog_many(list, step) end,
  -- the DM: change an entry (the fields given)
  set_catalog_item = function(id, entry, step) return set_catalog(id, entry, step) end,
  -- the DM: remove an entry; whoever has it keeps it as a thing of its own
  remove_catalog_item = function(id, step) return remove_catalog(id, step) end,
  -- a ruleset: a kind of item and its stats, for the DM's editor:
  -- fields = { { key, label, type = "text" | "number" | "choice" | "optional number", options } }
  item_fields = function(kind, fields)
    if type(kind) ~= "string" or type(fields) ~= "table" then return false end
    fields_of[kind] = fields
    return true
  end,
  -- the DM: campaign config (currencies, coins_per_weight, groups, unit)
  set_config = function(cfg, step)
    if not dm.is_dm() then return false end
    dm.campaign.edit(step or "inventory rules", function(c)
      c.config = c.config or {}
      for k, v in pairs(cfg) do c.config[k] = v end
    end)
    return true
  end,
  -- the group an item leaves the equipped one for
  standby_group = function() return standby_group(config()) end,
  add = function(key, item) return change("add", key, item) end,
  set = function(key, id, field, value) return change("set", key, { id = id, field = field, value = value }) end,
  remove = function(key, id) return change("remove", key, { id = id }) end,
  set_money = function(key, currency, value) return change("money", key, { currency = currency, value = value }) end,
  give = function(key, id, to, qty) return change("give", key, { id = id, to = to, qty = qty }) end,
  -- the DM: many heroes' things at once, one step (an import).
  -- holders: { [type id] = { items = { { name, qty, group, weight, cost, note } }, money = {} } }
  -- every item in a group of these pawn types' things, taken away as one
  -- undo step (the DM's), with each one's weight and value: { type_id, name,
  -- qty, weight, cost } (weight and cost for all of them, not each)
  take_group = function(type_ids, group, step)
    if not dm.is_dm() then return nil end
    local taken = {}
    for _, type_id in ipairs(type_ids) do
      local h = holder("t:" .. type_id)
      for _, it in ipairs(h and h.items or {}) do
        if it.group == group then
          taken[#taken + 1] = { type_id = type_id, id = it.id, name = it.name, qty = it.qty, weight = it.qty * it.weight, cost = it.qty * it.cost }
        end
      end
    end
    if #taken == 0 then return taken end
    dm.campaign.edit(step or ("take the " .. group), function(c)
      for _, t in ipairs(taken) do
        local s = (c.holders and c.holders["t:" .. t.type_id]) or (c.dm and c.dm.holders and c.dm.holders["t:" .. t.type_id])
        if s and s.items then
          for i = #s.items, 1, -1 do if s.items[i].id == t.id then table.remove(s.items, i) end end
        end
      end
    end)
    for _, t in ipairs(taken) do t.id = nil end
    return taken
  end,
  import = function(holders, step)
    if not dm.is_dm() then return false end
    dm.campaign.edit(step or "import inventories", function(c)
      for type_id, h in pairs(holders) do
        local t = find_type(type_id)
        if t then
          local o = { key = "t:" .. type_id, side = t.side }
          local s
          if o.side == "Player" then c.holders = c.holders or {}; s = c.holders
          else c.dm = c.dm or {}; c.dm.holders = c.dm.holders or {}; s = c.dm.holders end
          local items = {}
          local cat = c.catalog or {}
          for i, it in ipairs(h.items or {}) do
            local e, eid = by_name(cat, it.name)
            items[i] = { id = i, item = eid, name = e and e.name or it.name, qty = (it.qty or 1) ~= 1 and it.qty or nil, group = it.group,
                         weight = it.weight, cost = it.cost, note = it.note }
          end
          s[o.key] = { items = items, money = h.money or {}, next = #items }
        end
      end
    end)
    return true
  end,
}

-- ---- what people see ----

local function fmt(n)
  if n == math.floor(n) then return tostring(math.floor(n)) end
  local s = string.format("%.2f", n):gsub("0+$", ""):gsub("%.$", "")
  return s
end



local function editable(o)
  return o and (dm.is_dm() or o.side == "Player")
end

local function money_text(h, cfg)
  local parts = {}
  for _, cur in ipairs(cfg.currencies) do parts[#parts + 1] = fmt(h.money[cur] or 0) .. " " .. cur end
  return table.concat(parts, " · ")
end

-- the other holders things can be given to: heroes (players: Player ones)
local function give_targets(key)
  local list = {}
  for _, t in ipairs(dm.campaign.pawn_types()) do
    local k = "t:" .. t.id
    if t.hero and k ~= key and (dm.is_dm() or t.side == "Player") then list[#list + 1] = { key = k, name = t.name } end
  end
  table.sort(list, function(a, b) return a.name < b.name end)
  return list
end

-- one inventory window and one add-item window, each showing one holder's
-- things: clicking another pawn switches them to it (user)
local panel, panel_key
local adder, adder_key
local picked = {}  -- key -> the item id whose details show
local forms = {}   -- key -> { group, name, qty, weight, cost } being added

local function report(ok, why) if not ok and why then dm.status("inventory: " .. why, "warning") end end

local draw_panel, draw_adder

-- ---- adding an item: its own small panel, where it goes first ----

local function adder_content(key)
  local o = owner(key)
  if not o or not editable(o) then return nil end
  local cfg = config()
  local f = forms[key]
  local items = {
    { kind = "choice", label = "add to", options = cfg.groups, value = f.group,
      on_change = function(g) f.group = g; draw_adder(key) end },
    { kind = "textbox", label = "item", placeholder = "type a name, pick one or press enter", suggestions = catalog_names(), value = f.name or "",
      on_change = function(name)
        name = name:match("^%s*(.-)%s*$")
        local _, spelled = lookup(name)
        f.name = spelled or name
        f.weight, f.cost = nil, nil -- the catalog's, until typed
        draw_adder(key)
      end },
  }
  if f.name and f.name ~= "" then
    local e = lookup(f.name)
    if e then
      items[#items + 1] = { kind = "text", text = "in the catalog: " .. fmt(e.weight or 0) .. " " .. cfg.unit .. " · " .. fmt(e.cost or 0) .. " " .. cfg.currencies[1]
        .. ((e.kind and e.kind ~= "item") and (" · " .. e.kind) or ""), style = "muted" }
    else
      items[#items + 1] = { kind = "text", text = "not in the catalog: give it a weight and a value", style = "hint" }
    end
    items[#items + 1] = { kind = "row",
      { kind = "number", label = "how many", value = f.qty or 1, min = 1, max = 99999, on_change = function(v) f.qty = v end },
      { kind = "number", label = "weight each", value = f.weight or (e and e.weight) or 0, min = 0, max = 99999,
        tip = e and "the catalog's; type another to override it" or nil, on_change = function(v) f.weight = v end },
      { kind = "number", label = "value each", value = f.cost or (e and e.cost) or 0, min = 0, max = 99999999,
        tip = e and "the catalog's; type another to override it" or nil, on_change = function(v) f.cost = v end } }
  end
  items[#items + 1] = { kind = "button", label = "add", style = "primary", enabled = (f.name or "") ~= "", on_click = function()
    local e = lookup(f.name)
    local w = f.weight
    local c = f.cost
    -- only what differs from the catalog is kept with the item
    if e and w == e.weight then w = nil end
    if e and c == e.cost then c = nil end
    local ok, why = change("add", key, { name = f.name, group = f.group, qty = f.qty or 1, weight = w, cost = c })
    report(ok, why)
    if ok then
      forms[key] = { group = f.group }
      draw_adder(key)
    end
  end }
  return items
end

draw_adder = function(key)
  if not adder or key ~= adder_key then return end
  local content = adder_content(key)
  if not content then adder.hide(); return end
  adder.title("add to " .. owner(key).name .. "'s things")
  adder.set(content)
end

local function open_adder(key)
  adder = adder or dm.panel { id = "inventory-add", title = "add an item", width = 380 }
  adder_key = key
  forms[key] = forms[key] or { group = standby_group(config()) }
  draw_adder(key)
  adder.show()
end

-- ---- a holder's things ----

local function panel_content(key)
  local o = owner(key)
  local h = holder(key)
  if not o or not h then return nil end
  local cfg = config()
  local can = editable(o)
  local items = {}

  -- money and weight
  local money_row = { kind = "row" }
  for _, cur in ipairs(cfg.currencies) do
    if can then
      money_row[#money_row + 1] = { kind = "number", label = cur, value = h.money[cur] or 0, min = 0, max = 99999999, relative = true,
        on_change = function(v) report(change("money", key, { currency = cur, value = v })) end }
    else
      money_row[#money_row + 1] = { kind = "text", text = fmt(h.money[cur] or 0) .. " " .. cur, style = "strong" }
    end
  end
  items[#items + 1] = money_row
  items[#items + 1] = { kind = "text", text = "carrying " .. fmt(h.weight) .. " " .. cfg.unit .. " (items " .. fmt(h.item_weight) .. ", coins " .. fmt(h.weight - h.item_weight) .. ")", style = "muted" }
  if can then
    items[#items + 1] = { kind = "button", label = "add item", style = "primary", on_click = function() open_adder(key) end }
  end

  -- the items, by group
  for _, g in ipairs(cfg.groups) do
    local list = {}
    local gw, gv = 0, 0
    for _, it in ipairs(h.items) do
      if it.group == g then
        gw = gw + it.qty * it.weight
        gv = gv + it.qty * it.cost
        local sub = fmt(it.weight) .. " " .. cfg.unit .. (it.cost > 0 and (" · " .. fmt(it.cost) .. " " .. cfg.currencies[1]) or "")
          .. (it.kind ~= "item" and (" · " .. it.kind) or "") .. (not it.known and not it.own_weight and " · not in the catalog" or "")
          .. (it.note and it.note ~= "" and (" · " .. it.note) or "")
        local right = {}
        if can then
          right[1] = { kind = "number", value = it.qty, min = 0, max = 99999, relative = true, tip = "how many (0 drops it)",
            on_change = function(v) report(change("set", key, { id = it.id, field = "qty", value = v })) end }
        elseif it.qty ~= 1 then
          right[1] = { kind = "text", text = "x" .. fmt(it.qty), style = "muted" }
        end
        list[#list + 1] = { text = it.name, sub = sub, active = picked[key] == it.id, right = right,
          on_click = can and function() picked[key] = (picked[key] ~= it.id) and it.id or nil; draw_panel(key) end or nil }
      end
    end
    items[#items + 1] = { kind = "section", title = g, description = #list .. (#list == 1 and " item · " or " items · ") .. fmt(gw) .. " " .. cfg.unit
      .. (gv > 0 and (" · worth " .. fmt(gv) .. " " .. cfg.currencies[1]) or "") }
    items[#items + 1] = { kind = "list", items = list, empty = "nothing" }
  end

  -- the picked item, pinned at the bottom (user): move it, give it, drop it
  -- (loot's weight and value can change)
  local sel
  local foot = nil
  for _, it in ipairs(h.items) do if it.id == picked[key] then sel = it end end
  if sel and can then
    local function set(field) return function(v) report(change("set", key, { id = sel.id, field = field, value = v })) end end
    local all = items
    items = {}
    foot = items
    items[#items + 1] = { kind = "text", text = sel.name, style = "strong" }
    items[#items + 1] = { kind = "choice", label = "move to", options = cfg.groups, value = sel.group, on_change = set("group") }
    if sel.group == "loot" or not sel.known then
      items[#items + 1] = { kind = "row",
        { kind = "number", label = "weight each", value = sel.weight, min = 0, max = 99999, on_change = set("weight") },
        { kind = "number", label = "value each", value = sel.cost, min = 0, max = 99999999, on_change = set("cost") } }
    end
    local targets = give_targets(key)
    if #targets > 0 then
      local names = {}
      for _, t in ipairs(targets) do names[#names + 1] = t.name end
      items[#items + 1] = { kind = "choice", label = "give to", options = names, value = "", on_change = function(name)
        for _, t in ipairs(targets) do
          if t.name == name then report(change("give", key, { id = sel.id, to = t.key })); picked[key] = nil end
        end
      end }
    end
    items[#items + 1] = { kind = "button", label = "drop it", style = "danger", on_click = function() report(change("remove", key, { id = sel.id })); picked[key] = nil end }
    items = all
  end
  return items, foot
end

draw_panel = function(key)
  if not panel or key ~= panel_key then return end
  local content, foot = panel_content(key)
  if not content then panel.hide(); return end
  panel.title(holder(key).name .. "'s things")
  panel.set(content)
  panel.footer(foot)
end

local function open_panel(key)
  panel = panel or dm.panel { id = "inventory", title = "things", width = 440 }
  panel_key = key
  draw_panel(key)
  panel.show()
end

local function can_see(o) return o and (dm.is_dm() or o.side == "Player") end

dm.on("map_changed", function()
  if panel and panel.shown() then draw_panel(panel_key) end
  if adder and adder.shown() then draw_adder(adder_key) end
end)

-- clicking another pawn: the open windows show its things instead
dm.on("pawn_opened", function(p)
  local key = key_of(p)
  if not can_see(owner(key)) then return end
  if panel and panel.shown() and panel_key ~= key then open_panel(key) end
  if adder and adder.shown() and adder_key ~= key then
    if editable(owner(key)) then open_adder(key) else adder.hide() end
  end
end)

dm.pawn_menu.section {
  title = "inventory",
  build = function(p)
    local key = key_of(p)
    local o = owner(key)
    if not o then return {} end
    if not can_see(o) then return { { kind = "text", text = "you can not see what it carries", style = "muted" } } end
    local h = holder(key)
    local cfg = config()
    return {
      { kind = "text", text = money_text(h, cfg), style = "strong" },
      { kind = "text", text = #h.items .. (#h.items == 1 and " item · " or " items · ") .. fmt(h.weight) .. " " .. cfg.unit, style = "muted" },
      { kind = "button", label = "open inventory", style = "primary", on_click = function() open_panel(key) end },
    }
  end,
}

-- ---- the DM's catalog: every item, added and changed here (user: none built in) ----

local cat_panel
local cat_search, cat_kind = "", "all"
local cat_pick = nil -- an entry's id, or "new" (a form being filled in)
local draft = nil    -- the new item's fields
local draw_catalog

local function kinds()
  local list = { "item" }
  local names = {}
  for k in pairs(fields_of) do if k ~= "item" then names[#names + 1] = k end end
  table.sort(names)
  for _, k in ipairs(names) do list[#list + 1] = k end
  return list
end

local function stat_text(e)
  local parts = {}
  for _, f in ipairs(fields_of[e.kind] or {}) do
    local v = e.stats and e.stats[f.key]
    if v ~= nil and v ~= "" then parts[#parts + 1] = (f.label or f.key) .. " " .. tostring(v) end
  end
  return table.concat(parts, " · ")
end

-- an item's fields as pieces: name, kind, weight, value and its kind's stats.
-- set(field, value) is called on each change (stats: "stats.<key>")
local function item_form(e, set)
  local cfg = config()
  local items = {
    { kind = "textbox", label = "name", value = e.name or "", on_change = function(v) set("name", trim(v)) end },
    { kind = "choice", style = "dropdown", label = "kind", options = kinds(), value = e.kind or "item", on_change = function(v) set("kind", v) end },
    { kind = "row",
      { kind = "number", label = "weight (" .. cfg.unit .. ")", value = e.weight or 0, min = 0, max = 99999, on_change = function(v) set("weight", v) end },
      { kind = "number", label = "value (" .. cfg.currencies[1] .. ")", value = e.cost or 0, min = 0, max = 99999999, on_change = function(v) set("cost", v) end } },
  }
  local row = { kind = "row" }
  for _, f in ipairs(fields_of[e.kind or "item"] or {}) do
    local v = e.stats and e.stats[f.key]
    local piece
    if f.type == "number" then
      piece = { kind = "number", label = f.label or f.key, value = tonumber(v) or 0, min = -999, max = 99999, on_change = function(x) set("stats." .. f.key, x) end }
    elseif f.type == "choice" then
      piece = { kind = "choice", style = "dropdown", label = f.label or f.key, options = f.options or {}, value = v and tostring(v) or "",
        on_change = function(x) set("stats." .. f.key, x) end }
    elseif f.type == "optional number" then
      piece = { kind = "textbox", label = f.label or f.key, value = v ~= nil and tostring(v) or "", placeholder = "none",
        on_change = function(x) set("stats." .. f.key, tonumber(trim(x))) end }
    else
      piece = { kind = "textbox", label = f.label or f.key, value = v ~= nil and tostring(v) or "", on_change = function(x) set("stats." .. f.key, x) end }
    end
    row[#row + 1] = piece
    if #row == 3 then items[#items + 1] = row; row = { kind = "row" } end
  end
  if #row > 0 then items[#items + 1] = row end
  return items
end

local function with_field(e, field, v)
  local out = copy(e)
  local key = field:match("^stats%.(.+)$")
  if key then out.stats = out.stats or {}; out.stats[key] = v
  else out[field] = v end
  return out
end

local function catalog_footer()
  local cat = catalog_of()
  if cat_pick == "new" and draft then
    local items = { { kind = "section", title = "add an item" } }
    for _, x in ipairs(item_form(draft, function(field, v) draft = with_field(draft, field, v); draw_catalog() end)) do items[#items + 1] = x end
    local dup = draft.name ~= "" and by_name(cat, draft.name) ~= nil
    if dup then items[#items + 1] = { kind = "text", text = DUPLICATE, style = "warning" } end
    items[#items + 1] = { kind = "row",
      { kind = "button", label = "add it", style = "primary", enabled = draft.name ~= "" and not dup, on_click = function()
        local id, why = add_catalog(draft)
        if not id then report(false, why); return end
        draft = nil
        cat_pick = id
      end },
      { kind = "button", label = "cancel", style = "quiet", on_click = function() draft = nil; cat_pick = nil; draw_catalog() end } }
    return items
  end
  local e = cat_pick and cat[cat_pick]
  if not e then cat_pick = nil; return nil end
  local id = cat_pick
  local items = { { kind = "section", title = e.name } }
  for _, x in ipairs(item_form(e, function(field, v)
    local ok, why = set_catalog(id, with_field(e, field, v))
    report(ok, why)
    if not ok then draw_catalog() end
  end)) do items[#items + 1] = x end
  local who = holders_with(id)
  if #who > 0 then items[#items + 1] = { kind = "text", text = "carried by " .. table.concat(who, ", "), style = "muted" } end
  items[#items + 1] = { kind = "row",
    { kind = "button", label = "remove it", style = "danger",
      tip = #who > 0 and "they keep it, as a thing of its own with this weight and value" or nil,
      on_click = function() cat_pick = nil; report(remove_catalog(id)) end },
    { kind = "button", label = "done", style = "quiet", on_click = function() cat_pick = nil; draw_catalog() end } }
  return items
end

draw_catalog = function()
  if not cat_panel then return end
  local cfg = config()
  local all = catalog_list()
  local want = simple(cat_search or "")
  local list = {}
  for _, e in ipairs(all) do
    if (cat_kind == "all" or e.kind == cat_kind) and (want == "" or simple(e.name):find(want, 1, true)) then
      local st = stat_text(e)
      list[#list + 1] = { text = e.name, active = cat_pick == e.id,
        sub = fmt(e.weight) .. " " .. cfg.unit .. " · " .. fmt(e.cost) .. " " .. cfg.currencies[1] .. (e.kind ~= "item" and (" · " .. e.kind) or "") .. (st ~= "" and (" · " .. st) or ""),
        on_click = function() draft = nil; cat_pick = (cat_pick ~= e.id) and e.id or nil; draw_catalog() end }
    end
  end
  local kind_opts = { "all" }
  for _, k in ipairs(kinds()) do kind_opts[#kind_opts + 1] = k end
  -- search, add and the kinds pinned on top: they stay while the list scrolls (user)
  cat_panel.header {
    { kind = "row",
      { kind = "textbox", label = "search", value = cat_search, placeholder = "a name", on_change = function(v) cat_search = v; draw_catalog() end },
      { kind = "button", label = "add an item", style = "primary", on_click = function()
        draft = { name = "", kind = cat_kind ~= "all" and cat_kind or "item", weight = 0, cost = 0, stats = {} }
        cat_pick = "new"
        draw_catalog()
      end } },
    { kind = "choice", options = kind_opts, value = cat_kind, on_change = function(v) cat_kind = v; draw_catalog() end },
    { kind = "text", text = #list .. " of " .. #all .. " items", style = "muted" },
  }
  cat_panel.set {
    { kind = "list", items = list, empty = #all == 0 and "no items yet: add some" or "none match" },
  }
  cat_panel.footer(catalog_footer())
end

local function open_catalog()
  cat_panel = cat_panel or dm.panel { id = "catalog", title = "item catalog", width = 460 }
  draw_catalog()
  cat_panel.show()
end

-- ---- the DM's campaign rules ----

local rules_panel
local function draw_rules()
  if not rules_panel then return end
  local cfg = config()
  local function set(field, value, label)
    dm.campaign.edit("inventory: " .. label, function(c) c.config = c.config or {}; c.config[field] = value end)
  end
  local function split(text)
    local out = {}
    for part in text:gmatch("[^,]+") do
      part = part:match("^%s*(.-)%s*$")
      if part ~= "" then out[#out + 1] = part end
    end
    return out
  end
  rules_panel.set {
    { kind = "section", title = "rules", description = "for the whole campaign" },
    { kind = "textbox", label = "currencies", value = table.concat(cfg.currencies, ", "), tip = "comma separated, like gp or cp, sp, gp, pp",
      on_change = function(v) local l = split(v); if #l > 0 then set("currencies", l, "currencies " .. table.concat(l, ", ")) end end },
    { kind = "number", label = "coins per " .. cfg.unit, value = cfg.coins_per_weight, min = 0, max = 100000, tip = "0: coins weigh nothing",
      on_change = function(v) set("coins_per_weight", v, "coins per " .. cfg.unit .. " " .. v) end },
    { kind = "textbox", label = "groups", value = table.concat(cfg.groups, ", "), tip = "the lists a holder's items are in, like gear, kept loot",
      on_change = function(v) local l = split(v); if #l > 0 then set("groups", l, "groups " .. table.concat(l, ", ")) end end },
    { kind = "textbox", label = "weight unit", value = cfg.unit, on_change = function(v) if v ~= "" then set("unit", v, "weight unit " .. v) end end },
    { kind = "section", title = "items", description = #catalog_list() .. " in the catalog" },
    { kind = "button", label = "item catalog", style = "primary", on_click = open_catalog },
  }
end

if dm.is_dm() then
  rules_panel = dm.panel { id = "rules", title = "inventory rules", width = 360 }
  dm.bar.button { id = "inventory", label = "inventory", tip = "the campaign's inventory rules and items", on_click = function()
    rules_panel.toggle(); draw_rules()
  end }
  dm.on("map_changed", function()
    migrate()
    if rules_panel.shown() then draw_rules() end
    if cat_panel and cat_panel.shown() then draw_catalog() end
  end)
  migrate()
end
