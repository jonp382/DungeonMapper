# DungeonMapper addons

An addon is a folder in the `plugins` folder next to DungeonMapper. It holds a
`plugin.json` and Lua code. Turn it on and off in settings → plugins. To run
an edited addon, switch it off and on again; no restart is needed.

`ui-demo/` uses every piece of the addon UI. Start from it.
`dungeon-gen/` builds whole maps with `dm.maps` and `dm.map.build`.

## plugin.json

```json
{ "id": "my-addon", "name": "my addon", "version": "1.0.0", "api": "1.1", "main": "main.lua", "author": "you" }
```

- `id`: lowercase letters, digits and dashes, up to 40 characters, unique.
- `api`: the addon API it was written for. The app runs the same major
  version, with a minor version up to its own. 1.1 added `dm.toast`,
  `p.header`, grid cell `style` / `cell_style` / `on_move`, grid `widths` and
  `check` cells, a text's `color`, a choice's `disabled` and the `color`
  piece: an addon that uses any of them says `"api": "1.1"`. 1.2 added
  `dm.campaign.statuses` / `set_statuses`, pawns' `numbers` (numbered
  statuses), a grid's `cell_height` and `cell_width` and a panel's `scale`: say `"api": "1.2"` to use them.
  1.3 added reading the map: `dm.map.read`, `kind`, `bounds`, `is_floor`,
  `wall_at`, `door_at`, `room_at` and `rooms` (see "Reading the map"), and
  building on it with `dm.map.build` ("Building on the map"), and the
  campaign's other maps with `dm.maps` ("Other maps"), `dm.campaign.door_types`
  and `object_types`, and `slow = true` on clicks (see "UI"): say `"api": "1.3"`.
- `main`: the Lua file that runs when the addon starts.
- `requires` (optional): ids of addons it can not run without, like
  `"requires": ["pf2e"]`. They start first; switching one on in settings
  switches them on too. If one is missing or switched off, this addon does not
  start and settings says why. When one stops, so does this addon.
- `optional` (optional): ids of addons it uses when they are on. They start
  first when they will start at all; this addon runs without them.

## The sandbox

Addons run Lua 5.2 (LuaCSharp) with only the `string`, `table` and `math`
libraries and the basic functions. They have no `io`, `os`, `require`, `load`
or `debug`: no files, no network, nothing outside the API. `print` writes to
the status bar.

A call into an addon has a time limit: 5 s at start, 5 s per event or
click. If it runs past that, or errors, the addon is switched off. Settings →
plugins shows the error with its file and line.

## The API

The main file gets the API as `...`:

```lua
local dm = ...
```

