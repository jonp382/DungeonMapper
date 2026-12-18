# Dungeon Mapper

A desktop dungeon mapper for old-school tabletop games. Draw rooms, walls, doors and stairs on a 5 ft grid, label them, and move pawns for your party and the things they meet. Everything runs offline on your own computer.

![overview](./images/overview.png)

## Getting started

For a full guide with a short video of every tool, open **Help → Help Article** in the app (it opens in your browser), or open [`help/index.html`](help/index.html) from this repository.

**Updates:** a few seconds after it opens, the app asks GitHub for the latest release and, only if there is a newer one, says so in the status bar. **Help → Check for Updates** shows your version, the latest one and what changed, with a button that opens the release page. The app never downloads or installs anything; get the new version from the release page yourself. The startup check can be turned off in settings.

Run the `DungeonMapper` program for your system (Windows or Linux). There is nothing to install, and the app keeps its maps and settings in folders next to the program.

- **Pan:** right-click or middle-click and drag
- **Right-click** (without dragging) on something for a menu of what you can do with it. A pawn: add or remove statuses, open, change, show or hide for players, sight or measure from it, copy, delete. A door: open, closed or locked, its type, show or hide, delete it (with or without its wall). A stair: its direction, delete. A wall: add a door, delete it. A label: edit its text, let players edit it, show or hide, copy, delete. An object: change type, rotate, bring to front or send to back (which object draws on top), its own look, show or hide, copy, delete. An image: turn it, fit / fill / stretch, picture size, show or hide, copy, delete. Inside a selected area: copy, cut, delete, reveal or hide its floor, show or hide its items for players, open all or close all its doors (locked doors stay locked; with more than one door type it asks which types, all ticked to start), save its pawns as a formation. Empty map: paste here, place the last pawn or deploy the last formation here, ping, sight from here, reveal or hide the room, zoom to fit, player view preview. When things are stacked (a pawn on an object), the top one's menu has the others under **below**. In a session, players get menus for their own pawns, labels they can edit and images, plus ping and zoom on the empty map.
- **Zoom:** mouse wheel
- **Pick a tool:** click it in the toolbar, or press its letter. The toolbar is grouped: select; map building (room, polygon, floor, wall, door, stair, erase), which the small arrow folds away during play (their letters still work); placing (pawn, object, label, image); reading the map (measure, sight); and reveal.
- **Side panel:** shows the tool's settings (titled like "door tool"), or the item you clicked (titled like "door at 12,7", on a tinted band with a link back to the tool). Clicking on nothing goes back to the tool.
- **Status bar:** the line at the bottom left flashes with each message. Red means something failed or was refused, orange means nothing happened (a step is missing), green means a save, export, join or host worked, and pink is a player's change during a session.

## Tools

