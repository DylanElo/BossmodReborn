using System.Text.Json;
using BossMod;
using BossMod.Autorotation;

var converter = new JsonPlanConverter();
var world = new WorldState();
int pass = 0, fail = 0;
void Check(bool ok, string message)
{
    Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {message}");
    if (ok) ++pass; else ++fail;
}
(Plan.Entry Entry, bool Valid) Decode(string? condition, int param = 0)
{
    var value = condition == null ? "" : $",\"ConditionType\":{JsonSerializer.Serialize(condition)},\"ConditionParam\":{param}";
    using var doc = JsonDocument.Parse($"{{\"StateID\":\"0x00001234\",\"TimeSinceActivation\":1,\"WindowLength\":3{value}}}");
    return converter.Decode(doc.RootElement);
}
void Case(string? condition, int param, int actualRole, int playerSlot, bool valid, bool admits)
{
    var result = Decode(condition, param);
    PlanExecution._partyRoles.Role = (PartyRolesConfig.Assignment)actualRole;
    Check(result.Valid == valid, $"{condition ?? "absent"}/{param} validation");
    Check(PlanExecution.Admits(result.Entry, world, playerSlot) == admits,
        $"{condition ?? "absent"}/{param} on role={actualRole} slot={playerSlot} selection");
}
Case(null, 0, 0, 0, true, true);
Case("None", 0, 0, 0, true, true);
Case("0", 0, 0, 0, true, true);
Case("AssignedRole", 0, 0, 0, true, true);
Case("1", 7, 7, 0, true, true);
Case("AssignedRole", 0, 1, 0, true, false);
Case("AssignedRole", 8, 8, 0, true, true); // Explicit Unassigned is currently offered by UI.
Case("AssignedRole", 0, 0, 1, true, false); // Missing content id.
Case("AssignedRole", 0, 0, -1, true, false);
foreach (var invalid in new[] { "99", "-1", "2147483647", "-2147483648", "4294967296", "4294967297", "-4294967296", "18446744073709551615" })
    Case(invalid, 0, 0, 0, false, false);
foreach (var badRole in new[] { -1, 9, int.MinValue, int.MaxValue })
    Case("AssignedRole", badRole, badRole, 0, false, false);
try
{
    Decode("UnknownCondition");
    Check(false, "unsupported text does not silently become None");
}
catch (ArgumentException)
{
    Check(true, "unsupported text does not silently become None");
}
var plannerColumn = new ColumnPlannerTrack();
plannerColumn.Elements.Add(new(StrategyCondition.None, 0));
plannerColumn.Elements.Add(new(StrategyCondition.AssignedRole, 0));
plannerColumn.Elements.Add(new(StrategyCondition.AssignedRole, 8));
plannerColumn.Elements.Add(new((StrategyCondition)99, 0));
plannerColumn.Elements.Add(new((StrategyCondition)(-1), 0));
Check(plannerColumn.GetSupportedFilters().SequenceEqual(new[] { "Role = MT", "Role = Unassigned" }),
    "malformed conditions do not add null labels to timeline filter UI; valid labels remain");
Console.WriteLine($"TOTAL {pass} PASS {fail} FAIL");
return fail == 0 ? 0 : 1;