| | |
|---|---|
| `dm.api_version`, `dm.app_version` | strings |
| `dm.status(text, kind)` | a status bar line; kind is `info`, `success`, `warning` or `error` |
| `dm.toast{ text, color, hide_after }` | a one line notice stacked over the map with an ✕ (where settings > plugins > toast position says, top left by default; newest nearest the edge, at most 8). `color` is `#rrggbb` (its border); `hide_after` is seconds, left out it stays until closed. Give your addon a setting for hiding, if it wants one |
| `dm.is_dm()` | false while joined as a player |
| `dm.host_name` | `"host"`: the name the host plays heroes as (`played_by`); no player can join with it |
| `dm.host_plays()` | true while the host plays (View, "play as my heroes"): the map shows only what the host's heroes see and the host moves them as a player, their moves judged like a player's (`player_move` gets `dm.host_name`). Panels stay the DM's: an addon acting for "my heroes" should take only the host's then. False for players |
| `dm.set_host_plays(on)` | the DM: the host plays, or is the DM again (esc and DM tools do that too). false for a player |
| `dm.today()` | the date on this computer, like `"2026-12-12"` |
| `dm.on(event, fn)` | events: `map_changed()`, `setting_changed(key, value)`, `player_action(player, action, data)` (the DM only), `addons_changed()` (an addon came on or went off), `pawn_opened(pawn)` (the user opened a pawn's menu, by clicking it: a window about one pawn can switch to it), `pawn_moved(pawn, from, to)` (a pawn on the open map stands somewhere new: a drag, a player, an addon, an undo; `from` and `to` are `{ x, y }`), `player_move(player, pawn, from, to, route)` (the DM only: a player asks to move a pawn on the open map; return `false, "why"` to refuse, told to that player. `route` is `{ feet, cells, closed_doors, locked_doors }` over only the cells that player has seen, doors they can not see counted as walls, or nil when there is no way; pawns do not block it. The DM's own moves are never asked about), `stop()` |
| `dm.provide{name = fn, ...}` | functions other addons may call (names like `max_hp`) |
| `dm.addon(id)` | another addon's provided functions, or nil when it is off. Only addons named in `requires` or `optional` |
| `dm.emit(name, ...)` | tells the addons that name this one in `requires` or `optional` (and listen) that something happened, now; the arguments are copied as data. Returns how many heard it. Names like `turn_changed` |
| `dm.on("id.event", fn)` | hears another addon's `dm.emit` (like `combat.turn_changed`); the addon must be in `requires` or `optional` |
| `dm.player_name()` | this player's name while joined, else "" |
| `dm.send(action, data)` | a player: sends an action, with a table of data, to the DM's copy of this addon. false when not joined |
| `dm.map.name()` | the open map's name |
| `dm.map.pawns()` | a list of `{ id, x, y, template, name, side, hero, hidden, statuses, numbers }`; numbers: a numbered status's number by name, `{ frightened = 2 }` |
| `dm.map.find_pawn(id)` | centers the map on it |
| `dm.map.data()` | a copy of this addon's data in the open map |
| `dm.map.edit(step, fn(data, map))` | changes it as one undo step named `step`; false for players. `map` changes pawns in the same step (below) |
| `dm.campaign.data()` | a copy of this addon's data for the whole campaign (below) |
| `dm.campaign.edit(step, fn(data))` | changes it as one undo step; false for players |
| `dm.campaign.set_played_by(type_id, name)` | the DM gives a Player pawn type to a joined player, to the host (`dm.host_name`) or with nil to nobody, one undo step. false for players and for other types |
| `dm.campaign.add_pawn_type{ name, side, hero }` | adds a pawn type (side: Player, Ally, Enemy or Neutral) as one undo step: its id, or nil and why (players can not) |
| `dm.campaign.add_object_type{ name, color, border, caption }` | adds an object type (colors `#rrggbb`; `caption = true` writes its name on it) as one undo step: its id, or nil and why (players can not) |
| `dm.campaign.statuses()` | the campaign's status presets: a list of `{ name, color, thickness, turns, numbered, drops }` (turns -1 = permanent; drops: the number goes down one each turn) |
| `dm.campaign.set_statuses(list, step)` | adds statuses, or replaces the ones with the same name (capitals aside; the old name stays, pawns refer to it), as one undo step named `step`: how many, or nil and why (players can not). each `{ name, color = "#rrggbb", thickness = 3, turns = -1, numbered, drops }` |
| `dm.campaign.door_types()` | the campaign's door types: `{ name, color, see_through }` (the names `b.door` takes) |
| `dm.campaign.object_types()` | the campaign's object types: `{ id, name }` (the ids `b.object` takes) |
| `dm.campaign.pawn_types()` | the campaign's pawn types: `{ id, name, side, hero, played_by }` (played_by: the joined player who plays that hero, if any) (players: the ones they were sent) |
| `dm.json.decode(text)` | json text to Lua tables (lists start at 1; a json null leaves a hole). Not json: `nil, why` |
| `dm.json.encode(value)` | a table to json text |
| `dm.files.bundled(name)` | the text of a file shipped in the addon's own folder (its rules tables, 2 MB at most), or `nil, why` |
| `dm.files.open_text { title, extensions = { "json" }, on_open = fn(text, name) }` | asks the user for a text file (2 MB at most). The addon gets its text and name, never the path. Nothing happens if they cancel |
| `dm.map.mark({ [pawn id] = "#rrggbb" })` | glows behind those pawns, on this app only; `{}` clears them |
| `dm.map.read{ area, kinds }` | the open map as tables (below, "Reading the map") |
| `dm.map.build(step, fn(b))` | changes the open map through `b` as one undo step named `step` (below, "Building on the map"): true, or false for players |
| `dm.maps.list()` | the campaign's maps in list order: `{ id, name, kind, open }` (players: only the map they are shown) |
| `dm.maps.read(id, { area, kinds })` | like `dm.map.read`, for any map; nil and why when there is no such map |
| `dm.maps.build(id, step, fn(b))` | like `dm.map.build`, on that map, open or not |
| `dm.maps.create{ name }` | adds an empty drawn map (the name made unique) as one undo step, without opening it: its id. nil and why for players |
| `dm.maps.open(id)` | opens that map, as picking it in the map list does; false when there is none |
| `dm.map.kind()` | `"drawn"` or `"picture"` |
| `dm.map.bounds()` | `{ x0, y0, x1, y1 }` around everything drawn (works as `read`'s area), or nil on an empty map |
| `dm.map.is_floor(x, y)` | true on a room cell or a cell a polygon floor covers |
| `dm.map.wall_at(x, y, side)` | true when that side of the cell has a wall (a door's edge has one too). side is `"n"`, `"e"`, `"s"` or `"w"`; `wall_at{ x, y, side }` works too |
| `dm.map.door_at(x, y, side)` | the door on that edge, `{ x, y, side, type, state, hidden }`, or nil |
| `dm.map.room_at(x, y)` | the cells `{ x, y }` of the room around a floor cell, up to walls and doors; `{}` off the floor |
| `dm.map.rooms()` | every room: `{ cells, x0, y0, x1, y1 }` |
| `dm.map.route(from, to, opts)` | the shortest walk between two cells (each `x, y` or `{ x, y }`), like the route tool: `{ feet, cells, closed_doors, locked_doors, pawns }`, nil when there is no way. Doors and pawns are counted, not walls. `opts`: `pawns = false` ignores pawns, `diagonals = "5-10"` for alternating diagonals (default `"5"`) |
| `dm.map.sees(from, to)` | whether a straight line between the two cells' centers is clear of walls and closed doors (see-through door types let it pass) |
| `dm.map.seen_from(x, y, feet)` | the floor cells seen from a cell out to `feet` (0 or none: as far as walls allow), like sight fog |
| `dm.map.badge({ [pawn id] = { text, color } })` | a short text (24 characters at most) in a dark pill on the middle of those pawns, in its color, on this app only; `{}` clears them |
| `dm.map.float(pawn_id or { x, y }, text, color, seconds)` | combat text ("-5", "+4") that rises and fades over that pawn (or cell: a pawn that is gone), on this app's open map only (nothing is saved or sent: to show it to players, put it in your map data and have each app float it). `color` is `#rrggbb` (white left out); 40 characters at most; `seconds` how long it rises (0.5 to 10, about 2 left out). true when the pawn is on the map (a pawn hidden from a player is not) |
| `dm.hotkey { id, key, on_press }` | a key (`"N"`, `"Space"`, `"F5"`) runs `on_press` on the map; returns a handle with `set(key)` and `remove()`. The app's own keys come first (F9 is its frame rate counter) |
| `dm.statuses.timed(on)` | says this addon counts status turns down. Statuses show turns left and timers only while some addon says so |

### Reading the map

`dm.map.read()` gives the whole open map; `dm.map.read{ area = { x0 = 0, y0 = 0, x1 = 9, y1 = 9 }, kinds = { "walls", "doors" } }`
only what touches those cells (both corners inside), and only those kinds.
Cells are 5 ft, x to the right, y down. What comes back:

| key | |
|---|---|
| `kind` | `"drawn"` or `"picture"` |
| `picture` | a picture map: where the picture sits, `{ x, y, w, h }` in cells |
| `floor` | floor cells, `{ x, y }` (room cells and the cells polygon floors cover) |
| `floor_shapes` | polygon floors: each a list of rings, each ring a list of `{ x, y }` points (cell corners are whole numbers) |
| `walls` | `{ x, y, side }`. An edge is given once, as the `"n"` or `"e"` side of a cell: the south side of (2, 3) is `{ x = 2, y = 4, side = "n" }` |
| `doors` | `{ x, y, side, type, state, hidden }`; state is `"open"`, `"closed"` or `"locked"` |
| `angled_walls` | `{ x1, y1, x2, y2, doors }` between cell corners; doors `{ t, type, state, hidden }`, t from 0 to 1 along the wall |
| `vertex_doors` | doors centered on a cell corner: `{ x, y, horizontal, type, state, hidden }` |
| `stairs` | `{ x, y, direction }`, direction `"up"`, `"down"`, `"left"` or `"right"` |
| `labels` | `{ id, x, y, w, h, text, align, size, color, hidden, players_edit, made_by }`; size 0 fits the box, color is nil for the default |
| `objects` | `{ id, type, x, y, w, h, name, hidden }`; type is the object type's id |
| `images` | `{ id, x, y, w, h, file, fit, turns, hidden }`; file is relative to the images folder |
| `pawns` | as `dm.map.pawns()` |
| `revealed` | the cells players see `{ x, y }` |
| `regions` | prepared reveal regions `{ id, name, notes, points }`, points in cells. The DM's only |

`hidden` is the DM only flag. A player's addon reads the copy of the map the
DM's app sent, so it only ever gets what that player can see: nothing
hidden, no regions.

### Building on the map

```lua
dm.map.build("dig the crypt", function(b)
  b.room(0, 0, 5, 3)                        -- floor with walls round it
  b.floor(6, 1, 9, 1)                       -- a corridor: floor, no walls of its own
  b.door(5, 1, "e", { state = "locked" })
  b.stair(2, 2, "down")
  b.label{ x = 0, y = 0, text = "1", hidden = false }
end)
```

Each `b` call does what the app's own tool does. New doors, labels, objects
and pawns are DM only unless you pass `hidden = false`, like the ones the DM
places. Inside the build, `dm.map.read` and the helpers already see the
changes made so far.

The build is all or nothing. If any `b` call is refused (a door type that does
not exist, a cell taken by a pawn...) or the function errors, the map goes
back to how it was and `dm.map.build` raises an error saying why. A refused
call counts even when the addon caught it with `pcall` inside the build. To
carry on after a refused build, call it with `pcall(dm.map.build, step, fn)`.
Players can not build: for them it does nothing and returns false.

| | |
|---|---|
| `b.room(x0, y0, x1, y1, { merge })` | the room tool: floor with walls round it. `merge = true` opens it to rooms it touches |
| `b.floor(x0, y0, x1, y1)` | the floor tool: floor with no walls of its own; walls inside the rectangle go |
| `b.polygon({ {x, y}, ... }, { merge })` | the polygon tool: a room from cell corners; sides may be angled |
| `b.line(x1, y1, x2, y2)` | the wall line tool: a wall between two cell corners, straight or angled |
| `b.wall(x, y, side, on)` | a wall on one edge; `on = false` takes it away (with its door) |
| `b.door(x, y, side, { type, state, hidden })` | the door tool: a door on an edge, adding the wall if there is none. `type` is a door type's name (default "standard"), `state` `"open"`, `"closed"` (default) or `"locked"`. On an existing door it changes only what you give |
| `b.remove_door(x, y, side)` | takes the door away, the wall stays. false when there was none |
| `b.vertex_door(x, y, horizontal, { type, state, hidden })` | a door centered on a cell corner, across a straight wall |
| `b.angled_door(x1, y1, x2, y2, t, { type, state, hidden })` | a door on the angled wall between those corners, at t (0 to 1) along it |
| `b.stair(x, y, direction)` | direction `"up"`, `"down"` (default), `"left"` or `"right"` |
| `b.remove_stair(x, y)` | false when there was none |
| `b.label{ x, y, w, h, text, align, size, color, hidden, players_edit }` | a label; returns its id |
| `b.object{ type, x, y, w, h, name, hidden }` | an object; type is an object type's id. Returns its id |
| `b.pawn{ type, x, y, hidden }` | a pawn of that pawn type (an id from `dm.campaign.pawn_types`) on an empty cell; returns its id. A hero is one of a kind: placing it again moves it, and placing one that stands on another map moves it here (statuses kept). Heroes are shown to players unless `hidden` |
| `b.move_pawn(id, x, y)` | moves the pawn with that id to an empty cell, everything else kept; false when there is no such pawn on this map |
| `b.remove(id)` | takes away the label, object, image or pawn with that id; false when none has it |
| `b.fog{ radius, own_view }` | sight fog on this map: players see what their heroes see, out to `radius` feet (default 30, 0: as far as walls allow); `own_view = true` gives each player only their own heroes' view. `b.fog(false)` turns it off. Not on picture maps |
| `b.data()`, `b.set_data(t)` | this addon's data on the map being built (like `dm.map.data`), read and replaced in the same undo step: what made the map, so a later click can redo it. An empty table removes it |
| `b.stamp{ from, area, x, y, rotate, mirror }` | copy and paste: copies `area` `{ x0, y0, x1, y1 }` of the map with id `from` (this one too) and pastes it with its top-left on `x, y`. Instead of `area`, `room = { x, y }` copies only the room around that cell, and `cells = { {x, y}, ... }` only those cells: what stands on them and the walls and doors on their edges, nothing of the rooms around them (their bounding box's top-left goes on `x, y`). Floor, walls, doors, stairs, labels, objects, images and pawns come along, hidden ones stay hidden. `mirror = "x"` flips left and right, `"y"` top and bottom, then `rotate` turns it clockwise by 90, 180 or 270. Text and pictures are moved, not mirrored. An area holding a hero is refused |
| `b.erase(x0, y0, x1, y1, { kinds, fix_walls })` | the eraser. `kinds` limits it to some of `"floor"`, `"walls"`, `"stairs"`, `"labels"`, `"pawns"`, `"objects"`, `"images"`; `fix_walls` (default true) walls the floor left at the rectangle's edge |
| `b.reveal(cells, on)` | shows cells `{ {x, y}, ... }` to players, or hides them with `on = false`. On a drawn map only floor is revealed; on a picture map each cell's square of the picture. Returns how many |

Edges take `(x, y, side)` or `{ x, y, side }`, with side `"n"`, `"e"`, `"s"` or `"w"`.

### Other maps

Each map has an id that is saved with it and stays the same when the map is
renamed or moved in the list, so an addon can keep it in its data: "the
prefab rooms are on map 3f9c0a1b2d4e". A map copied into a campaign that
already has its id gets a new one.

```lua
local prefabs
for _, m in ipairs(dm.maps.list()) do
  if m.name == "prefab rooms" then prefabs = m.id end
end
local new = dm.maps.create{ name = "level 2" }
dm.maps.build(new, "generate level 2", function(b)
  b.stamp{ from = prefabs, area = { x0 = 0, y0 = 0, x1 = 5, y1 = 4 }, x = 20, y = 10, rotate = 90 }
end)
dm.maps.open(new)
```

### Map data

Map data is saved in the map file under the addon's id, and the map keeps it
even when the addon is not installed. Players get a copy with two things
removed:

- the `dm` key, at the top and in each pawn's entry
- entries in `pawns` (keyed by pawn id) for pawns they can't see

Data must be saveable: tables, strings, numbers and booleans. Functions and
tables that hold themselves can't be saved.

### Campaign data

Map data stays with its map. Campaign data is for what follows characters from
map to map: it is saved in the campaign file and undone like anything else.
Keep each character under `characters`, by pawn type id (a placed pawn's
`template`):

```lua
dm.campaign.edit("Ana's sheet", function(d)
  d.characters = d.characters or {}
  d.characters[pawn.template] = { hp = 20 }
  d.dm = { ... }                     -- never sent to players
end)
```

Players get only the characters of **Player** pawn types (never another side),
without any `dm` part, and everything else in the data except `dm`.
`map_changed` also fires when campaign data changes.

### Other addons

Each addon runs on its own, so a call to another addon copies its arguments
and results as data (tables, strings, numbers, booleans): a table it changes
is its copy, and functions can not be passed.

```lua
-- pf2e's plugin.json:  (nothing)        -- it provides:
dm.provide { hp = function(type_id) return current, max end }

-- combat's plugin.json:  "optional": ["pf2e"]
local function hp_of(type_id)
  local pf = dm.addon("pf2e")        -- ask each time: it can be switched off
  if pf then return pf.hp(type_id) end
end
dm.on("addons_changed", redraw)
```

An error in the called addon is an error in the caller (`pcall` catches it,
the called addon stays on). Running past the time limit stops the called addon.
Addons calling each other more than 8 deep is an error.

### Status turns

Inside `dm.map.edit`, the second argument changes pawns' statuses in the same
undo step:

```lua
dm.map.edit("next turn", function(d, map)
  local gone = map.tick({ id1, id2 })   -- timed statuses count down one; at 0 they wear off
  map.clear_timed(all_ids)              -- timed statuses removed (end of combat)
  -- both return what wore off: { { pawn = id, status = "fear" }, ... }
end)
```

"Wore off" text shows over the pawns, for players too. If the function errors,
the statuses are put back with the rest.

### Players to the DM

Only the DM changes the map. A player's copy of an addon asks the DM's copy
with `dm.send("action", { ... })`, and the DM's copy decides:

```lua
dm.on("player_action", function(player, action, data)
  if action ~= "done" then return false, "no action " .. action end
  dm.map.edit(player .. " is done", function(d) ... end)
  return true
end)
```

If the handler returns `false, "reason"`, the player is told the reason. The
player is also told if the DM doesn't have the addon on. The data can be at
most 16 KB. The `ui-demo` wave button shows the whole loop.

### UI

The app draws everything in its own style. You describe what you want, and
you redraw by calling `set` again.

Anything clickable (a bar button, a button, a list row, a grid cell) may say
`slow = true` (API 1.3): its click may run for 30 s instead of 5 s before it
is stopped, for heavy work like generating a dungeon. The app does not respond
while it runs, so keep it to clicks the user asked for.

```lua
local b = dm.bar.button { id = "x", label = "turns", tip = "...", active = false, on_click = fn }
b.set { label = "round 2", active = true }   b.remove()

local p = dm.panel { id = "turns", title = "turns", width = 260 }  -- width 160 to 900; scale = 1.25: everything in it bigger (1 to 2, API 1.2)
p.set { ...pieces... }   p.show()   p.hide()   p.toggle()   p.shown()   p.title("t")   p.remove()
p.footer { ...pieces... }   -- pinned under the content, out of its scrolling (what was clicked); p.footer(nil) clears it
p.header { ...pieces... }   -- pinned under the title, over the content, out of its scrolling (search, the panel's own controls); p.header(nil) clears it
p.float("LEVEL 7!", "#f2c94c", "sell")  -- text that rises and fades over the piece with that key (or the title); queued, one at a time

local s = dm.strip { id = "order" }      -- a row under the toolbar, centered, not movable
s.set { ...pieces... }   s.show()   s.hide()   s.shown()   s.remove()

dm.settings.category { title = "my addon",
  { kind = "section", label = "looks" },
  { kind = "toggle", key = "glow", label = "glow", hint = "tooltip", default = true },
  { kind = "number", key = "n", label = "n", default = 3, min = 1, max = 10 },
  { kind = "choice", key = "c", label = "c", options = { "a", "b" }, default = "a" },
  { kind = "color",  key = "col", label = "color", default = "#ffb020" },
  { kind = "text",   key = "t", label = "name", default = "" },
}
dm.settings.get("glow")

dm.pawn_menu.section { title = "my addon", build = function(pawn) return { ...pieces... } end, order = 100 }  -- lower order comes first
```

Bar buttons sit next to the map list. The ones that don't fit go behind ».
Settings categories appear under plugins in settings.

Pieces, for `panel.set`, `strip.set` and pawn menu sections:

| kind | fields |
|---|---|
| `text` | `text`, `style` (`body`, `muted`, `strong`, `label`, `refusal`, `hint`), `color` (`"#rrggbb"`, over the style's) |
| `section` | `title`, `description`, `collapsible` (a click folds the pieces after it, up to the next section; remembered), `collapsed` (starts folded), `key` (its name, if the title changes) |
| `button` | `label`, `style` (`primary`, `danger`, `quiet`), `enabled`, `on_click`, `key` (for `p.float`) |
| `icon` | `icon` (crosshair, sword, shield, star, coin, skull, house, alert, heart, moon, flame, bolt, book, eye), `text` (after it, like `+10`), `color`, `tip` |
| `row` | pieces side by side, as the row's list items (they wrap when there is no room) |
| `column` | pieces stacked, as the column's list items; `width` fixes its width. Two columns in a row make a two-column panel |
| `toggle` | `label`, `value`, `on_change(bool)` |
| `number` | `label`, `value`, `min`, `max`, `relative` (typing `-7` or `+5` changes the value by that much, kept within min and max: damage and healing), `on_change(n)` (runs on enter or leaving the box) |
| `textbox` | `label`, `value`, `placeholder`, `suggestions` (a list of names offered as the user types, like an item catalog), `on_change(text)` |
| `choice` | `label`, `options`, `value`, `on_change(option)`, `style = "dropdown"` (a dropdown instead of chips), `disabled` (options shown greyed out, not pickable), `tip` |
| `color` | `label`, `value` (`"#rrggbb"`, or nil for none), `on_change(hex)`, `clearable` (a "none" button: `on_change("")`), `tip`: the app's color button (presets and a full picker); `on_change` comes once, when the picker closes |
| `list` | `items`, `empty`; each item: `text`, `sub`, `parts` (pieces as the second line, instead of `sub`: icons with numbers), `pawn` (an id: its icon, and a click finds it), `active`, `dim`, `tip`, `on_click`, `right` (pieces) |
| `divider` | |
| `portrait` | `pawn` (an id: its icon), `text`, `sub` (a line under), `active`, `dim`, `tip`, `on_click`. For strips |
| `grid` | `columns` (7), `headers` (over the columns), `items`: cells like list items (`text`, `sub`, `color`, `fill` (a background tint), `outline` (a border color, such as a search match), `icon` (in the top right corner), `active`, `dim`, `tip`, `on_click`); a cell with no `text` is a blank. A calendar month. A cell can have a `style` (below); the grid a `cell_style` (under every cell's own style) and `on_move(from, to)` (cells drag to reorder: drop one on another, 1-based; a press without a drag is still a click). `widths = { 90, 40 }`: those columns fixed in pixels, the grid no wider than they make it (otherwise the columns share the panel's width). `cell_width = 130`: the columns follow the width, as many cells at least that wide as fit (more when the panel is widened), in place of `columns` (API 1.2). `cell_height = 22`: every cell that high in pixels (8 to 200) in place of the usual 40 at least; with `widths` it makes small squares (API 1.2). A cell with `check = true` or `false` is a checkbox; its click is `on_click` |
| `tag` | `text`, `color` (`"#rrggbb"`), `tip`: a small pill in that color (a class, a race). Goes in rows and in a list item's `right` |

#### Grid cell styles

A cell's `style` describes its look; the app draws it. Places and sizes are
fractions of the cell: `x = 0, y = 0` is its top left, `x = 1, y = 1` its
bottom right. Colors are `"#rrggbb"` or `"#rrggbbaa"` (`aa` how solid). A
field it does not know is an error naming it.

```lua
{ text = "12", sub = "2 notes", style = {
    fill = "#5ca9f2",            -- "#rrggbb" a faint tint (text stays readable); "#rrggbbaa" as given
    text_color = "#ffffff", sub_color = "#cccccc", text_align = "center",   -- left (default) or center
    corners = { bottom_right = "#f2c94c" },   -- top_left, top_right, bottom_left, bottom_right: triangles over the fill
    corner_size = 0.35,                       -- their legs, of the cell's height
    icons = { { icon = "star", x = 0.85, y = 0.8, size = 12, color = "#f2c94c" } },  -- centered there, kept inside
    border = { color = "#8fd3ff", width = 2, dash = "dashed" },        -- solid, dashed, dotted; width 0 to 6
    selected_border = { color = "#f2c94c", width = 2 },                -- the picked cell (active)
    shapes = {                                                         -- under the text unless over = true
      { kind = "rect", x = 0, y = 0.9, w = 0.6, h = 0.1, color = "#62c66e" },
      { kind = "circle", x = 0.7, y = 0.1, w = 0.2, h = 0.3, color = "#e8934a", filled = false, width = 2 },
      { kind = "triangle", x1 = 0, y1 = 0, x2 = 0.3, y2 = 0, x3 = 0, y3 = 0.3, color = "#ffffff" },
      { kind = "line", x1 = 0.1, y1 = 0.5, x2 = 0.9, y2 = 0.5, color = "#e05a50", width = 2, over = true },
    },
    hover = { fill = "#5ca9f2a0" },   -- what changes while the mouse is over it (any field but hover)
} }
```

The older cell fields (`fill`, `color`, `outline`, `icon` in the top right)
still work; a style's fields win over them.

Every piece can also have a `tip`.

`addons/combat` is a whole addon built on this: initiative, turns, a strip,
players ending their turn. `addons/ui-demo` shows every piece. Handle methods work with `.` or `:`.
Everything an addon adds goes away when it is switched off.

## What the bundled addons offer other addons

**combat** (the DM's app): `start{ [pawn id] = initiative }` (true, or false and why; one undo step), `join(pawn id, initiative)` (into the fight going on), `active()`, `turn()` (`{ round, side, init, pawns = { ids } }` or nil), `end_turn()` (the new turn), `stop()`, `hp(pawn id)` (hp, max), `set_hp(pawn id, n)`, `set_max(pawn id, n or nil)`, `type_max(pawn type id)`, `set_type_max(pawn type id, n or nil)` (every pawn of that type). Events: `combat.started(turn)`, `combat.turn_changed(turn)`, `combat.ended()`.

**dungeon-gen** (the DM's app): `make{ code, seed, rooms, min_side, max_side, gap, spread, loops, style, wind, width, stairs, numbers, name, open }`: a dungeon on a new map (opened when `open`). Returns `{ map, code, rooms = { { number, x0, y0, x1, y1, cells } ... }, first, last }`, or nil and why.
