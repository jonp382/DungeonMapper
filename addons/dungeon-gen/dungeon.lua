-- dungeon generator (agent/Agent.md "Dungeon Generator Design"): random rooms
-- joined by corridors, on a new map. the same dungeon code (the seed and every
-- setting) gives the same dungeon on any machine: random numbers come from
-- this file's own generator, not math.random
local dm = ...

local VERSION = "DG1"

-- ---- settings, and the dungeon code that holds them ----

local function defaults()
  return {
    seed = 1,
    rooms = 12, min_side = 2, max_side = 8, gap = 2, spread = 3,
    loops = 15,
    stairs = true, numbers = true,
  }
end

local S = defaults()

local function new_seed() return math.random(1, 999999) end
S.seed = new_seed()

local function clamp(v, lo, hi) v = math.floor(v + 0.5) if v < lo then return lo elseif v > hi then return hi end return v end

local function tidy(s)
  s.seed = clamp(s.seed, 1, 999999999)
  s.rooms = clamp(s.rooms, 3, 60)
  s.min_side = clamp(s.min_side, 2, 20)
  s.max_side = clamp(s.max_side, s.min_side, 20)
  s.gap = clamp(s.gap, 1, 10)
  s.spread = clamp(s.spread, 0, 20)
  s.loops = clamp(s.loops, 0, 100)
  return s
end

-- "DG1-48213-12-2-8-2-3-15-1-1": version, seed, rooms, sides, gap, spread, loops, stairs, numbers
local function code_of(s)
  return table.concat({ VERSION, s.seed, s.rooms, s.min_side, s.max_side, s.gap, s.spread, s.loops,
    s.stairs and 1 or 0, s.numbers and 1 or 0 }, "-")
end

