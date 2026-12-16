#!/usr/bin/env python3
"""Reads the Barrowmaze workbook (Barrowmaze.xlsm) for the barrowmaze addon.

    python3 tools/barrowmaze_xlsm.py rules  Barrowmaze.xlsm  addons/barrowmaze/rules.json
    python3 tools/barrowmaze_xlsm.py state  Barrowmaze.xlsm  barrowmaze-import.json

rules: the rules tables (shop, levels, classes, titles, spells, races,
backgrounds, occupations, talents) the addon ships with.
state: the campaign as it stands (the Party sheet's characters and their
things, the bank, found loot, the loot log, the grave, the calendar), for the
addon's "import from the spreadsheet" button. Only the standard library: it
reads the values Excel saved with the file (it does not recalculate).
"""
import html
import json
import re
import sys
import zipfile
from datetime import date, timedelta


class Book:
    def __init__(self, path):
        self.z = zipfile.ZipFile(path)
        self.strings = []
        if "xl/sharedStrings.xml" in self.z.namelist():
            x = self.z.read("xl/sharedStrings.xml").decode("utf-8")
            for si in re.findall(r"<si>(.*?)</si>", x, re.S):
                self.strings.append(html.unescape("".join(re.findall(r"<t[^>]*>(.*?)</t>", si, re.S))))
        wb = self.z.read("xl/workbook.xml").decode("utf-8")
        rels = self.z.read("xl/_rels/workbook.xml.rels").decode("utf-8")
        targets = {}
        for m in re.finditer(r"<Relationship ([^>]*)/>", rels):
            a = m.group(1)
            i = re.search(r'Id="([^"]+)"', a)
            t = re.search(r'Target="([^"]+)"', a)
            if i and t:
                targets[i.group(1)] = t.group(1)
        self.sheets = {}
        for m in re.finditer(r"<sheet ([^>]*)/>", wb):
            a = m.group(1)
            name = html.unescape(re.search(r'name="([^"]+)"', a).group(1))
            rid = re.search(r'r:id="([^"]+)"', a).group(1)
            self.sheets[name] = "xl/" + targets[rid].lstrip("/").replace("xl/", "")
        self.tables = {}
        for n in self.z.namelist():
            m = re.match(r"xl/worksheets/_rels/(sheet\d+)\.xml\.rels", n)
            if not m:
                continue
            for t in re.findall(r'Target="\.\./tables/(table\d+\.xml)"', self.z.read(n).decode("utf-8")):
                x = self.z.read("xl/tables/" + t).decode("utf-8")
                name = re.search(r'displayName="([^"]+)"', x).group(1)
                ref = re.search(r' ref="([^"]+)"', x).group(1)
                self.tables[name] = ("xl/worksheets/%s.xml" % m.group(1), ref)
        self._grids = {}

    def grid(self, part):
        if part not in self._grids:
            g = {}
            x = self.z.read(part).decode("utf-8")
            for m in re.finditer(r'<c r="([A-Z]+)(\d+)"([^>]*?)(?:/>|>(.*?)</c>)', x, re.S):
                col, row, attrs, body = m.groups()
                body = body or ""
                v = re.search(r"<v>(.*?)</v>", body, re.S)
                val = html.unescape(v.group(1)) if v else ""
                if 't="s"' in attrs and val != "":
                    val = self.strings[int(val)]
                elif 't="inlineStr"' in attrs:
                    val = html.unescape("".join(re.findall(r"<t[^>]*>(.*?)</t>", body, re.S)))
                if val != "":
                    g[(col_index(col), int(row))] = val
            self._grids[part] = g
        return self._grids[part]

    def sheet(self, name):
        return self.grid(self.sheets[name])

    def table(self, name):
        part, ref = self.tables[name]
        a, b = ref.split(":")
        c1, r1 = split_ref(a)
        c2, r2 = split_ref(b)
        g = self.grid(part)
        head = [g.get((c, r1), "") for c in range(c1, c2 + 1)]
        rows = []
        for r in range(r1 + 1, r2 + 1):
            row = {head[i]: g.get((c, r), "") for i, c in enumerate(range(c1, c2 + 1))}
            if any(v != "" for v in row.values()):
                rows.append(row)
        return rows


