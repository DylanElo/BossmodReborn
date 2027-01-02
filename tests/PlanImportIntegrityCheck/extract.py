from pathlib import Path
import sys
root=Path(__file__).resolve().parents[2]
def section(file,start,end):
    text=(root/file).read_text(encoding="utf-8-sig")
    i=text.index(start)
    return text[i:text.index(end,i)]
s="using System.Text.Json;\nnamespace BossMod.Autorotation {\n"
s+=section("BossMod/Automation/Planner/Strategy.cs","public enum StrategyTarget","public enum OffensiveStrategy")
s+=section("BossMod/Automation/Planner/Strategy.cs","public abstract record class StrategyConfig(","public readonly record struct StrategyValues")
s+="}\nnamespace BossMod {\npublic class PartyRolesConfig {\n"
s+=section("BossMod/Config/PartyRolesConfig.cs","    public enum Assignment","\n\n    [PropertyDisplay")
s+="}\n"
s+=section("BossMod/World/WaymarkState.cs","public enum Waymark","public enum Sign")
s+="}\n"
p=Path(__file__).parent/"ProductionSlices.cs"
if "--check" in sys.argv:
    assert p.read_text()==s, "stale extracted source"
    print("PASS exact production enum and strategy value slices")
    print("RESULT 1 passed / 0 failed")
else:
    p.write_text(s)