local function parse_code(text)
  local parts = {}
  for p in string.gmatch((text or ""):gsub("%s", ""), "[^%-]+") do parts[#parts + 1] = p end
  if parts[1] ~= VERSION or #parts < 10 then return nil, "not a dungeon code (they look like " .. code_of(defaults()) .. ")" end
  local n = {}
  for i = 2, 10 do
    n[i] = tonumber(parts[i])
    if not n[i] then return nil, "part " .. i .. " of the code is not a number" end
  end
  return tidy {
    seed = n[2], rooms = n[3], min_side = n[4], max_side = n[5], gap = n[6], spread = n[7], loops = n[8],
    stairs = n[9] == 1, numbers = n[10] == 1,
  }
end

-- ---- random numbers: Park-Miller, exact in Lua's doubles ----

local function rng(seed)
  local state = seed % 2147483646 + 1
  local r = {}
  function r.next()
    state = (state * 48271) % 2147483647
    return state / 2147483647
  end
  function r.int(a, b) return a + math.floor(r.next() * (b - a + 1)) end
  return r
end

-- ---- a binary heap for the corridor search ----

local function heap()
  local h, n = {}, 0
  local q = {}
  function q.push(pri, v)
    n = n + 1
    h[n] = { pri, v }
    local i = n
    while i > 1 do
      local p = math.floor(i / 2)
      if h[p][1] <= h[i][1] then break end
      h[p], h[i] = h[i], h[p]
      i = p
    end
  end
  function q.pop()
    if n == 0 then return nil end
    local top = h[1]
    h[1] = h[n]; h[n] = nil; n = n - 1
    local i = 1
    while true do
      local l, r, m = i * 2, i * 2 + 1, i
      if l <= n and h[l][1] < h[m][1] then m = l end
      if r <= n and h[r][1] < h[m][1] then m = r end
      if m == i then break end
      h[m], h[i] = h[i], h[m]
      i = m
    end
    return top[2]
  end
  function q.size() return n end
  return q
end

-- ---- the dungeon as plain data ----

local function key(x, y) return x * 65536 + y end

local DIRS = { { 1, 0, "e" }, { -1, 0, "w" }, { 0, 1, "s" }, { 0, -1, "n" } }

-- rooms grown as a cluster: each new room goes beside one already placed,
-- gap to gap + spread cells from it, so neighbours are close and corridors
-- short. a room that finds no place after many tries allows a wider spread
local function place_rooms(s, r)
  local rooms = {}
  local function fits(x, y, w, h)
    for _, o in ipairs(rooms) do
      if x - s.gap <= o.x1 and x + w - 1 + s.gap >= o.x0 and y - s.gap <= o.y1 and y + h - 1 + s.gap >= o.y0 then return false end
    end
    return true
  end
  local function add(x, y, w, h)
    rooms[#rooms + 1] = { x0 = x, y0 = y, x1 = x + w - 1, y1 = y + h - 1 }
  end
  add(0, 0, r.int(s.min_side, s.max_side), r.int(s.min_side, s.max_side))
  local spread = s.spread
  while #rooms < s.rooms do
    local placed = false
    for _ = 1, 300 do
      local w, h = r.int(s.min_side, s.max_side), r.int(s.min_side, s.max_side)
      local a = rooms[r.int(1, #rooms)]
      local d = s.gap + 1 + r.int(0, spread)
      local side = r.int(1, 4)
      local x, y
      if side == 1 then x, y = a.x1 + d, r.int(a.y0 - h + 1, a.y1)
      elseif side == 2 then x, y = a.x0 - d - w + 1, r.int(a.y0 - h + 1, a.y1)
      elseif side == 3 then x, y = r.int(a.x0 - w + 1, a.x1), a.y1 + d
      else x, y = r.int(a.x0 - w + 1, a.x1), a.y0 - d - h + 1 end
      if fits(x, y, w, h) then add(x, y, w, h); placed = true; break end
    end
    if not placed then spread = spread + 2 end
  end
  -- the top-left corner at 0, 0
  local mx, my = 1e9, 1e9
  for _, rm in ipairs(rooms) do mx = math.min(mx, rm.x0); my = math.min(my, rm.y0) end
  for _, rm in ipairs(rooms) do
    rm.x0, rm.x1, rm.y0, rm.y1 = rm.x0 - mx, rm.x1 - mx, rm.y0 - my, rm.y1 - my
    rm.cx, rm.cy = (rm.x0 + rm.x1) / 2, (rm.y0 + rm.y1) / 2
  end
  return rooms
end

-- which rooms join: a minimum spanning tree (every room reachable), then a
-- few of the shortest other links for loops
local function links(s, r, rooms)
  local n = #rooms
  local function dist(a, b) return math.abs(rooms[a].cx - rooms[b].cx) + math.abs(rooms[a].cy - rooms[b].cy) end
  local inside, best, from = { [1] = true }, {}, {}
  for i = 2, n do best[i] = dist(1, i); from[i] = 1 end
  local out, used = {}, {}
  for _ = 2, n do
    local pick
    for i = 2, n do if not inside[i] and (not pick or best[i] < best[pick]) then pick = i end end
    inside[pick] = true
    out[#out + 1] = { from[pick], pick }
    used[from[pick] .. ":" .. pick] = true; used[pick .. ":" .. from[pick]] = true
    for i = 2, n do
      if not inside[i] and dist(pick, i) < best[i] then best[i] = dist(pick, i); from[i] = pick end
    end
  end
  local extra = math.floor(n * s.loops / 100 + 0.5)
  if extra > 0 then
    local cands = {}
    for a = 1, n do for b = a + 1, n do
      if not used[a .. ":" .. b] then cands[#cands + 1] = { a, b, dist(a, b) } end
    end end
    table.sort(cands, function(p, q) if p[3] ~= q[3] then return p[3] < q[3] end if p[1] ~= q[1] then return p[1] < q[1] end return p[2] < q[2] end)
    local pool = {}
    for i = 1, math.min(#cands, extra * 3) do pool[i] = cands[i] end
    for _ = 1, math.min(extra, #pool) do
      local c = table.remove(pool, r.int(1, #pool))
      out[#out + 1] = { c[1], c[2] }
    end
  end
  return out
end

-- the cell just outside room a's wall, on the side facing room b, and the
-- side it leaves by
local function exit_of(r, a, b)
  local dx, dy = b.cx - a.cx, b.cy - a.cy
  if math.abs(dx) >= math.abs(dy) then
    local y = r.int(a.y0, a.y1)
    if dx >= 0 then return a.x1 + 1, y, a.x1, y, "e" else return a.x0 - 1, y, a.x0, y, "w" end
  else
    local x = r.int(a.x0, a.x1)
    if dy >= 0 then return x, a.y1 + 1, x, a.y1, "s" else return x, a.y0 - 1, x, a.y0, "n" end
  end
end

-- the cheapest 4-way path from (sx, sy) to (tx, ty) around rooms: turning
-- costs extra (straight corridors), running along a corridor already dug
-- costs less (corridors share). nil when there is none
local function dig(blocked, dug, box, sx, sy, tx, ty, turn)
  local open = heap()
  local cost, prev, at = {}, {}, {}
  local function sk(x, y, d) return key(x, y) * 8 + d end
  local start = sk(sx, sy, 0)
  cost[start] = 0
  at[start] = { sx, sy }
  open.push(math.abs(tx - sx) + math.abs(ty - sy), { sx, sy, 0, start })
  while open.size() > 0 do
    local cur = open.pop()
    local x, y, d, k = cur[1], cur[2], cur[3], cur[4]
    if x == tx and y == ty then
      local path = {}
      while k do
        path[#path + 1] = at[k]
        k = prev[k]
      end
      return path
    end
    local base = cost[k]
    for i, dir in ipairs(DIRS) do
      local nx, ny = x + dir[1], y + dir[2]
      if nx >= box.x0 and nx <= box.x1 and ny >= box.y0 and ny <= box.y1 and not blocked[key(nx, ny)] then
        local step = dug[key(nx, ny)] and 0.6 or 1
        -- a new cell beside another corridor or a room would merge with it
        -- into a wide blob: keep a cell between, except at the two ends
        if not dug[key(nx, ny)] and math.abs(nx - sx) + math.abs(ny - sy) > 1 and math.abs(nx - tx) + math.abs(ny - ty) > 1 then
          for _, e in ipairs(DIRS) do
            local k2 = key(nx + e[1], ny + e[2])
            if blocked[k2] then step = step + 3 elseif dug[k2] and not (nx + e[1] == x and ny + e[2] == y) then step = step + 3 end
          end
        end
        if d ~= 0 and d ~= i then step = step + turn end
        local nk = sk(nx, ny, i)
        local c = base + step
        if not cost[nk] or c < cost[nk] then
          cost[nk] = c
          prev[nk] = k
          at[nk] = { nx, ny }
          open.push(c + math.abs(tx - nx) + math.abs(ty - ny), { nx, ny, i, nk })
        end
      end
    end
  end
  return nil
end

-- the whole dungeon: rooms, corridor cells, joins (room edges opened), the
-- order rooms are numbered in
local function generate(s)
  local r = rng(s.seed)
  local rooms = place_rooms(s, r)
  local blocked = {}
  local box = { x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9 }
  for _, rm in ipairs(rooms) do
    for x = rm.x0, rm.x1 do for y = rm.y0, rm.y1 do blocked[key(x, y)] = true end end
    box.x0 = math.min(box.x0, rm.x0 - 4); box.y0 = math.min(box.y0, rm.y0 - 4)
    box.x1 = math.max(box.x1, rm.x1 + 4); box.y1 = math.max(box.y1, rm.y1 + 4)
  end
  local dug, cells, joins = {}, {}, {}
  local graph = {}
  for i = 1, #rooms do graph[i] = {} end
  for _, l in ipairs(links(s, r, rooms)) do
    local a, b = rooms[l[1]], rooms[l[2]]
    local ax, ay, arx, ary, aside = exit_of(r, a, b)
    local bx, by, brx, bry, bside = exit_of(r, b, a)
    local path = dig(blocked, dug, box, ax, ay, bx, by, 4)
    if path then
      for _, c in ipairs(path) do
        local k = key(c[1], c[2])
        if not dug[k] then dug[k] = true; cells[#cells + 1] = c end
      end
      joins[#joins + 1] = { x = arx, y = ary, side = aside }
      joins[#joins + 1] = { x = brx, y = bry, side = bside }
      graph[l[1]][#graph[l[1]] + 1] = { l[2], #path }
      graph[l[2]][#graph[l[2]] + 1] = { l[1], #path }
    end
  end
  -- number rooms by how far they are from the start room (the top-left one)
  local start = 1
  for i, rm in ipairs(rooms) do
    if rm.cy + rm.cx < rooms[start].cy + rooms[start].cx then start = i end
  end
  local far, done = { [start] = 0 }, {}
  for _ = 1, #rooms do
    local pick
    for i in pairs(far) do if not done[i] and (not pick or far[i] < far[pick]) then pick = i end end
    if not pick then break end
    done[pick] = true
    for _, e in ipairs(graph[pick]) do
      local d = far[pick] + e[2]
      if not far[e[1]] or d < far[e[1]] then far[e[1]] = d end
    end
  end
  local order = {}
  for i = 1, #rooms do order[i] = i end
  table.sort(order, function(p, q)
    local fp, fq = far[p] or 1e9, far[q] or 1e9
    if fp ~= fq then return fp < fq end
    return p < q
  end)
  return { rooms = rooms, cells = cells, dug = dug, joins = joins, order = order, box = box }
end

-- ---- drawing it with the map API ----

local function room_at(rooms, x, y)
  for _, rm in ipairs(rooms) do
    if x >= rm.x0 and x <= rm.x1 and y >= rm.y0 and y <= rm.y1 then return true end
  end
  return false
end

local function draw(b, s, g)
  for _, rm in ipairs(g.rooms) do b.room(rm.x0, rm.y0, rm.x1, rm.y1) end
  for _, c in ipairs(g.cells) do b.floor(c[1], c[2], c[1], c[2]) end
  -- corridor walls: every corridor edge onto nothing. edges onto a room keep
  -- the room's wall, except where the corridor joins it
  for _, c in ipairs(g.cells) do
    for _, dir in ipairs(DIRS) do
      local nx, ny = c[1] + dir[1], c[2] + dir[2]
      if not g.dug[key(nx, ny)] and not room_at(g.rooms, nx, ny) then b.wall(c[1], c[2], dir[3]) end
    end
  end
  for _, j in ipairs(g.joins) do b.wall(j.x, j.y, j.side, false) end
  for n, i in ipairs(g.order) do
    local rm = g.rooms[i]
    if s.numbers then b.label{ x = rm.x0, y = rm.y0, text = tostring(n) } end
    if s.stairs and n == 1 then b.stair(rm.x1, rm.y1, "up") end
    if s.stairs and n == #g.order and n > 1 then b.stair(rm.x1, rm.y1, "down") end
  end
  -- what made it: on this map, for regenerate. under dm, so players never get it
  b.set_data{ dm = { code = code_of(s) } }
end

-- ---- the panel ----

local panel = dm.panel { id = "dungeon", title = "dungeon generator", width = 300 }
local redraw

local button
if dm.is_dm() then
  button = dm.bar.button { id = "dungeon", label = "dungeon", tip = "the dungeon generator", on_click = function() panel.toggle(); redraw() end }
end

-- the open map's code when it is a generated dungeon
local function open_code()
  local d = dm.map.data()
  return d.dm and d.dm.code or nil
end

local function open_id()
  for _, m in ipairs(dm.maps.list()) do if m.open then return m.id end end
end

local function build_on(id, step, s)
  local g = generate(s)
  local ok, err = pcall(dm.maps.build, id, step, function(b) draw(b, s, g) end)
  if not ok then dm.status("dungeon generator: " .. tostring(err), "error") return false end
  return true
end

local function generate_new()
  local id, why = dm.maps.create{ name = "dungeon " .. S.seed }
  if not id then dm.status("dungeon generator: " .. why, "warning") return end
  if build_on(id, "generate dungeon " .. S.seed, S) then
    dm.maps.open(id)
    dm.status("dungeon " .. S.seed .. ": " .. code_of(S), "success")
  end
end

-- the open map again, with a new seed and the panel's other settings
local function regenerate()
  if not open_code() then dm.status("regenerate works on a map the generator made: open one first", "warning") return end
  S.seed = new_seed()
  local id = open_id()
  local box = dm.map.bounds()
  local ok, err = pcall(dm.maps.build, id, "regenerate dungeon " .. S.seed, function(b)
    if box then b.erase(box.x0 - 2, box.y0 - 2, box.x1 + 2, box.y1 + 2, { fix_walls = false }) end
    draw(b, S, generate(S))
  end)
  if not ok then dm.status("dungeon generator: " .. tostring(err), "error") return end
  dm.status("dungeon " .. S.seed .. ": " .. code_of(S), "success")
end

local function set(field) return function(v) S[field] = v; tidy(S); redraw() end end

function redraw()
  if not panel.shown() then if button then button.set { active = false } end return end
  local here = open_code()
  panel.set {
    { kind = "section", title = "seed", description = "the same seed and settings make the same dungeon" },
    { kind = "row",
      { kind = "number", label = "seed", value = S.seed, min = 1, max = 999999999, on_change = set("seed") },
      { kind = "button", label = "new seed", on_click = function() S.seed = new_seed(); redraw() end } },
    { kind = "textbox", label = "dungeon code", value = code_of(S),
      tip = "send this to another DM: pasting it here gives the same dungeon. it holds the seed and every setting",
      on_change = function(t)
        local s, why = parse_code(t)
        if not s then dm.status("dungeon code: " .. why, "error") return end
        S = s
        redraw()
        dm.status("dungeon code loaded: seed " .. S.seed, "success")
      end },
    { kind = "section", title = "rooms" },
    { kind = "number", label = "rooms", value = S.rooms, min = 3, max = 60, on_change = set("rooms") },
    { kind = "row",
      { kind = "number", label = "smallest side", value = S.min_side, min = 2, max = 20, on_change = set("min_side") },
      { kind = "number", label = "largest side", value = S.max_side, min = 2, max = 20, on_change = set("max_side") } },
    { kind = "row",
      { kind = "number", label = "cells between rooms", value = S.gap, min = 1, max = 10, on_change = set("gap"),
        tip = "the least space between two rooms" },
      { kind = "number", label = "extra space", value = S.spread, min = 0, max = 20, on_change = set("spread"),
        tip = "how much farther apart neighbouring rooms may be: low for short corridors, high for long halls" } },
    { kind = "section", title = "corridors" },
    { kind = "number", label = "extra links for loops (%)", value = S.loops, min = 0, max = 100, on_change = set("loops") },
    { kind = "section", title = "extras" },
    { kind = "toggle", label = "stairs up in room 1, down in the last", value = S.stairs, on_change = set("stairs") },
    { kind = "toggle", label = "room numbers (DM only labels)", value = S.numbers, on_change = set("numbers") },
    { kind = "divider" },
    { kind = "row",
      { kind = "button", label = "generate", style = "primary", slow = true, tip = "a new map with a dungeon from these settings", on_click = generate_new },
      { kind = "button", label = "regenerate", slow = true, enabled = here ~= nil,
        tip = "redraw the open generated map with a new seed (one undo step)", on_click = regenerate } },
    { kind = "text", style = "muted", text = here and ("this map: " .. here) or "the open map was not made by the generator" },
  }
  if button then button.set { active = true } end
end

-- switching to a generated map brings its settings into the panel
local shown_map
dm.on("map_changed", function()
  local id = open_id()
  if id ~= shown_map then
    shown_map = id
    local c = open_code()
    local s = c and parse_code(c)
    if s then S = s end
  end
  redraw()
end)

redraw()