def col_index(c):
    n = 0
    for ch in c:
        n = n * 26 + ord(ch) - 64
    return n


def split_ref(ref):
    c, r = re.match(r"([A-Z]+)(\d+)", ref).groups()
    return col_index(c), int(r)


def num(v, default=None):
    if v is None or v == "":
        return default
    try:
        f = float(v)
    except ValueError:
        return default
    f = round(f, 4)
    return int(f) if f == int(f) else f


def text(v):
    return str(v).strip() if v is not None else ""


def excel_date(v):
    n = num(v)
    if n is None:
        return text(v)
    return (date(1899, 12, 30) + timedelta(days=int(n))).isoformat()


CLASSES_HIT_DIE = {"Wizard": 4, "Thief": 4, "Houndmaster": 4, "Bard": 6, "Priest": 6, "Necromancer": 6,
                   "Barbarian": 8, "Fighter": 8, "Ranger": 8}  # VBA Hirelings
STATS = ["str", "dex", "con", "int", "wis", "cha"]
STAT_NAMES = {"Strength": "str", "Dexterity": "dex", "Constitution": "con", "Intelligence": "int",
              "Wisdom": "wis", "Charisma": "cha"}


def rules(book):
    shop = []
    for r in book.table("Weapons"):
        shop.append({"name": text(r["Weapon"]), "kind": "weapon", "cost": num(r["GP"], 0), "weight": num(r["Weight"], 0),
                     "stats": {"range": text(r["Range"]), "damage": text(r["Damage"]), "skill": text(r["Skill"]),
                               "atk": num(r["ATK"], 0), "properties": text(r["Properties"])}})
    for r in book.table("Armour"):
        shop.append({"name": text(r["Armour"]), "kind": "armour", "cost": num(r["GP"], 0), "weight": num(r["Weight"], 0),
                     "stats": {"mod": num(r["Mod"], 0), "dex_cap": num(r["Dex Cap"]), "ac": text(r["AC"]),
                               "properties": text(r["Properties"]).replace("—", "")}})
    for r in book.table("Equipment"):
        shop.append({"name": text(r["Equipment"]), "kind": "item", "cost": num(r["GP"], 0), "weight": num(r["Weight"], 0)})
    # one arrow at a time: the sheet counts arrows (Party row 39) at 0.15 each
    shop.append({"name": "Arrow", "kind": "item", "cost": 0.05, "weight": 0.15})

    x = book.sheet("X")
    classes = []
    r = 2
    while (col_index("W"), r) in x:
        name = text(x[(col_index("W"), r)])
        stat = STAT_NAMES.get(text(x.get((col_index("X"), r), "")))
        classes.append({"name": name, "casting": stat, "hit_die": CLASSES_HIT_DIE.get(name)})
        r += 1

    titles = {}
    for row in book.table("Alignment"):
        al = text(row["Alignment"])
        lv = text(num(row["Level"]))
        for k, v in row.items():
            if k not in ("Alignment", "Level") and text(v):
                titles.setdefault(al, {}).setdefault(k, {})[lv] = text(v)

    spells = []
    for sheet, table in (("Wizard", "SpellsWiza"), ("Priest", "SpellsPrie"), ("Necromancer", "SpellsNecr"), ("Other", "SpellsNecr11")):
        for row in book.table(table):
            # the workbook's "Salve*" and the like (a ranger's remedies again,
            # three tiers lower) are not spells of their own (user): skipped
            if not text(row.get("Spell")) or text(row["Spell"]).endswith("*"):
                continue
            spells.append({"list": text(row.get("Class")) or sheet, "tier": num(row.get("Tier")), "name": text(row["Spell"]),
                           "range": text(row.get("Range")), "duration": text(row.get("Duration")),
                           "description": text(row.get("Description"))})
    dcs = [{"class": text(r["Class"]), "dc": num(r["DC"]), "spell": text(r["Spell"])} for r in book.table("SpellsNecr1117") if text(r["Spell"])]
    slots = []
    for row in book.table("Table46"):
        slots.append({"class": text(row["Class"]), "level": num(row["Level"]),
                      "slots": [num(row["LVL %d Spells" % i], 0) for i in range(1, 6)]})

    talents = {}
    for row in book.table("Skills"):
        roll = text(num(row["2D6"]))
        for k, v in row.items():
            if k not in ("2D6", "Choose") and text(v):
                talents.setdefault(k, {})[roll] = text(v)

    backgrounds = [{"roll": num(r["#"]), "name": text(r["Background"]), "description": text(r["Description"]),
                    "stats": {s: num(r[s.upper()], 0) for s in STATS if num(r[s.upper()], 0)}, "other": text(r["Other"])}
                   for r in book.table("Background")]
    occupations = [{"roll": num(r["#"]), "name": text(r["Occupations"]), "description": text(r["Description"])} for r in book.table("Occupation")]
    races = [{"name": text(r["Race"]), "height": text(r["Height"]), "description": text(r["Description"]),
              "languages": text(r["Languages"]), "ability": text(r["Ability"])} for r in book.table("Races")]
    compat = {}
    for row in book.table("WeaponCompat"):
        compat[text(row["Gear"])] = sorted(k for k, v in row.items() if k != "Gear" and text(v) == "1")

    return {
        "source": "Barrowmaze.xlsm",
        "note": HOMEBREW,
        "shop": shop,
        "levels": [{"level": num(r["Level"]), "xp": num(r["XP"])} for r in book.table("Levels")],
        "classes": classes,
        "titles": titles,
        "spells": spells,
        "spell_dcs": dcs,
        "slots": slots,
        "talents": talents,
        "backgrounds": backgrounds,
        "occupations": occupations,
        "races": races,
        "weapon_classes": compat,
    }


