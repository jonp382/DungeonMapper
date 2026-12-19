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
    rooms = 12, min_side = 3, max_side = 8, gap = 2, spread = 3,
    loops = 15,
    style = "mixed", wind = 50, width = "mixed",
    stairs = true, numbers = true,
    -- joins: a weight per door type (by name, the code keeps the names) and
    -- for "open, no door"; hidden: that type's doors start DM only
    open = 2,
    doors = {},
  }
end

-- the campaign's door types, with their default weights: standard 6, the
-- rest 1, and secret-looking types hidden
local function default_doors()
  local out = {}
  for _, t in ipairs(dm.campaign.door_types()) do
    local n = t.name
    out[#out + 1] = { name = n, weight = n == "standard" and 6 or 1, hidden = string.find(string.lower(n), "secret") ~= nil }
  end
  return out
end

local S = defaults()
S.doors = default_doors()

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
  s.wind = clamp(s.wind, 0, 100)
  s.open = clamp(s.open, 0, 99)
  for _, d in ipairs(s.doors) do d.weight = clamp(d.weight, 0, 99) end
  return s
end

local STYLES = { "straight", "winding", "mixed" }
local WIDTHS = { "5 ft", "10 ft", "mixed" }
local function index_of(list, v) for i, x in ipairs(list) do if x == v then return i end end return #list end

-- a door type's name in a code: letters and digits as they are, the rest %XX
local function esc(n) return (string.gsub(n, "[^%w]", function(c) return string.format("%%%02X", string.byte(c)) end)) end
local function unesc(n) return (string.gsub(n, "%%(%x%x)", function(h) return string.char(tonumber(h, 16)) end)) end

-- "DG1-48213-12-2-8-2-3-15-3-50-3-1-1-2-standard.6,secret.1h": version,
-- seed, rooms, sides, gap, spread, loops, corridor style, winding, width,
-- stairs, numbers, open weight, door types (name.weight, h when hidden)
local function code_of(s)
  local doors = {}
  for _, d in ipairs(s.doors) do doors[#doors + 1] = esc(d.name) .. "." .. d.weight .. (d.hidden and "h" or "") end
  return table.concat({ VERSION, s.seed, s.rooms, s.min_side, s.max_side, s.gap, s.spread, s.loops,
    index_of(STYLES, s.style), s.wind, index_of(WIDTHS, s.width), s.stairs and 1 or 0, s.numbers and 1 or 0,
    s.open, table.concat(doors, ",") }, "-")
end

local function parse_code(text)
  local parts = {}
  for p in string.gmatch((text or ""):gsub("%s", ""), "[^%-]+") do parts[#parts + 1] = p end
  if parts[1] ~= VERSION or #parts < 14 then return nil, "not a dungeon code (they look like " .. code_of(defaults()) .. ")" end
  local doors = {}
  for item in string.gmatch(parts[15] or "", "[^,]+") do
    local name, w, h = string.match(item, "^([^%.]+)%.(%d+)(h?)$")
    if not name then return nil, "the door part \"" .. item .. "\" is not name.weight" end
    doors[#doors + 1] = { name = unesc(name), weight = tonumber(w), hidden = h == "h" }
  end
  local n = {}
  for i = 2, 14 do
    n[i] = tonumber(parts[i])
    if not n[i] then return nil, "part " .. i .. " of the code is not a number" end
  end
  return tidy {
    seed = n[2], rooms = n[3], min_side = n[4], max_side = n[5], gap = n[6], spread = n[7], loops = n[8],
    style = STYLES[n[9]] or "mixed", wind = n[10], width = WIDTHS[n[11]] or "mixed",
    stairs = n[12] == 1, numbers = n[13] == 1,
    open = n[14], doors = doors,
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
  local gap = s.gap + (s.width == "5 ft" and 0 or 1)
  local function fits(x, y, w, h)
    for _, o in ipairs(rooms) do
      if x - gap <= o.x1 and x + w - 1 + gap >= o.x0 and y - gap <= o.y1 and y + h - 1 + gap >= o.y0 then return false end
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
      local d = gap + 1 + r.int(0, spread)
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
    rm.cells = {}
    for x = rm.x0, rm.x1 do for y = rm.y0, rm.y1 do rm.cells[#rm.cells + 1] = { x, y } end end
    rm.has = function(x, y) return x >= rm.x0 and x <= rm.x1 and y >= rm.y0 and y <= rm.y1 end
    rm.walled = function() return true end
  end
  return rooms
end

-- which rooms join: the shortest links that make every room reachable
-- (Kruskal), then a few of the shortest other links for loops. pre: pairs
-- already joined (a drawn map's doors), counted as linked, never dug
local function links(s, r, rooms, pre)
  local n = #rooms
  local function dist(a, b) return math.abs(rooms[a].cx - rooms[b].cx) + math.abs(rooms[a].cy - rooms[b].cy) end
  local up = {}
  for i = 1, n do up[i] = i end
  local function find(i) while up[i] ~= i do up[i] = up[up[i]]; i = up[i] end return i end
  local used = {}
  for _, p in ipairs(pre or {}) do
    up[find(p[1])] = find(p[2])
    used[p[1] .. ":" .. p[2]] = true; used[p[2] .. ":" .. p[1]] = true
  end
  local pairs_ = {}
  for a = 1, n do for b = a + 1, n do pairs_[#pairs_ + 1] = { a, b, dist(a, b) } end end
  table.sort(pairs_, function(p, q) if p[3] ~= q[3] then return p[3] < q[3] end if p[1] ~= q[1] then return p[1] < q[1] end return p[2] < q[2] end)
  local out, rest = {}, {}
  for _, p in ipairs(pairs_) do
    local fa, fb = find(p[1]), find(p[2])
    if fa ~= fb then
      up[fa] = fb
      out[#out + 1] = { p[1], p[2] }
    elseif not used[p[1] .. ":" .. p[2]] then
      rest[#rest + 1] = p
    end
  end
  local extra = math.floor(n * s.loops / 100 + 0.5)
  local pool = {}
  for i = 1, math.min(#rest, extra * 3) do pool[i] = rest[i] end
  for _ = 1, math.min(extra, #pool) do
    local c = table.remove(pool, r.int(1, #pool))
    out[#out + 1] = { c[1], c[2] }
  end
  return out
end

local SIDES = {
  n = { 0, -1, 1, 0 }, s = { 0, 1, 1, 0 }, e = { 1, 0, 0, 1 }, w = { -1, 0, 0, 1 },
}  -- outward step, then the step along the wall to a 10 ft join's second cell

-- the sides of room a to try, the one facing room b first
local function side_order(a, b)
  local dx, dy = b.cx - a.cx, b.cy - a.cy
  local h = dx >= 0 and "e" or "w"
  local v = dy >= 0 and "s" or "n"
  local hb = h == "e" and "w" or "e"
  local vb = v == "s" and "n" or "s"
  if math.abs(dx) >= math.abs(dy) then return { h, v, vb, hb } end
  return { v, h, hb, vb }
end

-- room a's opening toward room b: a room cell on a walled side with nothing
-- outside, the cell outside it where the corridor starts, the side, and
-- wide when the next cell along (right or below) can open too (10 ft).
-- corridors leaving by the same side share its opening and branch outside
local function exit_of(r, a, b, w, exits, blocked)
  exits[a] = exits[a] or {}
  for _, side in ipairs(side_order(a, b)) do
    if exits[a][side] then return exits[a][side] end
    local d = SIDES[side]
    local open = function(x, y)
      return a.has(x, y) and not blocked[key(x + d[1], y + d[2])] and a.walled(x, y, side)
    end
    local one, two = {}, {}
    for _, c in ipairs(a.cells) do
      if open(c[1], c[2]) then
        one[#one + 1] = c
        if open(c[1] + d[3], c[2] + d[4]) then two[#two + 1] = c end
      end
    end
    local list = (w == 2 and #two > 0) and two or one
    if #list > 0 then
      local c = list[r.int(1, #list)]
      local e = { ox = c[1] + d[1], oy = c[2] + d[2], x = c[1], y = c[2], side = side, wide = list == two and w == 2 }
      exits[a][side] = e
      return e
    end
  end
  return nil
end

-- the cells a corridor's centre cell (x, y) fills: itself, and for 10 ft the
-- cells right, below and right-below (a 2 by 2 brush)
local function brush(x, y, w)
  if w == 1 then return { { x, y } } end
  return { { x, y }, { x + 1, y }, { x, y + 1 }, { x + 1, y + 1 } }
end

-- the cheapest 4-way path for a corridor's centre from (sx, sy) to (tx, ty)
-- around rooms: turning costs extra (straight corridors), running along a
-- corridor already dug costs less (corridors share). nil when there is none
local function dig(blocked, dug, box, sx, sy, tx, ty, turn, w)
  -- what a new centre cell costs beyond its step: one whose brush or the
  -- ring around it touches a room or another corridor would merge into a
  -- wide blob, so corridors keep a cell apart, except near their two ends
  local pen = {}
  local function penalty(x, y)
    local k = key(x, y)
    if pen[k] then return pen[k] end
    local p = 0
    if math.abs(x - sx) + math.abs(y - sy) > w and math.abs(x - tx) + math.abs(y - ty) > w then
      for ox = -1, w do for oy = -1, w do
        local inner = ox >= 0 and ox < w and oy >= 0 and oy < w
        local k2 = key(x + ox, y + oy)
        if blocked[k2] then p = p + (inner and 8 or 3)
        elseif not inner and dug[k2] and (ox == -1 or ox == w) ~= (oy == -1 or oy == w) then p = p + 3 end
      end end
    end
    pen[k] = p
    return p
  end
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
        table.insert(path, 1, at[k])
        k = prev[k]
      end
      return path
    end
    local base = cost[k]
    for i, dir in ipairs(DIRS) do
      local nx, ny = x + dir[1], y + dir[2]
      if nx >= box.x0 and nx <= box.x1 and ny >= box.y0 and ny <= box.y1 and not blocked[key(nx, ny)] then
        local step = dug[key(nx, ny)] and 0.6 or (1 + penalty(nx, ny))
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

-- a winding corridor passes through a few points pushed off the straight
-- line, at random to either side; how many and how far follow the setting
local function waypoints(r, blocked, box, ax, ay, bx, by, wind)
  local len = math.abs(bx - ax) + math.abs(by - ay)
  local n = math.floor(len / 6 * wind / 100 + 0.5)
  if n < 1 then return {} end
  n = math.min(n, 4)
  local horiz = math.abs(bx - ax) >= math.abs(by - ay)
  local reach = math.max(1, math.floor(len * 0.35 * wind / 100 + 0.5))
  local out = {}
  for k = 1, n do
    local t = k / (n + 1)
    for _ = 1, 6 do
      local off = r.int(1, reach) * (r.int(0, 1) == 0 and -1 or 1)
      local x = math.floor(ax + (bx - ax) * t + 0.5)
      local y = math.floor(ay + (by - ay) * t + 0.5)
      if horiz then y = y + off else x = x + off end
      local clear = x > box.x0 and x < box.x1 and y > box.y0 and y < box.y1
      for ox = -1, 2 do for oy = -1, 2 do if blocked[key(x + ox, y + oy)] then clear = false end end end
      if clear then out[#out + 1] = { x, y }; break end
    end
  end
  return out
end

-- a corridor's centre line from one exit to the other: straight, or through
-- winding points (dropped when the path through them can not be dug)
local function corridor(r, s, blocked, dug, box, ax, ay, bx, by, w, winding)
  if winding then
    local pts = waypoints(r, blocked, box, ax, ay, bx, by, s.wind)
    if #pts > 0 then
      local line, from = {}, { ax, ay }
      pts[#pts + 1] = { bx, by }
      local ok = true
      for _, p in ipairs(pts) do
        local seg = dig(blocked, dug, box, from[1], from[2], p[1], p[2], 1.5, w)
        if not seg then ok = false break end
        for i = (#line == 0) and 1 or 2, #seg do line[#line + 1] = seg[i] end
        from = p
      end
      if ok then return line end
    end
  end
  return dig(blocked, dug, box, ax, ay, bx, by, 4, w)
end

-- corridors between rooms (each with cells, has, walled, cx, cy) around
-- the blocked cells: corridor cells, joins (each a room edge to open, with a
-- door picked by weight or none), and graph (room to room, path lengths)
local function corridors(s, r, rooms, blocked, box, pre)
  local dug, cells, joins = {}, {}, {}
  local graph = {}
  for i = 1, #rooms do graph[i] = {} end
  local function fill(x, y)
    local k = key(x, y)
    if not dug[k] and not blocked[k] then dug[k] = true; cells[#cells + 1] = { x, y } end
  end
  -- the room edges a corridor opens: the exit's, and for 10 ft its
  -- neighbour along the wall when the corridor filled the cell outside it
  local joined = {}
  local function join(e)
    local jk = e.x .. "," .. e.y .. e.side
    if joined[jk] then return end
    joined[jk] = true
    local d = SIDES[e.side]
    joins[#joins + 1] = { x = e.x, y = e.y, side = e.side,
      wide = e.wide and dug[key(e.ox + d[3], e.oy + d[4])] or nil }
  end
  local exits = {}
  for _, l in ipairs(links(s, r, rooms, pre)) do
    local a, b = rooms[l[1]], rooms[l[2]]
    -- width: 5 ft, 10 ft, or mixed: 10 ft, sometimes with a 5 ft choke point
    local w = s.width == "5 ft" and 1 or 2
    local style = s.style
    if style == "mixed" then style = r.next() < 0.5 and "winding" or "straight" end
    local ea = exit_of(r, a, b, w, exits, blocked)
    local eb = exit_of(r, b, a, w, exits, blocked)
    local path = ea and eb and corridor(r, s, blocked, dug, box, ea.ox, ea.oy, eb.ox, eb.oy, w, style == "winding")
    if path then
      local c0, c1 = 0, -1
      if s.width == "mixed" and #path >= 7 and r.next() < 0.35 then
        local run = r.int(2, math.min(4, #path - 6))
        c0 = r.int(4, #path - 2 - run)
        c1 = c0 + run - 1
      end
      for i, c in ipairs(path) do
        for _, p in ipairs(brush(c[1], c[2], (i >= c0 and i <= c1) and 1 or w)) do fill(p[1], p[2]) end
      end
      join(ea)
      join(eb)
      graph[l[1]][#graph[l[1]] + 1] = { l[2], #path }
      graph[l[2]][#graph[l[2]] + 1] = { l[1], #path }
    end
  end
  -- what each opening gets: a door type by weight, or nothing (open)
  local total = s.open
  for _, d in ipairs(s.doors) do total = total + d.weight end
  for _, j in ipairs(joins) do
    if total > 0 then
      local roll = r.next() * total
      for _, d in ipairs(s.doors) do
        roll = roll - d.weight
        if roll < 0 then j.door = d break end
      end
    end
  end
  return { cells = cells, dug = dug, joins = joins, graph = graph }
end

-- the whole dungeon: rooms and their corridors, and the order rooms are
-- numbered in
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
  local g = corridors(s, r, rooms, blocked, box)
  local graph = g.graph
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
  g.rooms, g.order, g.box = rooms, order, box
  return g
end

-- the rooms drawn on the open map, for connect: their cells, the cells of
-- every floor (corridors go around them), and the pairs a door already joins
local function drawn_rooms()
  local list = dm.map.rooms()
  local rooms, at, blocked = {}, {}, {}
  for i, rm in ipairs(list) do
    local set, sx, sy = {}, 0, 0
    for _, c in ipairs(rm.cells) do
      local k = key(c.x, c.y)
      set[k] = true; at[k] = i; blocked[k] = true
      sx = sx + c.x; sy = sy + c.y
    end
    local cells = {}
    for _, c in ipairs(rm.cells) do cells[#cells + 1] = { c.x, c.y } end
    rooms[i] = { cells = cells, cx = sx / #rm.cells, cy = sy / #rm.cells,
      has = function(x, y) return set[key(x, y)] == true end,
      walled = function(x, y, side) return dm.map.wall_at(x, y, side) end }
  end
  local m = dm.map.read{ kinds = { "floor", "doors", "vertex_doors" } }
  for _, c in ipairs(m.floor or {}) do blocked[key(c.x, c.y)] = true end
  local pre = {}
  local function joined(x1, y1, x2, y2)
    local a, b = at[key(x1, y1)], at[key(x2, y2)]
    if a and b and a ~= b then pre[#pre + 1] = { a, b } end
  end
  for _, d in ipairs(m.doors or {}) do
    if d.side == "n" then joined(d.x, d.y, d.x, d.y - 1) else joined(d.x, d.y, d.x + 1, d.y) end
  end
  for _, v in ipairs(m.vertex_doors or {}) do
    if v.horizontal then joined(v.x - 1, v.y, v.x - 1, v.y - 1); joined(v.x, v.y, v.x, v.y - 1)
    else joined(v.x - 1, v.y - 1, v.x, v.y - 1); joined(v.x - 1, v.y, v.x, v.y) end
  end
  local box = dm.map.bounds()
  if box then box = { x0 = box.x0 - 8, y0 = box.y0 - 8, x1 = box.x1 + 8, y1 = box.y1 + 8 } end
  return rooms, blocked, pre, box
end

-- ---- drawing it with the map API ----

-- the corridors: floor, walls, and each join opened or given its door
local function draw_corridors(b, g)
  for _, c in ipairs(g.cells) do b.floor(c[1], c[2], c[1], c[2]) end
  -- corridor walls: every corridor edge onto nothing or onto a room (floor
  -- beside floor would join them), then the joins open
  for _, c in ipairs(g.cells) do
    for _, dir in ipairs(DIRS) do
      if not g.dug[key(c[1] + dir[1], c[2] + dir[2])] then b.wall(c[1], c[2], dir[3]) end
    end
  end
  -- door types the code names but this campaign lacks become its first type
  local have, first = {}, nil
  for _, t in ipairs(dm.campaign.door_types()) do have[t.name] = true; first = first or t.name end
  local function along(j)
    if j.side == "n" or j.side == "s" then return j.x + 1, j.y end
    return j.x, j.y + 1
  end
  for _, j in ipairs(g.joins) do
    local d = j.door
    if not d then
      b.wall(j.x, j.y, j.side, false)
      if j.wide then local px, py = along(j); b.wall(px, py, j.side, false) end
    else
      local opts = { type = have[d.name] and d.name or first, hidden = d.hidden }
      if j.wide then
        -- 10 ft: the app's corner door, centered across the two cells
        local vx, vy, horiz
        if j.side == "n" then vx, vy, horiz = j.x + 1, j.y, true
        elseif j.side == "s" then vx, vy, horiz = j.x + 1, j.y + 1, true
        elseif j.side == "e" then vx, vy, horiz = j.x + 1, j.y + 1, false
        else vx, vy, horiz = j.x, j.y + 1, false end
        b.vertex_door(vx, vy, horiz, opts)
      else
        b.door(j.x, j.y, j.side, opts)
      end
    end
  end
end

local function draw(b, s, g)
  for _, rm in ipairs(g.rooms) do b.room(rm.x0, rm.y0, rm.x1, rm.y1) end
  draw_corridors(b, g)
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

local doors_rows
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

-- connect: corridors between the rooms drawn on the open map, with the
-- panel's corridor and door settings and a new seed each time (one undo
-- step: Ctrl+Z and connect again for another try)
local function connect()
  if dm.map.kind() ~= "drawn" then dm.status("connect works on drawn maps, not picture maps", "warning") return end
  local rooms, blocked, pre, box = drawn_rooms()
  if #rooms < 2 or not box then dm.status("connect needs at least two rooms drawn on the open map", "warning") return end
  S.seed = new_seed()
  local g = corridors(S, rng(S.seed), rooms, blocked, box, pre)
  if #g.cells == 0 then dm.status("nothing to connect: the rooms are already joined, or there is no way between them", "warning") redraw() return end
  local ok, err = pcall(dm.map.build, "connect rooms", function(b) draw_corridors(b, g) end)
  if not ok then dm.status("dungeon generator: " .. tostring(err), "error") return end
  local n = 0
  for _ in ipairs(g.joins) do n = n + 1 end
  dm.status("connected " .. #rooms .. " rooms: " .. n .. " openings", "success")
  redraw()
end

local function set(field) return function(v) S[field] = v; tidy(S); redraw() end end

-- a row per door type: its weight and the hidden tick
doors_rows = function()
  local col = { kind = "column" }
  for _, d in ipairs(S.doors) do
    col[#col + 1] = { kind = "row",
      { kind = "number", label = d.name, value = d.weight, min = 0, max = 99,
        on_change = function(v) d.weight = v; tidy(S); redraw() end },
      { kind = "toggle", label = "hidden", value = d.hidden, on_change = function(v) d.hidden = v; redraw() end } }
  end
  if #S.doors == 0 then col[1] = { kind = "text", style = "muted", text = "this campaign has no door types" } end
  return col
end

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
    { kind = "choice", label = "style", options = STYLES, value = S.style, on_change = set("style"),
      tip = "straight: L and Z bends; winding: snaking; mixed: some of each" },
    { kind = "number", label = "winding (%)", value = S.wind, min = 0, max = 100, on_change = set("wind"),
      tip = "how much winding corridors snake" },
    { kind = "choice", label = "width", options = WIDTHS, value = S.width, on_change = set("width"),
      tip = "mixed: mostly 10 ft, with the odd 5 ft stretch as a choke point" },
    { kind = "number", label = "extra links for loops (%)", value = S.loops, min = 0, max = 100, on_change = set("loops") },
    { kind = "section", title = "doors", description = "what goes where a corridor meets a room, by weight. hidden: those doors start DM only (secret doors)" },
    doors_rows(),
    { kind = "number", label = "open, no door", value = S.open, min = 0, max = 99, on_change = set("open") },
    { kind = "section", title = "extras" },
    { kind = "toggle", label = "stairs up in room 1, down in the last", value = S.stairs, on_change = set("stairs") },
    { kind = "toggle", label = "room numbers (DM only labels)", value = S.numbers, on_change = set("numbers") },
    { kind = "divider" },
    { kind = "row",
      { kind = "button", label = "generate", style = "primary", slow = true, tip = "a new map with a dungeon from these settings", on_click = generate_new },
      { kind = "button", label = "regenerate", slow = true, enabled = here ~= nil,
        tip = "redraw the open generated map with a new seed (one undo step)", on_click = regenerate } },
    { kind = "text", style = "muted", text = here and ("this map: " .. here) or "the open map was not made by the generator" },
    { kind = "section", title = "connect", description = "join the rooms drawn on the open map with corridors, using the corridor and door settings above. rooms a door already joins count as joined; nothing in the rooms changes but the openings. one undo step: Ctrl+Z and connect again for another try" },
    { kind = "button", label = "connect rooms", slow = true, on_click = connect },
  }
  if button then button.set { active = true } end
end

-- ---- for other addons (a game): make a dungeon on a new map ----

-- make{ code, seed, rooms, min_side, max_side, gap, spread, loops, style,
-- wind, width, stairs, numbers, name, open }: a dungeon code, or the
-- defaults, with any of those settings over it. returns
-- { map, code, rooms = { { number, x0, y0, x1, y1, cells } ... in number
-- order }, first = 1, last }, or nil and why
local function make(o)
  o = type(o) == "table" and o or {}
  local s
  if o.code then
    local why
    s, why = parse_code(o.code)
    if not s then return nil, why end
  else
    s = defaults()
    s.doors = default_doors()
    s.seed = new_seed()
  end
  for _, k in ipairs({ "seed", "rooms", "min_side", "max_side", "gap", "spread", "loops", "wind", "open" }) do
    if type(o[k]) == "number" then s[k] = o[k] end
  end
  if o.style then s.style = STYLES[index_of(STYLES, o.style)] end
  if o.width then s.width = WIDTHS[index_of(WIDTHS, o.width)] end
  if o.stairs ~= nil then s.stairs = o.stairs and true or false end
  if o.numbers ~= nil then s.numbers = o.numbers and true or false end
  tidy(s)
  local id, why = dm.maps.create{ name = type(o.name) == "string" and o.name or ("dungeon " .. s.seed) }
  if not id then return nil, why end
  local g = generate(s)
  local ok, err = pcall(dm.maps.build, id, "generate dungeon " .. s.seed, function(b) draw(b, s, g) end)
  if not ok then return nil, tostring(err) end
  if o.open then dm.maps.open(id) end
  local rooms = {}
  for n, i in ipairs(g.order) do
    local rm = g.rooms[i]
    local cells = {}
    for y = rm.y0, rm.y1 do for x = rm.x0, rm.x1 do cells[#cells + 1] = { x = x, y = y } end end
    rooms[n] = { number = n, x0 = rm.x0, y0 = rm.y0, x1 = rm.x1, y1 = rm.y1, cells = cells }
  end
  return { map = id, code = code_of(s), rooms = rooms, first = 1, last = #rooms }
end

if dm.is_dm() then dm.provide { make = make } end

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