| Tool | Key | What it does |
| --- | --- | --- |
| Select | S | Click something to edit it. Drag a pawn, object, label or image to move it (a pawn landing on another swaps them). A clicked object, label or image gets the same handles as in its own tool: drag a handle to resize. Drag on empty space, or Shift+drag from anywhere, to select an area. Drag inside the selection to move it (R or Shift+R turns it while you drag, Esc cancels), or copy, cut or paste it. **Pawns only** makes the drag move just the pawns. The clear clipboard button drops the clipboard and the paste ghost. |
| Room | R | Drag a rectangle to make a walled room. Drawing over an existing room merges the two. |
| Polygon | N | Click grid points to outline an odd-shaped room. Click the first point again, or press Enter, to finish. |
| Floor | F | Paint floor by dragging a rectangle, or flood fill the room you click. |
| Wall | W | Press on one grid point and release on another to draw a wall line. |
| Door | D | Click a wall to place a door. Click a door to change its type or state. Close open doors shuts every open door of one type on the map in one step. |
| Stair | T | Click or drag to place stairs, then pick which way they go. |
| Label | L | Click to place a label, or drag to make one that spans an area. Click a label to edit it, drag its handles to resize it, or drag it to move it. |
| Erase | E | Remove things, and choose what the eraser takes. |
| Grid | none | Picture maps: lines the map's cells up with the grid painted in the picture. Has no key by default; set one in the hotkeys settings if you want. |
| Pawn | P | Place pawns from your library onto the map. Click a placed pawn to open it, or drag it to move it. Shift+drag a box around several pawns, then drag inside it to move them (R turns them while you drag, Esc cancels). |
| Object | O | Pick an object type, such as a statue, and drag out its size on the map. Click an object to change its name or look, drag its handles to resize it, or drag it to move it. Shift+drag places one over another object. |
| Image | B | Choose a picture from your images folder, then click to place it at its own size or drag a box. Click an image to change it, drag its handles to resize it, or drag it to move it. See [Images](#images). |
| Measure | G | Drag to measure a distance, or Shift+drag for a spell radius. See [Measuring](#measuring). |
| Sight | K | Shows what a pawn can see, and what it could shoot past other pawns. See [Line of Sight](#line-of-sight). |
| Reveal | H | Chooses what players will see: reveal or hide floor, mark items DM only. See [Reveal](#reveal). |

You can change the tool letters, and the zoom to fit key, in the hotkeys menu.

## Other shortcuts

| Keys | Action |
| --- | --- |
| Z | Zoom to fit |
| I | Deploy the last formation you used |
| \ (backslash) | Ping the cell under the cursor (see [sessions](#playing-together-sessions)) |
| Ctrl+S | Save |
| Ctrl+Z / Ctrl+Y | Undo / redo |
| Ctrl+C / Ctrl+X / Ctrl+V | Copy, cut, paste at the cursor |
| R / Shift+R | Rotate what you are pasting or moving |
| Ctrl+F | Search pawns |
| Delete | Delete the item you clicked, or, with a region selected, choose what in it to delete |
| Shift+Delete | Delete everything in the selected region, without asking |
| Esc | Cancel what you are doing, or close a menu |
| F9 | Show or hide the frame rate counter |

## Campaigns and maps

A save file is a campaign. One campaign can hold many maps, such as one per dungeon level. Switch between them from the toolbar, and use the maps menu to add, rename, reorder, export or delete them. You can also bring a map in from another file.

**Picture maps:** the maps menu's **+ picture map...** adds a map drawn on a picture (a painted or rendered map: png, jpg, webp, gif or bmp), named after the file. Pawns, objects, labels and the other tools work on it as on any map, and anything you draw goes on top of the picture. The picture is saved once inside the campaign's `.map` file. Adding one opens the **grid** tool (last in the building tools) to line the cells up with the grid painted in the picture: set how many painted cells your box spans, then drag a box exactly over them (more cells is more accurate). The boxes in the side panel fine tune the pixels per cell and the offset. The color and strength of the grid tool's cell lines and the color of its box are in settings (picture map > grid tool). Each change is one undo step. Pawns and other items stay on their cells, so the picture moves under them; line the grid up before placing things. Every tool works on picture maps; settings > picture map > tools can leave some out of the toolbar while a picture map is open (drawn maps always show them all). The [reveal tool](#reveal) works on the picture itself, and players only ever get the parts you reveal.

![maps](./images/maps.png)

Each campaign has its own:

- **Door types:** named door colors, such as locked or secret. A type marked **see-through** (the portcullis starts that way) lets the sight tool see past its doors when they are closed.
- **Pawn statuses:** rings drawn around a pawn, such as poisoned or asleep. A pawn can have several: its ring splits into one colored arc per status, with a small gap between them (the **pawn status gap** setting, in degrees).
- **Affiliations:** pawn colors by side, such as party or enemy.

Any of these can be exported, and they can be imported from another campaign or map file. Importing only adds names you don't have yet. It never changes the ones you already made.

## Pawns

Pawns are tokens for characters and monsters. Each one can have a name, a picture and an affiliation color. Statuses belong to each pawn on the map, not to the pawn type: click a placed pawn and use **add status** to pick from a searchable menu (as many as you like; each click adds one and the menu stays open), and new pawns start with none. The ✕ beside a status removes it. Your pawn library lets you search, sort, mark favorites and quickly reach recently used pawns. In the pawn tool's list, heroes come first in each group. In pawn management (Manage, Pawns) the list is grouped by affiliation under headers you can click to fold or unfold; the tick on a header selects that whole group, and the **all / favorites / on map / unused** chips filter the list. A pawn marked as a hero can only appear once in the campaign, and placing it again moves it. The library can be exported and imported too.

![pawns](./images/pawns.png)

### Formations

A formation saves where a group of pawns stand relative to each other, such as your party's marching order. In the pawn panel, use **+ new** under formations and drag a box around the pawns on the map, then type a name.

Click **deploy** and the formation follows the cursor as a ghost. R or Shift+R turns it, and a click places everyone in one step. Heroes move there from wherever they are, even another map, and keep their status. Other pawns get a new copy. If another pawn is in the way, that cell turns red and nothing is placed until you move the ghost. Landing outside a room is allowed with a warning. Esc cancels.

Click a formation to open it. Tick or untick members to leave someone out (all, none and heroes chips, skip by status, and groups by affiliation help with big formations). You can also rename it, update it from a new area, or delete it. By default, `I` deploys the last formation you used.

![formation](./images/formation.png)

### Turn tracking

Each status on a pawn is either **permanent** (a checkbox) or has a **turns** box with how many turns it has left. Adding a status fills in its default, set in the **turns** column of the statuses tab in pawn management (permanent unless you change it).

Click **start combat** at the bottom left to start counting turns on the open map. **Pass turn** counts every timed status down by one; one that reaches 0 is removed and "<status> wore off!" floats up over the pawn. Heroes count down wherever they are. **End combat** removes every timed status (permanent ones stay) and hides the counter. Each of these is one undo step. Pass turn can also have a hotkey (unset by default, in the hotkeys menu).

While a map is in combat, a small **combat tracker** floats over the top left of the map. It lists every pawn on the map, grouped by affiliation, with its statuses as colored dots and the turns left, and a box to tick once the pawn has gone this round. The title shows the turn and how many have gone. Pass turn unticks everyone. Click a row to find the pawn on the map, drag the title to move the tracker and use the arrow to fold it. **Pass turn** and **end combat** buttons sit under the list as well as at the bottom left, and fold away with it. Each tick is an undo step and is saved with the map, so undoing a pass turn brings back who had gone.

A status's arc on the pawn's ring runs down with its turns: full at 6 or more turns left (and for permanent statuses), then a sixth shorter each turn, keeping its start and pulling back its end.

When you zoom in close, each status on a pawn gets a small circle in its color beside the ring with the turns it has left (99+ past 99). A permanent status shows ∞, or no circle if you turn **timers for permanent statuses** off in settings; **status turn timers** shows them on every pawn, or with **hover only** just on the pawn under the mouse (any tool), and **timer distance** sets how far out they sit (0% on the ring, 50% just touching it, 100% clear of it). With names on, a pawn's name sits inside its circle, low down, out of the timers' way. In a session, players see the turn number and the "wore off" text, but only the DM runs the turns.

## Objects

Objects are things in a room that take up space, such as statues, paintings or reliefs. Like pawns, you make the types first in the objects menu (Manage, Objects), then place them. One type can be placed at any size, so one statue can be 5x5 ft and another 10x15 ft.

Each type has a look: a solid color, a gradient, a radial fade, stripes, a checker, an outline, or a picture. It can also have a border, with its own color and thickness, and show its name or initials. A picture is saved once in the campaign file however many objects use it. Pictures can be PNG, JPG, WEBP, GIF or BMP, and transparent parts show the map through unless you pick a fill color to go behind them. A placed object uses its type's look unless you turn off "use the type's look" for it and give it its own. A placed object can also have its own name.

The object panel lists your types with how many are on the map and a button that jumps to each one. The select, move, copy and paste, rotate and erase tools work on objects too. Rotating swaps an object's width and height. The eraser removes any object it touches when "objects" is on.

![objects](./images/objects.png)

## Images

The image tool puts pictures on the map: room art, a handout, a painted floor. Pictures are never saved in the map file. The map keeps only which file it is (its place in the images folder plus a fingerprint of its content), so maps stay small and the same picture can be used anywhere.

- **Images folder:** set it in settings (Images). Point it at the folder your group shares, for example a shared drive. Each computer picks its own path to it, so drive letters do not matter. A settings import keeps this computer's folder.
- **Placing:** choose a picture (PNG, JPG, WEBP, GIF or BMP). A picture from outside the images folder can be copied into it, since the other computers could not find it otherwise. A click places it at its own size (100 picture pixels per 5 ft cell); a drag places it in the box you drag. The panel lists the pictures already on the map, click one to place more.
- **An image's view:** **fit** shows all of the picture, **fill** covers the box and crops what does not fit, **stretch** fills the box exactly. **Keep shape while resizing** (on for new images) keeps the box close to the picture's proportions when you drag the handles. **Turn left / right**, **picture size** (back to its own size), **replace picture**, **place more** and delete. The **hidden / visible** badge by the title flips whether players see it.
- If a picture is renamed or moved inside the folder, it is still found by its fingerprint. A picture that can not be found, or a computer with no images folder, shows a dashed box with the file name, which you can still move, resize or delete. **Reload pictures** in the panel picks up files that changed.
- In a session, an image is shown to players unless it is DM only. Unlike other items it does not need revealed floor under it, so handouts beside the map work.
- Images draw over doors and under labels and pawns. Select, move, copy and paste, rotate (which turns the picture too), erase ("images" filter) and the reveal tool work on them.

## Measuring

The measure tool only reads the map. It never changes anything, adds an undo step or counts as an unsaved change. Distances show in cells and feet (5 ft per cell).
- Ends snap to cell centers. The "cell corners" chip in the side panel snaps them to grid corners instead, and "free" puts them exactly where you click (handy on picture maps).
- A measurement stays on screen until you press Esc, switch tools, start a new one or click **clear**. The color and shading strength are in settings.
- **Keep on map** leaves the current measurement on its map and starts a new one. Kept measurements show in every tool, each with a one line label (a radius counts the pawns inside it as they move). The measure panel lists them with ✕ to remove one and **clear kept** for all. They are never sent to players or saved, and go when you close the app.

- **Distance:** drag between two points. The readout shows the straight line distance and its horizontal and vertical parts.
![linear](./images/measure_linear.png)

- **Waypoints:** Ctrl+click or Ctrl+drag adds another leg from the end of the line. The readout shows the current leg and the path total.
![waypoint](./images/measure_waypoint.png)


- **Spell radius:** Shift+drag from any spot, a pawn included. The radius snaps to whole cells and ignores walls. Cells whose center is inside the circle are shaded, and the pawns in them get a ring. The side panel lists those pawns by affiliation.

![radial](./images/measure_radial.png)

- **Pawn to pawn:** drag from one pawn onto another to get the distance between them (with the centers chip on).
![pawn2pawn](./images/measure_pawn2pawn.png)


## Line of Sight

The sight tool shows everything a pawn can see. It is for the DM only: players in a session can not use it and never see it.

- Click a pawn to see from it. Click an empty cell to see from there, as if a pawn stood on it. Sight is from the center of the cell.
- What it can see is tinted **green**. The other colors are for acting on a target, such as shooting: **orange** where one pawn is in the way (over an ally's shoulder), **red** where two or more are. Every pawn counts, whoever's side it is on. The shading is exact, so a cell that is partly visible is partly shaded.
- Turn off **obstruction detection** in the panel to treat the viewer as a light source instead. Pawns don't count, so there is no orange or red, and the hover line says lit instead of clear. Walls and closed doors still block it. It stays off until you turn it back on or close the app.
- Walls, closed and locked doors (DM only doors too) and the edge of the floor block sight. Open doors and stairs do not. Objects are ignored: some block and some do not, so judge those yourself.
- A closed door of a **see-through** type (set in the door presets; a portcullis, for example) does not block. It counts as one thing in the way, like a pawn: orange behind it, red with a pawn as well. The hover line says "1 door in the way" or "1 door and 1 pawn in the way". Door padding widens it like an open door, and the widened part counts as the door. In light source mode, light passes it.
- The **sight: door padding** setting removes extra wall on each side of an open door (in inches, default 0), so pawns can peek around corners. It never goes past the wall's corner or a closed door.
- Everything it can not see is dimmed.
- Hover over a cell for a line to its center, labelled clear, 1 pawn in the way, 2 pawns in the way, blocked or out of range.
- Drag a pawn with the tool to move it (one undo step, like the select tool). The sight follows the pawn while you drag, so you can find where it needs to stand.
- The **range** slider runs from 5 to 240 ft in 5 ft steps, starting at 120 ft. Type any value from 1 to 240 in the box under it. Shift+scroll changes it too. It is kept until you close the app.
- Opening a door, moving a pawn or undoing updates it straight away. Esc or a tool switch clears it. Nothing is saved.
- The three colors, how strong the tint is (30 percent by default) and how dark the dimming is (40 percent by default, in the dim color) are in settings.

## Reveal

The reveal tool marks what players are allowed to see. It is the groundwork for multiplayer, where the DM hosts and players only ever receive what has been revealed. Every change is one undo step and is saved with the map.

- **Cells** shows or hides floor. **Box** drags a rectangle (a click is one cell), **room** fills the room you click up to its walls (doors count as walls), and **circle** drags out from a center. **Reveal whole map** and **hide whole map** do every floor cell at once.
- **Items** marks labels, doors, objects, pawns and images **visible** or **DM only** with a box. Tick which kinds the box changes. A DM only item is never shown to players, even on revealed floor.
- New items start DM only, except pawns with the **Player** affiliation, which start visible. Maps made before this tool load with every item visible and nothing revealed.
- Each door, label, pawn, object and image view shows a badge by its title: pink **hidden** (DM only) or grey **visible**. Click it to flip.
- While the tool is selected, hidden floor is dimmed (using the dim color and darkness from settings) and DM only items have a dashed pink outline.
- **Picture maps:** **picture** takes the place of **cells**. Shapes: **box** (a click is one cell), **circle** (drag from the center), **polygon** (click corners; click the first one or press Enter to finish, Backspace drops the last corner, Esc cancels), **brush** (paint; shift+scroll or the slider sizes it) and **region**. Shapes snap to the grid (the **snap to the grid** switch; hold Alt to do the opposite for one shape) and Shift flips reveal / hide for one shape. **Reveal whole map** and **hide whole map** ask first. While the tool is selected the hidden parts of the picture are dimmed.
- **Prepared regions** (picture maps): with the **region** shape, click corners to trace an area ahead of play, such as a room; it becomes a region named "region 1" and so on, and its view opens. With the reveal tool selected every region is outlined and named on the map and the one under the mouse is highlighted. Click a region (region shape) to open its view: rename it, write **notes** (what is in the room, DM only), the **visible** / **hidden** badge, reveal, hide, delete (which removes only the outline). Right-click one for the same. The select tool also opens a region when nothing else is on that cell. Regions and their notes never go to players.
- **View > Player view preview** (or the button in the reveal panel) shows exactly what players would be sent: revealed floor, the walls and doors around it, and the visible items on it. Nothing can be edited while it is on; panning, zooming, saving, undo and redo still work. Esc or picking a tool returns to editing.

## Playing together (sessions)

The DM can host a session for players on the same network (home wifi or LAN). Players see only what the DM reveals with the [reveal tool](#reveal); hidden rooms, DM only items and anything they use (secret door types, hidden monsters' pawns) never leave the DM's computer. On a picture map players get the picture in pieces with every hidden pixel wiped, never the picture itself, and items show where their cell's center is revealed. Only the DM can save. Players can move, place and set the status of Player pawns, keep formations of them, and add and edit labels players may edit; everything else only the DM changes.

- **Host:** Session > Host a session. Give it a name, an optional code players must type, and pick the **map shown to players**. That pick is separate from the map you have open, so you can prepare the next level while players stay on the current one. The window shows the address players join at and who has joined. Every reveal, door you open or pawn you move reaches players within a moment.
- **Join:** Session > Join a session. Sessions on your network are listed; click one to join, or type the address and port the DM's window shows. Your name, the address, port and code of the last session you joined are filled in next time (kept on this computer, not in settings exports). Both computers need the same Dungeon Mapper version.
- **While joined** you see the DM's map read only, with the measure tool and panning and zooming. Your own campaign is untouched and comes back when you leave (Session > Leave session) or the DM stops hosting.
- **Your pawns:** pawns with the **Player** affiliation (hero or not) belong to the players. The **pawn** tool shows the DM's pawn menu cut down to Player pawns: search, all / on map, names on map, formations and the list with counts and find buttons. Click a pawn, then an empty revealed floor cell to place it (a hero already on this map moves there and keeps its status; a hero the DM has hidden, or on another map, can not be placed). Click a placed Player pawn to add or remove its statuses. The **pawn** tool drags Player pawns. Shift+drag a box around several, then drag inside it to move them together (R turns them) to empty revealed floor. **Formations** work as for the DM, with Player pawns only: + new and update from area capture them, rename, delete, and deploy with the member checklist (r / shift+r rotates, I deploys the last one). Every change goes to the DM's app, lands on the real map (formations in the DM's campaign) as an undo step and shows for everyone. Ally, Enemy and Neutral pawns, and DM formations with them, only the DM touches. A refused change says why in the status bar. Pawns players can not see never block them, so a refusal never gives one away: a hidden pawn on the cell a player's pawn lands on moves aside to the nearest free floor, still hidden, and the DM's status bar says where it went (one undo step with the move).
- **Managing your pawns:** the **manage** button in the pawn panel opens the pawn management window with only Player pawns. Players can add pawns (always Player pawns), duplicate them, and change their name, colors and image. The affiliation and the hero mark stay the DM's, and players never delete a pawn type (ask the DM). There are no affiliation or status style tabs, no import or export, and no counts from the DM's other maps. Changes go to the DM's campaign (typing is sent after a short pause) and show for everyone.
- **Labels:** joined players have the **label** tool. A label a player adds goes onto the DM's map for everyone (and is saved in the DM's file), marked with the player's name; it shows to players wherever it is. Any player can change (text, size, alignment, color, resize) or delete labels that players can edit; the DM's own labels stay the DM's. The DM's label view has a **players can edit** checkbox to hand any label over or take one back, and shows which player made a label. Each player change is one undo step for the DM.
- **Images:** joined players have the **image** tool and use their own images folder. Any player can place images, and change or delete any image that is not DM only. Each change is one undo step for the DM. A DM only image is never sent to players (the shared folder itself is not hidden from them).
- **Ping:** press backslash (changeable in the hotkeys menu, which now also takes digits and keys like [ ] ; ,) to ping the cell under the cursor. Everyone else in the session sees rings on it and a note at the top right, "Ana pinged 12,7", with a **jump** button. The DM's pings go to the map shown to players, so the DM pings from that map.
- **Hide ui:** while hosting or joined, the **hide ui** button at the right of the status bar hides everything but the status bar (menu, toolbar, map list, side panel, combat tracker), for a screen the table looks at. Hotkeys still work. **show ui** brings it all back, and leaving the session does too.
- The status bar shows the session on the right. The first time you host, your firewall may ask to allow Dungeon Mapper; allow it on private networks. Sessions use port 47320 (TCP) and 47321 (UDP, for the list of sessions).

## Saving and safety

- **Save:** Ctrl+S saves over the file you opened. A new campaign asks where to save it the first time.
- **Files:** campaigns and exported maps are `.map` files. A `.map` is a zip: rename it to `.zip` to see the `campaign.json` (or `map.json`) inside. Older `.json` files still open; Ctrl+S then saves a `.map` with the same name beside the old file and leaves the `.json` alone (if that name is taken, it asks where to save). Pawn, object type, preset and settings exports stay `.json`. The **mapporter** tool (`mapporter <files or folders> [--recursive] [--dry-run]`) turns old `.json` maps into `.map` files beside them and leaves the `.json` files as they were.
- **Autosave:** the app saves a copy every few minutes. You can set the interval in settings. Autosaves go in `maps/autosaves`. Nothing is written when nothing has changed since the last save or autosave. Only the newest 20 are kept (**autosaves to keep** in settings, 0 keeps them all); older ones are deleted after each autosave and when the app starts. Only autosaves are ever deleted, never your saved maps or backups.
- **Exiting:** closing the app with unsaved changes asks whether to save first. Esc cancels.
- **Backups:** whenever you open a file, an untouched copy goes into `maps/backups` first.
- **Undo:** Ctrl+Z and Ctrl+Y undo and redo on one timeline for the whole campaign: every map, the pawn library, formations, object types, door types, statuses, affiliations and the map list (adding, deleting, renaming and moving maps). App settings and hotkeys are not part of it. The Edit menu names the next step ("Undo: moved pawn to (3, 4)"), and the status bar says what was undone. Typing a name or dragging a color is one step once you stop.
- Undoing or redoing a change on another map asks first, then switches to that map. So does a change older than 10 minutes (the **ask before undoing old changes** setting; 0 never asks). Opening a campaign starts a new timeline. Players in a session have no undo; the DM's undo can take back what players did.

## Settings

The settings menu covers grid spacing and colors, how strong the grid lines inside rooms are, map colors, wall thickness, how much wall is cleared next to a door, the sight tool's colors, dimming and door padding, whether to draw with the CPU instead of the graphics card (for a computer where the map goes blank; needs a restart and is never exported), the default label text, the autosave interval, how much memory undo may use (oldest steps are dropped past it, 250 MB by default) and when undo asks first, whether to check for updates on startup, and the images folder. Settings with a range have a slider beside the box and change the map as you drag; the pawn status gap and timer distance show a small pawn so you can see the result. Settings belong to the app, not to a campaign, and can be exported to a file and imported again on another computer.
