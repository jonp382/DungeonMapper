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
-- holder: { items = { { id, name, qty, group, weight, cost, note } },
--           money = { gp = 12 }, next = 3 }
--   weight / cost left out come from the catalog entry with the item's name.
--
-- campaign data: config { currencies, coins_per_weight, groups, unit },
--   catalog { [name] = { weight, cost, kind, stats } } (made in play: magic
--   items), holders / dm.holders.
-- other addons add catalog entries while they run (register_catalog): the
-- shop of their ruleset. the campaign's own entries win over theirs.
local dm = ...

-- groups: equipped (what a character has on and uses: it counts for AC and
-- attacks), gear (carried, on standby), loot (valuables to sell)
local DEFAULT_CONFIG = { currencies = { "gp" }, coins_per_weight = 100, groups = { "equipped", "gear", "loot" }, equipped = "equipped", unit = "lb" }

local registered = {} -- source -> { [name] = entry }, while those addons run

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

-- an entry by name, capitals, spaces and punctuation not mattering ("rope
-- hemp 50ft" is "Rope, hemp (50 ft.)"). returns the entry and its name as the
-- catalog spells it
local function simple(s) return (s:lower():gsub("[^%w]", "")) end
local function lookup(name)
  if type(name) ~= "string" then return nil end
  local want = simple(name)
  if want == "" then return nil end
  local function find(entries)
    if not entries then return nil end
    if entries[name] then return entries[name], name end
    for n, e in pairs(entries) do if simple(n) == want then return e, n end end
  end
  local e, n = find(dm.campaign.data().catalog)
  if e then return e, n end
  local found, fname
  for _, entries in pairs(registered) do
    local e2, n2 = find(entries)
    if e2 then found, fname = e2, n2 end
  end
  return found, fname
end

local function catalog_names()
  local seen, names = {}, {}
  local function add(n) if not seen[n] then seen[n] = true; names[#names + 1] = n end end
  for n in pairs(dm.campaign.data().catalog or {}) do add(n) end
  for _, entries in pairs(registered) do for n in pairs(entries) do add(n) end end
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
  local items, weight = {}, 0
  for _, it in ipairs(h.items or {}) do
    local e = lookup(it.name) or {}
    local r = {
      id = it.id, name = it.name, qty = it.qty or 1, group = group_of(it, cfg), note = it.note,
      weight = it.weight or e.weight or 0, cost = it.cost or e.cost or 0,
      kind = e.kind or "item", stats = copy(e.stats), known = e.kind ~= nil or e.weight ~= nil,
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
  if type(a.name) ~= "string" or a.name == "" then return false, "an item needs a name" end
  -- a catalog item keeps the catalog's spelling ("longsword" is the Longsword)
  local _, spelled = lookup(a.name)
  if spelled then a.name = spelled end
  local qty = type(a.qty) == "number" and math.max(1, a.qty) or 1
  edit_holder(o, (who and (who .. ": ") or "") .. o.name .. " gets " .. (qty > 1 and (qty .. " x ") or "") .. a.name, function(h)
    h.next = (h.next or #h.items) + 1
    h.items[#h.items + 1] = {
      id = h.next, name = a.name, qty = qty ~= 1 and qty or nil,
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
  -- the shop of a ruleset: { { name, weight, cost, kind, stats } }, while it runs
  register_catalog = function(source, entries)
    local t = {}
    for _, e in ipairs(entries or {}) do
      if type(e.name) == "string" then t[e.name] = { weight = e.weight, cost = e.cost, kind = e.kind, stats = e.stats } end
    end
    registered[source] = t
    return true
  end,
  -- the DM: a campaign catalog entry (a magic item); nil removes it
  set_catalog_item = function(name, entry, step)
    if not dm.is_dm() or type(name) ~= "string" then return false end
    dm.campaign.edit(step or ((entry and "catalog: " or "catalog: remove ") .. name), function(c)
      c.catalog = c.catalog or {}
      c.catalog[name] = entry and { weight = entry.weight, cost = entry.cost, kind = entry.kind, stats = entry.stats } or nil
    end)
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
          for i, it in ipairs(h.items or {}) do
            items[i] = { id = i, name = it.name, qty = (it.qty or 1) ~= 1 and it.qty or nil, group = it.group,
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

-- ---- the DM's campaign rules ----

local rules_panel
local function draw_rules()
  if not rules_panel then return end
  local cfg = config()
  local own = dm.campaign.data().catalog or {}
  local list = {}
  local names = {}
  for n in pairs(own) do names[#names + 1] = n end
  table.sort(names)
  for _, n in ipairs(names) do
    local e = own[n]
    list[#list + 1] = { text = n, sub = fmt(e.weight or 0) .. " " .. cfg.unit .. " · " .. fmt(e.cost or 0) .. " " .. cfg.currencies[1] .. " · " .. (e.kind or "item"),
      right = { { kind = "button", label = "remove", style = "quiet", on_click = function()
        dm.campaign.edit("catalog: remove " .. n, function(c) c.catalog[n] = nil end)
      end } } }
  end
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
    { kind = "section", title = "the campaign's own items", description = "made in play (magic items); a ruleset's shop is added by its addon" },
    { kind = "list", items = list, empty = "none yet" },
  }
end

if dm.is_dm() then
  rules_panel = dm.panel { id = "rules", title = "inventory rules", width = 360 }
  dm.bar.button { id = "inventory", label = "inventory", tip = "the campaign's inventory rules and items", on_click = function()
    rules_panel.toggle(); draw_rules()
  end }
  dm.on("map_changed", function() if rules_panel.shown() then draw_rules() end end)
end
