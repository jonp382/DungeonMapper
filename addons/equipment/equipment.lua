-- equipment: the weapons and armour among a holder's things (agent/barrowmaze.md).
--
-- an item is a weapon or armour when its catalog entry's kind says so; its
-- stats come from the catalog too (a ruleset's shop, or the campaign's own
-- magic items). the ones in the inventory's equipped group are equipped;
-- the switch here moves an item between equipped and gear. no rules: what the stats add up to (AC, attacks) is the
-- ruleset addon's (barrowmaze), which asks this addon for the list.
local dm = ...
local inv = dm.addon("inventory")

local KINDS = { { "weapon", "weapons" }, { "armour", "armour" } }

local function gear(key, kind, all)
  local h = inv.holder(key)
  local out = {}
  if not h then return out end
  for _, it in ipairs(h.items) do
    if it.kind == kind and (all or it.equipped) then out[#out + 1] = it end
  end
  return out
end

-- a ruleset's numbers for a holder's weapons: key -> { [item id] = { hit, damage } }
-- (barrowmaze works them out with the character's bonuses)
local ruled = {}

dm.provide {
  -- a ruleset: the numbers to show for a holder's weapons, by item id
  show_numbers = function(key, by_item) ruled[key] = by_item; return true end,
  -- the equipped weapons of a holder (inventory key): items with their stats
  weapons = function(key) return gear(key, "weapon") end,
  armour = function(key) return gear(key, "armour") end,
  -- every weapon or armour carried, equipped or not
  carried = function(key, kind) return gear(key, kind, true) end,
}

-- a line of a stat table: "damage 1d8 · range Melee"
local function stat_line(stats)
  if type(stats) ~= "table" then return nil end
  local keys = {}
  -- lists (a magic item's sets and adds) are the ruleset's to show
  for k, v in pairs(stats) do if v ~= "" and v ~= nil and type(v) ~= "table" then keys[#keys + 1] = k end end
  table.sort(keys)
  local parts = {}
  for _, k in ipairs(keys) do parts[#parts + 1] = k:gsub("_", " ") .. " " .. tostring(stats[k]) end
  return #parts > 0 and table.concat(parts, " · ") or nil
end

dm.pawn_menu.section {
  title = "equipment",
  build = function(p)
    local key = inv.key_of(p)
    local h = inv.holder(key)
    if not h then return {} end
    if not dm.is_dm() and h.side ~= "Player" then return {} end
    local can = dm.is_dm() or h.side == "Player"
    local items = {}
    local nums = ruled[key] or {}
    for _, k in ipairs(KINDS) do
      local kind, title = k[1], k[2]
      local list = {}
      for _, it in ipairs(gear(key, kind, true)) do
        -- a weapon: to hit and damage; armour: its AC. the rest on hover (user)
        local st = it.stats or {}
        local parts
        if kind == "weapon" then
          local r = nums[tostring(it.id)]
          local hit = r and r.hit or ((tonumber(st.atk) or 0) >= 0 and "+" or "") .. tostring(tonumber(st.atk) or 0)
          local dmg = r and r.damage or tostring(st.damage or "?")
          parts = { { kind = "icon", icon = "crosshair", text = hit, tip = "to hit" }, { kind = "icon", icon = "sword", text = dmg, tip = "damage" } }
        else
          parts = { { kind = "icon", icon = "shield", text = tostring(st.mod or st.ac or "?"), tip = "AC" } }
        end
        list[#list + 1] = { text = it.name, parts = parts, tip = stat_line(it.stats), dim = not it.equipped,
          right = can and { { kind = "toggle", label = "", value = it.equipped, tip = "equipped",
            on_change = function(v)
              local ok, why = inv.set(key, it.id, "group", v and inv.config().equipped or inv.standby_group())
              if not ok and why then dm.status("equipment: " .. why, "warning") end
            end } } or nil }
      end
      if #list > 0 then
        items[#items + 1] = { kind = "text", text = title, style = "label" }
        items[#items + 1] = { kind = "list", items = list }
      end
    end
    if #items == 0 then return { { kind = "text", text = "no weapons or armour", style = "muted" } } end
    return items
  end,
}
