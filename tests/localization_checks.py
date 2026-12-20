"""Compare BetterCompass names and lure pins with the installed game's extracted assets."""
import json
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
audit = root.parent / "quest-audit"


def read(path):
    return path.read_text(encoding="utf-8-sig")


sheets = {sheet: dict(re.findall(r'<entry name="(.*?)">(.*?)</entry>', xml))
          for sheet, xml in json.loads(read(audit / "strings.json")).items()}
assets = json.loads(read(audit / "data.json"))
items, quests = {}, {}
for kind, obj in assets.values():
    if not kind.startswith(("CollectableItem", "ToolItem", "ToolCrest", "PlayerDataCollectable", "Quest", "MainQuest")):
        continue
    for field in ("displayName", "typeName", "singleDisplayName", "uiMsgName"):
        ref = obj.get(field)
        if isinstance(ref, dict) and ref.get("Sheet") and ref.get("Key"):
            label = sheets.get(ref["Sheet"], {}).get(ref["Key"])
            if label:
                target = quests if kind.startswith(("Quest", "MainQuest")) else items
                target.setdefault(obj["m_Name"], label)
                break

items.update({"Heart Piece": sheets["UI"]["INV_NAME_HEART_PIECE_1"],
              "Silk Spool": sheets["UI"]["INV_NAME_SPOOL_PIECE_HALF"],
              "Silk Heart": sheets["UI"]["INV_DESC_SPOOL_SILKHEARTS"],
              "Linecaster Lures": sheets["Bay"]["INV_NAME_LURES"]})
overlay = read(root / "CollectibleMapOverlay.cs")
catalog = read(root / "CollectibleCatalog.cs")
section = overlay.split("private static string DescribeItemTitle", 1)[1].split("private static string SpeedTrialTools", 1)[0]
titles = dict(re.findall(r'"([^"]+)" => "([^"]+)"', section))
for name in set(re.findall(r'CollectibleCategory\.\w+, "[^"]+", "([^"]+)"', catalog)) | titles.keys():
    assert titles[name] == items[name], (name, titles[name], items[name])

families = read(root / "QuestTrackingCatalog.cs").split("QuestFamily[] Families =", 1)[1].split("KeyByItem =", 1)[0]
rows = re.findall(r'new\("([^"]+)", (.*)\)', families)
assert rows
bells = re.findall(r'\("([^"]+)", "([^"]+声)", [\d.]+f, [\d.]+f\)', read(root / "QuestTrackingCatalog.cs"))
assert len(bells) == 4
assert "&lt;br&gt;".join(f"{clue}，敲响{count}。" for clue, count in bells) in sheets["Bay"]["MQ_BAY_CREST_PT2_DESC"]
for title, ids in rows:
    for name in re.findall(r'"([^"]+)"', ids):
        expected = items[name[4:]] if name.startswith("Key:") else quests[name]
        assert title == expected, (name, title, expected)
for title in re.findall(r'「([^」]+)」', overlay):
    assert title in quests.values(), title

quest = next(d for c, d in assets.values() if c == "Quest" and d["m_Name"] == "Retrieve Fishing Hooks")
goal, = quest["targets"]
locations = {(scene.lower(), obj["path"], obj["x"], obj["y"])
             for scene, objects in map(json.loads, read(root.parent / "compass-audit-1216/all.jsonl").splitlines())
             for obj in objects if obj.get("active") and obj.get("item") == goal["Counter"]["m_PathID"]}
pins = {(scene.lower(), path, float(x), float(y)) for scene, x, y, path in re.findall(
    r'"([^"]+)", "Fishing Hook", ([\d.]+)f, ([\d.]+)f, [\d.]+f, [\d.]+f, "\1", "([^"]+)"', catalog)}
assert pins == locations and len(pins) == goal["Count"], (pins, locations)
print(f"PASS {len(titles)} item titles, {len(rows)} tracking families, quest hints and {len(pins)} lure pickups")
fish = read(root / "FishingData.cs").split("FishingCatch[] Other", 1)[0]
species = re.findall(r'new\("([^"]+)", "([^"]+)"\)', fish)
assert species
for title, name in species:
    assert title == items[name], (name, title, items[name])
print(f"PASS {len(species)} fish names")
