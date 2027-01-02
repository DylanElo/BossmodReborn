from pathlib import Path
import hashlib
import subprocess

root = Path(__file__).resolve().parents[2]
def read(rel):
    p = root / rel
    result = p.read_bytes() if p.exists() else subprocess.check_output(["git", "-C", str(root), "show", f"HEAD:{rel}"])
    print(rel, hashlib.sha256(result).hexdigest())
    return result.decode("utf-8-sig")

def section(text, start, end):
    return text[text.index(start):text.index(end, text.index(start))]

plan = read("BossMod/Automation/Planner/Plan.cs")
execution = read("BossMod/Automation/Planner/PlanExecution.cs")
strategy = read("BossMod/Automation/Planner/Strategy.cs")
roles = read("BossMod/Config/PartyRolesConfig.cs")
track = read("BossMod/Automation/Planner/Timeline/ColumnPlannerTrack.cs")
condition = section(strategy, "public enum StrategyCondition", "public enum OffensiveStrategy")
assignment = section(roles, "    public enum Assignment", "\n\n    [PropertyDisplay")
entry = section(plan, "    public record struct Entry(", "    public readonly record struct Module(")
read_fields = section(plan, "    private " + ("bool" if "private bool ReadEntryFields(" in plan else "void") + " ReadEntryFields(", "    private void WriteEntryFields")
filter_entry = section(execution, "    private static bool FilterEntry(", "    // if there are several intersecting entries")
filter_keys = section(track, "    protected static string? FilterKey(", "\n}")
# Original caller records no validation status; the successor preserves the explicit validity return.
call = "var valid = ReadEntryFields(ref entry, in json);" if "private bool ReadEntryFields(" in plan else "ReadEntryFields(ref entry, in json); var valid = true;"
out = f"""using System.Text.Json;
using BossMod;
namespace BossMod.Autorotation {{
{condition}
public sealed class Plan {{
{entry}
}}
public sealed class JsonPlanConverter {{
{read_fields}
public (Plan.Entry Entry, bool Valid) Decode(JsonElement json) {{
    var entry = new Plan.Entry(new StrategyValue());
    {call}
    return (entry, valid);
}}
}}
public sealed class PlanExecution {{
public record EntryData(StrategyCondition ConditionType, int ConditionParam);
public static readonly PartyRolesConfig _partyRoles = new();
{filter_entry}
public static bool Admits(Plan.Entry entry, WorldState world, int playerSlot) =>
    FilterEntry(new(entry.ConditionType, entry.ConditionParam), world, playerSlot);
}}
public class ColumnBase {{
    public virtual IEnumerable<string> GetSupportedFilters() => [];
}}
public sealed class ColumnPlannerTrack : ColumnBase {{
    public record Element(StrategyCondition ConditionType, int ConditionParam);
    public List<Element> Elements = [];
{filter_keys}
}}
}}
namespace BossMod {{
public sealed class PartyRolesConfig {{
{assignment}
public Assignment Role;
public Assignment this[ulong id] => id == 0 ? Assignment.Unassigned : Role;
}}
}}
"""
(Path(__file__).parent / "ProductionSlices.cs").write_text(out)
