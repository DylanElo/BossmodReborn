using System.Globalization;
using System.Text.Json.Nodes;

namespace BossMod.Autorotation;

// Moves plan entries off the fork's M11S and M12S P1 timelines, which the 2026-12-27 upstream merge replaced.
// Entries whose state no longer exists are silently dropped, and M12S reuses some old ids for other mechanics.
public static class PlanTimelineMigration
{
    // Replaced: where each old state's activation falls on the current timeline, aligned so that an entry keeps its lead
    // time to the mechanic that ends the old state. Current: activation time of each current state.
    // Both are frozen at the version this migration produces; later timeline changes need their own converter.
    private sealed record class Timeline((uint ID, float Start)[] Replaced, (uint ID, float Start)[] Current);

    private static readonly Dictionary<string, Timeline> _timelines = new()
    {
        ["BossMod.Dawntrail.Savage.M11STheTyrant.M11STheTyrant"] = new(
        [
            (0x0u, -0.4f), (0x1u, 5.2f), (0x10u, 10.3f), (0x1000u, 17.5f), (0x1010u, 25.1f), (0x1020u, 38f),
            (0x1030u, 48.1f), (0x1040u, 72.6f), (0x1050u, 79.7f), (0x1060u, 89.8f), (0x1070u, 93f), (0x1080u, 116.5f),
            (0x1090u, 122.6f), (0x1098u, 134.9f), (0x10A0u, 141.5f), (0x10B0u, 145.6f), (0x10C0u, 150.9f), (0x10D0u, 156.9f),
            (0x10E0u, 164.5f), (0x10F0u, 179.5f), (0x1100u, 185.2f), (0x1110u, 193.6f), (0x1120u, 228.5f), (0x1200u, 241.6f),
            (0x1210u, 253.9f), (0x1220u, 267.4f), (0x1300u, 276.3f), (0x1310u, 293.7f), (0x1320u, 301.5f), (0x1330u, 311.6f),
            (0x1340u, 321.6f), (0x1350u, 331.5f), (0x1358u, 344.2f), (0x1360u, 344.9f), (0x1370u, 349.5f), (0x1380u, 361.7f),
            (0x1390u, 363.8f), (0x20u, 372.9f), (0x1400u, 377.9f), (0x1410u, 391.1f), (0x1420u, 406f), (0x1430u, 423.2f),
            (0x1440u, 438.1f), (0x1450u, 447.9f), (0x1460u, 461.6f), (0x1470u, 471.2f), (0x1500u, 482.1f), (0x1510u, 493.3f),
            (0x1520u, 506.8f), (0x1600u, 515.6f), (0x1610u, 524.8f), (0x30u, 532.1f), (0x1700u, 537.1f), (0x1710u, 544.2f),
            (0x1720u, 560.2f), (0x1730u, 569.8f), (0x1740u, 574.1f), (0x1800u, 582.2f), (0x1810u, 596.2f), (0x1820u, 615.4f),
            (0x1900u, 636.6f), (0x1901u, 654.7f)
        ],
        [
            (0x0u, 0f), (0x1u, 5.2f), (0x10u, 10.2f), (0x11u, 15.4f), (0x12u, 17.4f), (0x100u, 24.9f),
            (0x101u, 35.4f), (0x110u, 38.4f), (0x111u, 41.8f), (0x120u, 47.8f), (0x121u, 50f), (0x122u, 55.2f),
            (0x200u, 60.4f), (0x201u, 69.6f), (0x210u, 72.6f), (0x211u, 75.7f), (0x212u, 79.7f), (0x214u, 80.9f),
            (0x220u, 89.8f), (0x221u, 94.9f), (0x222u, 100.1f), (0x230u, 105.3f), (0x240u, 116.5f), (0x241u, 117.5f),
            (0x10000u, 122.5f), (0x10001u, 133f), (0x10010u, 135f), (0x10011u, 141.6f), (0x10020u, 145.7f), (0x10100u, 150.6f),
            (0x10101u, 154.8f), (0x10102u, 156.8f), (0x20000u, 164.3f), (0x20001u, 174.6f), (0x20010u, 179.6f), (0x20011u, 182.2f),
            (0x20020u, 185.2f), (0x20021u, 195.2f), (0x20022u, 200.4f), (0x20023u, 205.6f), (0x20024u, 210.8f), (0x20025u, 216f),
            (0x20030u, 221.2f), (0x20040u, 227.5f), (0x20050u, 228.5f), (0x20051u, 232.6f), (0x20052u, 238.6f), (0x30000u, 241.6f),
            (0x30001u, 248.8f), (0x30002u, 253.8f), (0x30003u, 254.1f), (0x30010u, 257.3f), (0x30011u, 262.4f), (0x30012u, 267.4f),
            (0x30013u, 276.5f), (0x30014u, 277.1f), (0x30030u, 281.1f), (0x30031u, 288.6f), (0x30040u, 293.6f), (0x30041u, 296.3f),
            (0x30042u, 301.3f), (0x30043u, 301.7f), (0x30044u, 302.9f), (0x30045u, 310.8f), (0x30046u, 311.6f), (0x30047u, 312.9f),
            (0x30048u, 320.8f), (0x30049u, 321.6f), (0x3004Au, 322.9f), (0x3004Bu, 330.8f), (0x30100u, 331.6f), (0x30101u, 337.2f),
            (0x30102u, 344.2f), (0x30103u, 345.3f), (0x40000u, 348.5f), (0x40001u, 357.7f), (0x40010u, 361.7f), (0x40020u, 363.7f),
            (0x40021u, 372.9f), (0x40030u, 377.9f), (0x40040u, 391f), (0x40041u, 397.1f), (0x40042u, 397.2f), (0x40043u, 399.2f),
            (0x40044u, 403.2f), (0x40050u, 406f), (0x40060u, 406.2f), (0x40070u, 423.2f), (0x40071u, 429.2f), (0x40072u, 429.3f),
            (0x40073u, 431.3f), (0x40074u, 435.3f), (0x40080u, 438.1f), (0x40081u, 442.5f), (0x40082u, 448.6f), (0x40090u, 454.5f),
            (0x40091u, 455.7f), (0x40092u, 461.7f), (0x400A0u, 471.2f), (0x400A1u, 476.9f), (0x50000u, 481.9f), (0x50001u, 488.2f),
            (0x50002u, 493.2f), (0x50003u, 493.5f), (0x50010u, 496.7f), (0x50011u, 501.8f), (0x50012u, 506.8f), (0x50013u, 515.9f),
            (0x50014u, 516.5f), (0x50030u, 520.5f), (0x50031u, 520.5f), (0x50100u, 524.7f), (0x50101u, 532.1f), (0x50110u, 537.1f),
            (0x50120u, 544.2f), (0x50130u, 560.2f), (0x50131u, 567.2f), (0x50132u, 569.8f), (0x50200u, 574.1f), (0x50201u, 577.4f),
            (0x60000u, 582.4f), (0x60001u, 591.1f), (0x60002u, 596.1f), (0x60003u, 597.3f), (0x61000u, 605.3f), (0x61001u, 610.3f),
            (0x61002u, 615.3f), (0x61003u, 616.5f), (0x62000u, 626.5f), (0x62001u, 631.5f), (0x62002u, 636.5f), (0x62003u, 637.7f),
            (0x70000u, 649.7f), (0x70001u, 654.7f)
        ]),
        ["BossMod.Dawntrail.Savage.M12SLindwurm.M12SLindwurm"] = new(
        [
            (0x0u, -0.4f), (0x10u, 15.4f), (0x20u, 40.5f), (0x30u, 49.8f), (0x40u, 69.9f), (0x50u, 79.4f),
            (0x60u, 87.9f), (0x70u, 88.2f), (0x80u, 96.8f), (0x90u, 97.5f), (0x100u, 107.5f), (0x110u, 119.7f),
            (0x120u, 128.9f), (0x130u, 134.9f), (0x140u, 140.9f), (0x150u, 145.9f), (0x160u, 150.5f), (0x170u, 152.5f),
            (0x180u, 155.5f), (0x190u, 157.5f), (0x1A0u, 160.5f), (0x1B0u, 162.5f), (0x1C0u, 165.5f), (0x1D0u, 167.5f),
            (0x1E0u, 170.5f), (0x1F0u, 176.6f), (0x200u, 188.2f), (0x210u, 205.9f), (0x220u, 209f), (0x230u, 211.4f),
            (0x240u, 216.2f), (0x250u, 218.7f), (0x260u, 221.3f), (0x270u, 228.7f), (0x280u, 231.2f), (0x290u, 240.4f),
            (0x2A0u, 252.5f), (0x2B0u, 267.5f), (0x2C0u, 280.5f), (0x2D0u, 289.7f), (0x2E0u, 315.4f), (0x2F0u, 324.6f),
            (0x10000u, 339.8f), (0x10010u, 342.2f), (0x10020u, 351f), (0x10030u, 351.4f), (0x10040u, 357.4f), (0x10100u, 362.1f),
            (0x20000u, 368.8f), (0x20010u, 371.2f), (0x20020u, 380f), (0x20030u, 380.4f), (0x20040u, 386.5f), (0x20100u, 391.2f),
            (0x30000u, 398f), (0x30010u, 400.4f), (0x30020u, 409.2f), (0x30030u, 409.6f), (0x30040u, 415.7f), (0x40000u, 420.3f),
            (0x40010u, 438.4f), (0x40020u, 438.5f)
        ],
        [
            (0x0u, 0f), (0x1u, 10.2f), (0x100u, 15.2f), (0x101u, 28.5f), (0x110u, 40.5f), (0x111u, 40.6f),
            (0x112u, 43.6f), (0x113u, 46.6f), (0x10000u, 49.6f), (0x10001u, 66.9f), (0x10010u, 69.9f), (0x10011u, 76.2f),
            (0x10020u, 82.2f), (0x10021u, 87.9f), (0x10030u, 88.2f), (0x10031u, 96.9f), (0x10100u, 97.4f), (0x10101u, 102.5f),
            (0x20000u, 107.5f), (0x20001u, 116.7f), (0x20100u, 119.7f), (0x20101u, 131.8f), (0x20110u, 134.8f), (0x20111u, 146.7f),
            (0x20112u, 151.7f), (0x20113u, 152.5f), (0x20114u, 156.7f), (0x20115u, 157.5f), (0x20116u, 161.7f), (0x20117u, 162.5f),
            (0x20200u, 167.5f), (0x30000u, 176.5f), (0x30001u, 182.6f), (0x30002u, 185.6f), (0x30100u, 188.1f), (0x30101u, 202.9f),
            (0x30102u, 205.9f), (0x30110u, 209f), (0x30120u, 216f), (0x30130u, 218.6f), (0x30140u, 218.8f), (0x30200u, 221.3f),
            (0x30210u, 228.7f), (0x30300u, 231.1f), (0x30301u, 235.4f), (0x40000u, 240.4f), (0x40001u, 249.5f), (0x40010u, 252.5f),
            (0x40011u, 253.5f), (0x40020u, 261.5f), (0x40030u, 267.3f), (0x40040u, 267.7f), (0x40043u, 272.5f), (0x40050u, 275.5f),
            (0x40100u, 280.4f), (0x40101u, 284.1f), (0x40102u, 287.1f), (0x50000u, 289.6f), (0x50001u, 303.4f), (0x50010u, 315.4f),
            (0x50011u, 315.5f), (0x50012u, 318.5f), (0x50013u, 321.5f), (0x60000u, 324.5f), (0x60001u, 336.7f), (0x60002u, 339.7f),
            (0x60003u, 342.2f), (0x60004u, 350.9f), (0x60010u, 351.4f), (0x60011u, 357.5f), (0x70000u, 362.1f), (0x70001u, 365.7f),
            (0x70002u, 368.7f), (0x70003u, 371.2f), (0x70004u, 379.9f), (0x70010u, 380.4f), (0x70011u, 386.5f), (0x80000u, 391.1f),
            (0x80001u, 394.9f), (0x80002u, 397.9f), (0x80003u, 400.4f), (0x80004u, 409.1f), (0x80010u, 409.6f), (0x80011u, 415.7f),
            (0x90000u, 420.3f)
        ])
    };

