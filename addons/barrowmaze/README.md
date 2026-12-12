# barrowmaze (home-brewed)

**This is a home-brewed version of Barrowmaze / Labyrinth Lord, made for a group of friends.**

Requires the `inventory` and `equipment` addons. The `combat` addon, when on,
shows a character's hp from the sheet.

- `rules.json` is made from the spreadsheet with
  `python3 tools/barrowmaze_xlsm.py rules Barrowmaze.xlsm addons/barrowmaze/rules.json`.
- A campaign's current state (characters, things, logs) is imported from a
  file made with `python3 tools/barrowmaze_xlsm.py state Barrowmaze.xlsm barrowmaze-import.json`
  (the DM's barrowmaze button, then "import from the workbook").
