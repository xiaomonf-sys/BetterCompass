"""Run the current overlay predicates with the extracted Silksong room inventory."""
from pathlib import Path
import os, subprocess, re
from pin_insets import check_projection

root = Path(__file__).resolve().parents[1]
audit = root.parent / "compass-audit-1216"
project = audit / "visited-check"
source = (root / "CollectibleMapOverlay.cs").read_text(encoding="utf-8-sig")


def section(start, end):
    i = source.index("    private " + start)
    return source[i:source.index("    private " + end, i)]


methods = "".join([
    section("static string AreaName", "static string DescribeItemTitle"),
    section("readonly struct ParentEntranceFallback", "sealed class RoomRef"),
    section("bool ShouldShowFlea", "bool IsCollected"),
    section("bool IsCollected", "void RefreshLiveScenePersistentBools"),
    section("static string DescribeItemTitle", "static bool IsDropZoneEntry"),
    section("RoomRef ResolveFleaOwningRoom", "void EnsureContainer"),
    section("static bool IsQuestTargetCategory", "BasicQuestBase ResolveQuest"),
])
# Execute the real pre-projection filters without Unity renderers.
start = source.index("        bool showAll = settings.")
end = source.index("            if (roomRef.Group != displayedGroup)", start)
guard = source.index("        bool enabled = settings.ShowCollectibles.Value;")
ready = source.index("        EnsureRingSprites();", guard)
methods += """
    bool OverlayEnabled(Settings settings)
    {
        int lastActivePinCount = 1, lastConfigSig = 0, sig = 1;
        bool hidden = false;
        void HideAll() => hidden = true;
        void ClosePrereqTooltip() {}
        var container = new Node();
""" + source[guard:ready].replace("return changed;", "return !hidden;") + """
        return true;
    }

    HashSet<CollectibleEntry> Visible(Settings settings, PlayerData save)
    {
        var visible = new HashSet<CollectibleEntry>();
        if (!OverlayEnabled(settings)) return visible;
""" + source[start:end] + """
            visible.Add(entry);
        }
        return visible;
    }
"""
check_projection(source)
game = Path(os.environ["SilksongDir"]) / "Hollow Knight Silksong_Data"
enum = subprocess.check_output(["ilspycmd", "-t", "GlobalEnums.MapZone",
                                str(game / "Managed/Assembly-CSharp.dll")], text=True)
methods += "    enum MapZone {" + enum.split("{", 1)[1].split("}", 1)[0] + "}\n"
data = (root / "MapData.cs").read_text(encoding="utf-8-sig")
methods += data[data.index("    private void CollectArea"):data.index("    private bool IsHidden")]
sprite = (root / "MapSprite.cs").read_text(encoding="utf-8-sig")
methods += "    class MapSprite {\n" + sprite[sprite.index("    internal static Matrix4x4 ToMap"):sprite.index("    internal static Matrix4x4 LocalMatrix")] + """
        internal static Matrix4x4 LocalMatrix(Transform t) => t.offset;
    }
"""
template = Path(__file__).with_name("RoomChecks.cs.in").read_text(encoding="utf8")
(project / "Program.cs").write_text(template.replace("// INSERT PRODUCTION METHODS", methods), encoding="utf8")
subprocess.run(["dotnet", "run", "--project", str(project / "RoomChecks.csproj"),
                "-c", "Release", "--no-restore", "--", str(audit)], check=True)