    public static void Migrate(JsonNode plan)
    {
        if (plan["Encounter"]?.GetValue<string>() is not { } encounter || !_timelines.TryGetValue(encounter, out var timeline))
        {
            return;
        }

        var entries = CollectEntries(plan);
        // The two layouts share some ids, but a plan was authored against only one: any id unique to the current one settles it.
        foreach (var entry in entries)
        {
            var id = StateID(entry);
            if (Array.FindIndex(timeline.Current, s => s.ID == id) >= 0 && Array.FindIndex(timeline.Replaced, s => s.ID == id) < 0)
            {
                return;
            }
        }

        foreach (var entry in entries)
        {
            var id = StateID(entry);
            var replaced = Array.FindIndex(timeline.Replaced, s => s.ID == id);
            if (replaced < 0)
            {
                Service.Log($"Plan migration: {encounter} entry uses unknown state 0x{id:X8}, leaving it unchanged");
                continue;
            }

            // the pull is the earliest possible activation
            var time = Math.Max(0f, timeline.Replaced[replaced].Start + entry["TimeSinceActivation"]!.GetValue<float>());
            var current = timeline.Current[Array.FindLastIndex(timeline.Current, s => s.Start <= time + 0.001f)];
            entry["StateID"] = $"0x{current.ID:X8}";
            entry["TimeSinceActivation"] = MathF.Round(Math.Max(0f, time - current.Start), 2);
        }
    }

    private static uint StateID(JsonObject entry) => uint.Parse(entry["StateID"]!.GetValue<string>()[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static List<JsonObject> CollectEntries(JsonNode plan)
    {
        List<JsonObject> res = [];
        if (plan["Modules"] is JsonObject modules)
        {
            foreach (var (_, module) in modules)
            {
                if (module is JsonObject tracks)
                {
                    foreach (var (_, track) in tracks)
                    {
                        AddEntries(res, track); // "_defaults" is an object, not an entry list
                    }
                }
            }
        }
        AddEntries(res, plan["Targeting"]);
        return res;
    }

    private static void AddEntries(List<JsonObject> res, JsonNode? track)
    {
        if (track is JsonArray entries)
        {
            foreach (var entry in entries)
            {
                if (entry is JsonObject obj && obj.ContainsKey("StateID"))
                {
                    res.Add(obj);
                }
            }
        }
    }
}