HOMEBREW = "A home-brewed version of Barrowmaze / Labyrinth Lord, made for a group of friends."

PARTY_COLUMNS = ["G", "K", "O", "S", "W", "AA", "AE", "AI"]
PLAYERS_IN_BANK = 3  # Party C11:E11


def state(book):
    p = book.sheet("Party")
    out = {"source": "Barrowmaze.xlsm", "characters": [], "found": [], "loot_log": [], "grave": [], "calendar": [], "bank": {}}
    for i, col in enumerate(PARTY_COLUMNS):
        c = col_index(col)

        def at(dc, row):
            return p.get((c + dc, row), "")
        name = text(at(0, 2))
        if not name:
            continue
        ch = {"name": name, "column": i + 1, "class": text(at(0, 3)), "xp": num(at(1, 4), 0),
              "hp": num(at(1, 5)), "max_hp": num(at(2, 5)), "note": text(at(2, 7)),
              "follower": i >= PLAYERS_IN_BANK, "stats": {}, "skills": [], "spells": [], "items": [], "gp": num(at(1, 13), 0)}
        for row in range(76, 82):
            key = STAT_NAMES.get(text(at(0, row)))
            if key:
                ch["stats"][key] = num(at(1, row), 10)
        for row in range(84, 97):
            n, add, to = text(at(0, row)), text(at(1, row)), text(at(2, row))
            if n or add or to:
                ch["skills"].append({"name": n, "add": num(add, add), "to": to})
        for row in range(50, 74):
            n = text(at(0, row))
            if n:
                ch["spells"].append({"name": n, "lost": num(at(2, row), 0) not in (0, None)})
        bundles = 0
        for row in range(16, 28):
            n = text(at(0, row))
            if not n:
                continue
            if n == "Arrows (20)":
                bundles += 1  # counted as arrows below
                continue
            ch["items"].append({"name": n, "group": "equipped"})  # the sheet's Gear: what they use
        for row in range(30, 37):
            n = text(at(0, row))
            if n:
                # the sheet's Kept Loot: things on standby
                ch["items"].append({"name": n, "group": "gear", "weight": num(at(1, row), 0), "cost": num(at(2, row), 0)})
        arrows = num(at(1, 39), 0) or 0
        if arrows > 0:
            ch["items"].append({"name": "Arrow", "group": "equipped", "qty": arrows})
        bio = {}
        for row, key in ((106, "race"), (107, "alignment"), (108, "deity"), (109, "age"), (110, "height"),
                         (111, "background"), (112, "occupation")):
            bio[key] = text(at(1, row))
        langs = [text(at(1, r)) for r in range(113, 121) if text(at(1, r))]
        bio["languages"] = langs
        ch["bio"] = bio
        out["characters"].append(ch)

    # the bank: per player, reserve; the group pot
    bank = {"group_pot": num(p.get((col_index("C"), 27)), 0), "reserve": {}}
    for k in range(PLAYERS_IN_BANK):
        c = col_index("C") + k
        who = text(p.get((c, 11), ""))
        if who:
            bank["reserve"][who] = num(p.get((c, 14)), 0)
    out["bank"] = bank
    for r in book.table("TotalFound"):
        if text(r["Loot"]):
            out["found"].append({"name": text(r["Loot"]), "weight": num(r["WT."], 0), "cost": num(r["Cost"], 0)})

    loot = book.sheet("Loot")
    r = 2
    while (1, r) in loot or (2, r) in loot:
        if text(loot.get((2, r))):
            out["loot_log"].append({"date": excel_date(loot.get((1, r))), "name": text(loot.get((2, r))),
                                    "weight": num(loot.get((3, r)), 0), "cost": num(loot.get((4, r)), 0)})
        r += 1

    grave = book.sheet("Grave")
    head = {text(grave.get((c, 2))): c for c in range(2, 30) if text(grave.get((c, 2)))}
    r = 3
    while (head["Name"], r) in grave:
        def g(k):
            return grave.get((head[k], r), "")
        out["grave"].append({"name": text(g("Name")), "level": num(g("LVL")), "class": text(g("Class")),
                             "race": text(g("Race")), "days": num(g("Days Lived")), "death_day": num(g("Death Day")),
                             "cause": text(g("Cause of Death")), "method": text(g("Method of Death")), "hp": num(g("HP")),
                             "stats": {s: num(g(s.upper())) for s in STATS}})
        r += 1

    cal = book.sheet("Calendar")
    rows = {}
    for r in range(1, 40):
        label = text(cal.get((1, r)))
        if label:
            rows[label] = r
    # the rows under the players' names: only what is in them (the characters) is kept, never the names
    people = [label for label, r in rows.items() if r >= 6 and label not in ("Followers", "Other Notes")]
    follower_rows = [r for r in range(rows.get("Followers", 0), rows.get("Other Notes", 0)) if rows.get("Followers")]
    note_rows = range(rows.get("Other Notes", 99), 40)
    c = 2
    while (c, rows["Date"]) in cal:
        # the in-game date, an Excel date number (883 is Jun 1); the real date is not kept
        day = {"day": num(cal.get((c, rows["Date"]))),
               "ended": num(cal.get((c, rows.get("Day Ended", 0))), 0) not in (0, None),
               "lodging": text(cal.get((c, rows.get("Lodging", 0)))), "characters": [], "followers": [], "notes": []}
        for who in people:
            v = text(cal.get((c, rows[who])))
            if v:
                day["characters"].append(calendar_entry(v))
        for fr in follower_rows:
            v = text(cal.get((c, fr)))
            if v:
                day["followers"].append(calendar_entry(v))
        for nr in note_rows:
            v = text(cal.get((c, nr)))
            if v:
                day["notes"].append(v)
        out["calendar"].append(day)
        c += 1
    # the days set up ahead with nothing on them yet
    while out["calendar"] and not (out["calendar"][-1]["characters"] or out["calendar"][-1]["followers"]
                                   or out["calendar"][-1]["notes"] or out["calendar"][-1]["lodging"]):
        out["calendar"].pop()
    return out


def calendar_entry(v):
    """ "Ana Day 3" -> {name, day}; "Bo Died" -> {name, died}; else {name} """
    m = re.match(r"^(.*?) Day (\d+)$", v)
    if m:
        return {"name": m.group(1), "day": int(m.group(2))}
    m = re.match(r"^(.*?) [Dd]ied$", v)
    if m:
        return {"name": m.group(1), "died": True}
    return {"name": v}


def main():
    if len(sys.argv) != 4 or sys.argv[1] not in ("rules", "state"):
        print(__doc__)
        return 2
    book = Book(sys.argv[2])
    data = rules(book) if sys.argv[1] == "rules" else state(book)
    with open(sys.argv[3], "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=1, sort_keys=True)
        f.write("\n")
    print("wrote", sys.argv[3])
    return 0


if __name__ == "__main__":
    sys.exit(main())
