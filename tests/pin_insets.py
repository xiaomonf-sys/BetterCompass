"""Regression for the removed post-projection inset and shared-door nudges."""
import re


def check_projection(source):
    pin = source.split("Vector2 mapPos = ProjectToMap(", 1)[1].split(
        "PlacePin(used++, mapRoot, parentT, mapPos,", 1)[0]
    assert "PinBounds" not in source and "PinMargin" not in source
    assert "roomRef.RoomPosInMap" in pin
    assert "anchor?.DoorX ?? pickup.X" in source and "anchor?.DoorY ?? pickup.Y" in source
    assert "_ => (entry.WorldX, entry.WorldY)" in source
    assert not re.search(r"mapPos(?:\.[xy])?\s*[+*/-]?=(?!=)", pin)
    assert "string title = ItemBubbleTitle(entry);" in pin
    assert 'string pinKey = $"{entry.Category}:{entry.SceneName}:{entry.ItemName}:{i}";' in pin
    assert '$"Flea:{fp.PlayerDataBool}", BubbleTitle("跳蚤", fp.OwningRoom), FleaHint(fp.PlayerDataBool)' in source
    assert "Input.GetMouseButtonDown(0)" in source and "FindHoveredPin(cam, Input.mousePosition)" in source
    assert ".HasPrerequisite" not in source
    title = source.split("private string ItemBubbleTitle(", 1)[1].split("private static string BubbleTitle", 1)[0]
    assert "roomsByName.TryGetValue(entry.SceneName, out var owner)" in title
    assert "return BubbleTitle(name, owner);" in title
