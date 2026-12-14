-- dice: roll in the app, or type in what real dice showed. every roll goes
-- in the campaign's log, so the table can check it later (user: the friends
-- like physical dice; big repetitive rolls are automated but auditable).
--
-- campaign data:
--   log = { { who, what, expr, rolls = { n, ... }, groups, plus, total, typed, parts } }
--     groups: the rolls again, one list per dice term ("2d6+4d8": { { 4, 6 },
--     { 8, 8, 7, 8 } }), shown in brackets each (older entries have none)
--     typed: entered from real dice. parts: a batch of rolls another addon
--     made at once (the guild hall): { { label, expr, rolls, total } }
--   the newest LIMIT are kept, and only as many batches as hold ROLL_BUDGET
--   rolls in all (user: a log of big guild rolls made every roll slow: the
--   whole log is copied on each change)
local dm = ...

local LIMIT = 300
local ROLL_BUDGET = 4000

-- "2d6+1", "d20", "3d4-4", "1d8+1d4+2": dice terms and plain numbers, + or -
local function parse(expr)
  local s = tostring(expr or ""):lower():gsub("%s", "")
  if s == "" then return nil, "type a roll, like 1d20 or 2d6+1" end
  if s:sub(1, 1) ~= "+" and s:sub(1, 1) ~= "-" then s = "+" .. s end
  local terms, at = {}, 1
  while at <= #s do
    local sign, n, sides, nxt = s:match("^([%+%-])(%d*)d(%d+)()", at)
    if sign then
      n = tonumber(n ~= "" and n or "1")
      sides = tonumber(sides)
      if n < 1 or n > 100 then return nil, "1 to 100 dice at a time" end
      if sides < 2 or sides > 1000 then return nil, "dice have 2 to 1000 sides" end
      terms[#terms + 1] = { sign = sign == "-" and -1 or 1, n = n, sides = sides }
      at = nxt
    else
      local sign2, num, nxt2 = s:match("^([%+%-])(%d+)()", at)
      if not sign2 then return nil, "can not read \"" .. tostring(expr) .. "\": type it like 2d6+1" end
      terms[#terms + 1] = { sign = sign2 == "-" and -1 or 1, value = tonumber(num) }
      at = nxt2
    end
  end
  return terms
end

-- rolls it: the total, each die, the plain numbers added, and each die
-- again by its term
local function roll(expr)
  local terms, why = parse(expr)
  if not terms then return nil, why end
  local rolls, plus, total, groups = {}, 0, 0, {}
  for _, t in ipairs(terms) do
    if t.value then
      plus = plus + t.sign * t.value
    else
      local group = {}
      for _ = 1, t.n do
        local r = math.random(1, t.sides)
        rolls[#rolls + 1] = t.sign * r
        group[#group + 1] = t.sign * r
        total = total + t.sign * r
      end
      groups[#groups + 1] = group
    end
  end
  return total + plus, rolls, plus, groups
end

-- ---- the log (the DM's copy keeps it; a player's entries go through the DM) ----

local function clean_entry(e, who)
  if type(e) ~= "table" then return nil end
  local out = { who = who, what = type(e.what) == "string" and e.what:sub(1, 200) or "", expr = type(e.expr) == "string" and e.expr:sub(1, 60) or "",
    total = type(e.total) == "number" and e.total or 0, typed = e.typed == true, plus = type(e.plus) == "number" and e.plus or nil }
  if type(e.rolls) == "table" then
    out.rolls = {}
    for i, r in ipairs(e.rolls) do if type(r) == "number" and i <= 200 then out.rolls[i] = r end end
  end
  if type(e.groups) == "table" then
    out.groups = {}
    local count = 0
    for _, g in ipairs(e.groups) do
      if type(g) ~= "table" or #out.groups >= 50 then break end
      local group = {}
      for _, r in ipairs(g) do
        if type(r) == "number" and count < 200 then group[#group + 1] = r; count = count + 1 end
      end
      out.groups[#out.groups + 1] = group
    end
  end
  if type(e.parts) == "table" then
    out.parts = {}
    for i, p in ipairs(e.parts) do
      if type(p) == "table" and i <= 5000 then
        local rolls = {}
        for j, r in ipairs(type(p.rolls) == "table" and p.rolls or {}) do if type(r) == "number" and j <= 100 then rolls[j] = r end end
        out.parts[#out.parts + 1] = { label = tostring(p.label or ""):sub(1, 80), expr = tostring(p.expr or ""):sub(1, 30), rolls = rolls,
          total = type(p.total) == "number" and p.total or 0 }
      end
    end
  end
  return out
end

local function append(entry, who)
  local e = clean_entry(entry, who)
  if not e then return false, "not a roll" end
  local step = (who ~= "" and (who .. ": ") or "") .. (e.what ~= "" and (e.what .. ": ") or "") .. (e.parts and (#e.parts .. " rolls") or (e.expr .. " = " .. e.total))
  dm.campaign.edit("roll: " .. step, function(d)
    d.log = d.log or {}
    d.log[#d.log + 1] = e
    -- the newest first: once over the budget, the older ones go
    local kept, rolls = 0, 0
    for i = #d.log, 1, -1 do
      local x = d.log[i]
      rolls = rolls + (x.parts and #x.parts or 1)
      if kept >= LIMIT or (rolls > ROLL_BUDGET and kept > 0) then break end
      kept = kept + 1
    end
    if kept < #d.log then
      local out = {}
      for i = #d.log - kept + 1, #d.log do out[#out + 1] = d.log[i] end
      d.log = out
    end
  end)
  return true
end

local function log(entry)
  if dm.is_dm() then return append(entry, "DM") end
  if dm.send("log", entry) then return true end
  return false, "not joined"
end

-- the log emptied (the DM's; undo brings it back)
local function clear_log()
  local n = #(dm.campaign.data().log or {})
  if n == 0 then return false, "the log is empty" end
  dm.campaign.edit("roll: clear the log (" .. n .. (n == 1 and " entry)" or " entries)"), function(d) d.log = {} end)
  return true
end

dm.on("player_action", function(player, action, a)
  if action ~= "log" then return false, "it has no action " .. action end
  return append(a, player)
end)

dm.provide {
  -- rolls and logs it: the total and each die
  roll = function(expr, what)
    local total, rolls, plus, groups = roll(expr)
    if not total then return nil, rolls end
    log { what = what, expr = expr, rolls = rolls, groups = groups, plus = plus, total = total }
    return total, rolls
  end,
  -- rolls without logging (an addon making many rolls logs them with log_batch)
  roll_quiet = function(expr)
    local total, rolls = roll(expr)
    return total, rolls
  end,
  -- a roll made with real dice, typed in
  typed = function(expr, total, what)
    if type(total) ~= "number" then return false, "type the number the dice showed" end
    return log { what = what, expr = expr or "", total = total, typed = true }
  end,
  -- many rolls made at once, one entry: parts = { { label, expr, rolls, total } }
  log_batch = function(what, parts) return log { what = what, parts = parts, total = #(parts or {}) } end,
}

-- ---- the panel ----

local panel
local form = { expr = "1d20", what = "", typed = 0 }
local picked = nil
local show_dice = false
local clearing = false -- the DM pressed "clear the log": asking first

local function fmt_n(n)
  if type(n) ~= "number" then return tostring(n) end
  if n == math.floor(n) then return tostring(math.floor(n)) end
  return string.format("%.2f", n)
end

-- each term's dice in brackets of their own: "2d6+4d8" is [4, 6], [8, 8, 7, 8]
-- (user); older entries without terms are one bracket
local function dice_text(e)
  if not e.rolls or #e.rolls == 0 then return "" end
  local groups = (e.groups and #e.groups > 0) and e.groups or { e.rolls }
  local brackets = {}
  for i, g in ipairs(groups) do
    local parts = {}
    for j, r in ipairs(g) do parts[j] = tostring(r) end
    brackets[i] = "[" .. table.concat(parts, ", ") .. "]"
  end
  return table.concat(brackets, ", ") .. ((e.plus or 0) ~= 0 and ((e.plus > 0 and " +" or " ") .. e.plus) or "")
end

local function draw()
  if not panel then return end
  local log_list = dm.campaign.data().log or {}
  if #log_list == 0 then clearing = false end
  -- the DM empties the log (user: DM only), asked once more first; on the
  -- line of "show each die", at the top
  local show_row = { kind = "row", { kind = "toggle", label = "show each die", value = show_dice, on_change = function(v) show_dice = v; draw() end } }
  if dm.is_dm() and #log_list > 0 then
    if clearing then
      show_row[#show_row + 1] = { kind = "button", label = "clear all " .. #log_list .. "?", style = "danger", tip = "the whole log goes; ctrl+z brings it back", on_click = function()
        clearing = false
        picked = nil
        local ok, why = clear_log()
        if not ok then dm.status("dice: " .. tostring(why), "warning") end
        draw()
      end }
      show_row[#show_row + 1] = { kind = "button", label = "cancel", style = "quiet", on_click = function() clearing = false; draw() end }
    else
      show_row[#show_row + 1] = { kind = "button", label = "clear the log", style = "quiet", on_click = function() clearing = true; draw() end }
    end
  end
  -- the roll and its controls, pinned on top (user: they do not scroll away)
  panel.header {
    { kind = "row",
      { kind = "textbox", label = "roll", value = form.expr, placeholder = "1d20+2", on_change = function(v) form.expr = v end },
      { kind = "textbox", label = "for", value = form.what, placeholder = "an attack, a save", on_change = function(v) form.what = v end } },
    { kind = "row",
      { kind = "button", label = "roll", style = "primary", on_click = function()
        local total, rolls, plus, groups = roll(form.expr)
        if not total then dm.status("dice: " .. rolls, "warning"); return end
        local ok, why = log { what = form.what, expr = form.expr, rolls = rolls, groups = groups, plus = plus, total = total }
        if not ok then dm.status("dice: " .. tostring(why), "warning") end
        dm.status(form.expr .. " = " .. total .. " " .. dice_text({ rolls = rolls, groups = groups, plus = plus }), "info")
      end },
      { kind = "number", label = "the dice showed", value = form.typed, min = -9999, max = 99999, on_change = function(v) form.typed = v end },
      { kind = "button", label = "log it", tip = "a roll made with real dice", on_click = function()
        local ok, why = log { what = form.what, expr = form.expr, total = form.typed, typed = true }
        if not ok then dm.status("dice: " .. tostring(why), "warning") end
      end } },
    show_row,
  }
  local items = {}
  local list = {}
  for i = #log_list, math.max(1, #log_list - 99), -1 do
    local e = log_list[i]
    local text, sub
    if e.parts then
      text = (e.who or "") .. ": " .. (e.what ~= "" and e.what or "rolls") .. " · " .. #e.parts .. " rolls"
      sub = "click to see every roll"
    else
      text = (e.who or "") .. ": " .. (e.expr ~= "" and (e.expr .. " = ") or "") .. fmt_n(e.total)
      sub = (e.what ~= "" and e.what or "") .. (e.typed and ((e.what ~= "" and " · " or "") .. "real dice") or "")
        .. ((show_dice and not e.typed) and (((e.what ~= "") and " · " or "") .. dice_text(e)) or "")
    end
    list[#list + 1] = { text = text, sub = sub, active = picked == i, on_click = e.parts and function() picked = (picked ~= i) and i or nil; draw() end or nil }
  end
  items[#items + 1] = { kind = "section", title = "the log", description = #log_list .. " kept (the newest " .. LIMIT .. ", and batches up to " .. ROLL_BUDGET .. " rolls in all)" }
  items[#items + 1] = { kind = "list", items = list, empty = "no rolls yet" }
  -- a batch's every roll, pinned at the bottom with its own scrolling (user)
  panel.set(items)
  items = {}
  local e = picked and log_list[picked]
  if e and e.parts then
    items[#items + 1] = { kind = "section", title = (e.what ~= "" and e.what or "rolls"), description = "every roll, in order" }
    local rows = {}
    for _, p in ipairs(e.parts) do
      local ds = {}
      for j, r in ipairs(p.rolls or {}) do ds[j] = tostring(r) end
      rows[#rows + 1] = { text = p.label .. ": " .. fmt_n(p.total), sub = p.expr .. (#ds > 0 and (" [" .. table.concat(ds, ", ") .. "]") or "") }
    end
    items[#items + 1] = { kind = "list", items = rows }
    items[#items + 1] = { kind = "button", label = "close", style = "quiet", on_click = function() picked = nil; draw() end }
  end
  panel.footer(items)
end

panel = dm.panel { id = "dice", title = "dice", width = 420 }
dm.bar.button { id = "dice", label = "dice", tip = "roll, or log real dice; the log of every roll", on_click = function() panel.toggle(); draw() end }
dm.on("map_changed", function() if panel.shown() then draw() end end)
