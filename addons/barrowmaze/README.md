# barrowmaze (home-brewed)

**This is a home-brewed version of Barrowmaze / Labyrinth Lord, made for a group of friends.**

Requires the `inventory` and `equipment` addons. The `combat` addon, when on,
shows a character's hp from the sheet.

- `rules.json` is made from the spreadsheet with
  `python3 tools/barrowmaze_xlsm.py rules Barrowmaze.xlsm addons/barrowmaze/rules.json`.
- A campaign's current state (characters, things, logs) is imported from a
  file made with `python3 tools/barrowmaze_xlsm.py state Barrowmaze.xlsm barrowmaze-import.json`
  (the DM's barrowmaze button, then "import from the workbook").

The barrowmaze button opens the campaign's parts:

- **sell loot**: the DM sells everyone's loot at once. Each player character
  here is a share of 1, each follower here its own share (0.5 by default);
  untick "here" on a cell for anyone away. Followers take their part as XP;
  the rest is split between the player characters here, into their banks and
  as XP.
- **loot manager**: everyone's loot (player characters, then followers), with
  each one's speed and load, colored by speed (40' green, 30' yellow, 20'
  orange, 10' and 0' red). Add loot to one character (pick them, or click
  their row) or to anyone: the fastest of those who keep their speed with it,
  ties to the one with the most room before their next speed drop. If nobody
  keeps their speed it warns and adds nothing: pick who carries it. Characters
  away and anyone already at 0' are left out of "anyone".
- **spending**: a character spends from their own bank at any time, in rows
  (gp and a kind: spent, frivolous (XP, gp for gp), to group or from group),
  paid in order: a row from the group pot can pay for the rows after it. Each
  row shows the gp remaining after it; spend pays them all as one undo step,
  and is refused at the first row the bank or the pot can not cover.
- **loot log**: what was sold, and when.
- **calendar**: the in-game days a month at a time; click a day for its
  lodging, characters, followers and notes. Ending a day counts everyone's
  days on.
- **grave**: the DM sends a character here from its sheet.
- **guild hall**: offer gold and roll applicants as the workbook does (the pay
  grade is how many digits the offer has). Hiring one makes their pawn type and
  a follower's character; every stat stays editable on the sheet. Talents
  that are a choice (A or B, "this or that", "Choose talent" from the class's
  table, distributable +1s, an elf's +1 to attack or casting) are picked before hiring; a line under height and
  age shows the scores and hp they will hire with. The rolled scores are kept
  as rolled: the background, the talents and a dwarf's +2 HP become named
  bonuses on the sheet (max hp there is the typed one plus HP bonuses). Every
  roll goes in the dice log.
- **spell catalog**: every Barrowmaze spell (wizard, priest, necromancer,
  ranger remedies, bard) in a grid, tinted by list, with DC 10 + tier. Search
  names and descriptions; filter by list and tier. Click a spell for all of it
  (range, duration, description) and add it to a character's spells. A
  spell's description also shows when it is clicked on the sheet.
- **magic item** (the DM): a new weapon or armour in the item catalog, made
  from one already there with a bonus and more properties, maybe straight into
  a character's gear.

The items are the campaign's own: the DM adds and edits them in the
inventory's item catalog (the inventory bar button). The workbook import
brings the workbook's shop.

Also requires the `dice` addon: roll in the app or type in real dice, and a
log of every roll.
