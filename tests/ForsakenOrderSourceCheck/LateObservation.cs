using BossMod;
using System.Text.Json;
using static ForsakenShapes;

internal static class LateObservation
{
    // A partial observed boundary fixture. The setup intentionally starts at W5
    // using W4's recorded targets; no invented W1-W4 shape or marker packet stream.
    public static int Check()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "held-out-late-v1.json");
        var bytes = File.ReadAllBytes(path);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        int checks = 0, failures = 0;
        void Verify(bool ok, string name)
        {
            checks++;
            if (!ok) failures++;
            Console.WriteLine($"{(ok ? "LATE_PASS" : "LATE_FAIL")} {name}");
        }
        static int Slot(string role) => (int)Enum.Parse<PartyRolesConfig.Assignment>(role);
        static string Role(int slot) => ((PartyRolesConfig.Assignment)slot).ToString();
        static WPos Point(JsonElement p) => new(p[0].GetSingle(), p[1].GetSingle());
        static Shape Mark(JsonElement p) => Enum.Parse<Shape>(p.GetProperty("shape").GetString()!);
        static BitMask Targets(JsonElement effects) => BitMask.Build(effects.GetProperty("towers").EnumerateArray()
            .SelectMany(t => t.GetProperty("targets").EnumerateArray()).Select(t => Slot(t.GetString()!)).ToArray());

        var cfg = Service.Config.Get<DMUConfig>();
        cfg.YarnPirenStrategy = true;
        cfg.YarnPirenSouthAdjust = false; // Captured BMR suggestions correspond to priority only.
        var m = new BossModule();
        var shapes = new ForsakenShapes(m);
        m.Add(shapes);
        var towers = new PathOfLight(m);
        m.Add(towers);
        var prior = Targets(root.GetProperty("priorWave4"));
        shapes.currentTowerSet = 5;
        shapes.pairsLocked = true;
        foreach (var pair in shapes.pairs)
        {
            var a = prior[(int)pair.player1Assignment];
            var b = prior[(int)pair.player2Assignment];
            if (a != b) throw new InvalidDataException("The observed preceding wave does not put fixed pairs together");
            pair.role = a ? TowerRole.Taker : TowerRole.Helper;
        }
        Verify(root.GetProperty("schema").GetInt32() == 1 && prior.NumSetBits() == 4 && shapes.pairs.Count(p => p.role == TowerRole.Taker) == 2, "observed-w4-boundary");
        var markerMask = default(BitMask);
        foreach (var mark in root.GetProperty("markers").EnumerateObject())
        {
            int slot = Slot(mark.Value.GetString()!);
            var sign = Enum.Parse<Sign>(mark.Name);
            m.WorldState.Waymarks[sign] = (ulong)(slot + 100); // read-only synthetic observation
            markerMask.Set(slot);
        }
        Verify(markerMask.NumSetBits() == 4 && (markerMask & prior).None(), "observed-marker-membership");

        var oldWorldTime = m.WorldState.CurrentTime;
        foreach (var row in root.GetProperty("waves").EnumerateArray())
        {
            var guide = row.GetProperty("guide");
            var effects = row.GetProperty("effects");
            var expectedWave = guide.GetProperty("wave").GetInt32();
            var prefix = $"w{expectedWave}";
            var left = Point(guide.GetProperty("left"));
            var right = Point(guide.GetProperty("right"));
            Verify(shapes.currentTowerSet == expectedWave && towers.Towers.Count == 0, prefix + "-observed-boundary");
            // Coordinates are captured rounded source/guide positions, not raw map IDs.
            // Seed the observed active inventory; remove through the actual effect handler.
            towers.Towers.Add(new(left, 4f, 2, 2, default, m.WorldState.FutureTime(10)));
            towers.Towers.Add(new(right, 4f, 2, 2, default, m.WorldState.FutureTime(10)));
            towers.Update();
            if (expectedWave == 6)
            {
                // Actual pre-update W6 guide has previous-wave shape labels for takers
                // and no taker assignments. The full role list here is observed later.
                shapes.Update();
                var partial = root.GetProperty("wave6BeforeFreshShapes").GetProperty("roles");
                Verify(shapes.swSoakers.None() && shapes.seSoakers.None() &&
                    Enumerable.Range(0, 8).All(slot => Mark(partial.GetProperty(Role(slot))) == shapes.shapes[slot]), "w6-observed-partial-shapes");
            }
            var roles = guide.GetProperty("roles");
            // Feed only changed observations from the later complete boundary,
            // not an invented packet timestamp or freshly observed icon for all 8.
            foreach (var item in roles.EnumerateObject())
            {
                var slot = Slot(item.Name);
                var mark = Mark(item.Value);
                if (shapes.shapes[slot] == mark) continue;
                uint icon = (uint)(mark == Shape.Stack ? IconID.TowerStackIcon : mark == Shape.Cone ? IconID.TowerConeIcon : IconID.TowerSpreadIcon);
                shapes.OnEventIcon(m.Raid[slot]!, icon, 0);
            }
            shapes.Update();
            towers.Update();
            var actualLeft = towers.Towers[towers.CurrentSW].Position;
            var actualRight = towers.Towers[towers.CurrentSE].Position;
            Verify(actualLeft.AlmostEqual(left, 0.02f) && actualRight.AlmostEqual(right, 0.02f), prefix + "-observed-tower-orientation");
            var observedTargets = Targets(effects);
            Verify(observedTargets.NumSetBits() == 4 && (shapes.swSoakers | shapes.seSoakers) == observedTargets &&
                (shapes.swSoakers & shapes.seSoakers).None(), prefix + "-actual-membership");
            foreach (var effect in effects.GetProperty("towers").EnumerateArray())
            {
                var source = Point(effect.GetProperty("source"));
                var targets = BitMask.Build(effect.GetProperty("targets").EnumerateArray().Select(t => Slot(t.GetString()!)).ToArray());
                bool matchesLeft = source.AlmostEqual(actualLeft, 0.02f);
                bool matchesRight = source.AlmostEqual(actualRight, 0.02f);
                Verify(targets.NumSetBits() == 2 && ((matchesLeft && targets == shapes.swSoakers) || (matchesRight && targets == shapes.seSoakers)),
                    prefix + "-actual-tower-" + (matchesLeft ? "left" : "right"));
            }
            foreach (var rowRole in roles.EnumerateObject())
            {
                var slot = Slot(rowRole.Name);
                var expected = rowRole.Value;
                var side = shapes.swSoakers[slot] ? "L" : shapes.seSoakers[slot] ? "R" : shapes.supportHelpers[slot] ? "SH" : shapes.dpsHelpers[slot] ? "DH" : "?";
                WPos? spot = null;
                shapes.DrawPirenSafeSpot(slot, actualLeft, actualRight, (pos, _, _, _) => spot = pos, 0);
                Verify(side == expected.GetProperty("side").GetString() && spot is { } value && value.AlmostEqual(Point(expected.GetProperty("spot")), 0.03f), prefix + "-actual-guide-" + rowRole.Name);
            }
            var players = effects.GetProperty("players");
            Verify(players.EnumerateObject().Count() == 8 && players.EnumerateObject().All(p => !p.Value.GetProperty("dead").GetBoolean()), prefix + "-all-observed-alive");
            foreach (var effect in effects.GetProperty("towers").EnumerateArray())
            {
                var source = Point(effect.GetProperty("source"));
                bool leftSide = source.AlmostEqual(actualLeft, 0.02f);
                Verify(effect.GetProperty("targets").EnumerateArray().All(r => Point(players.GetProperty(r.GetString()!).GetProperty("position")).InCircle(source, 4f)), prefix + "-actual-position-" + (leftSide ? "left" : "right"));
            }
            // Observed effects are simultaneous at the excerpt's resolution boundary.
            // Raw sequence ID isn't in the retained excerpt; zero explicitly means absent.
            m.WorldState.CurrentTime = oldWorldTime.AddSeconds(effects.GetProperty("relativeSeconds").GetDouble());
            var count = 0;
            foreach (var effect in effects.GetProperty("towers").EnumerateArray())
            {
                var source = Point(effect.GetProperty("source"));
                var actor = new Actor(500, Job.DPS, source);
                var cast = new ActorCastEvent(new((uint)AID.ThePathOfLight), 0);
                foreach (var el in effect.GetProperty("targets").EnumerateArray())
                    cast.Targets.Add(new((ulong)(Slot(el.GetString()!) + 100)));
                shapes.OnEventCast(actor, cast);
                towers.OnEventCast(actor, cast);
                count++;
                Verify(shapes.currentTowerSet == (count == 1 ? expectedWave : expectedWave + 1) &&
                    towers.Towers.Count == 2 - count, prefix + "-ordered-effect-" + count);
            }
            Verify(towers.Soakers == observedTargets, prefix + "-observed-target-snapshot");
            // The excerpt contains resolving spellcasts after each tower pair.
            // Actual PathOfLight treats any of these as reset; no timing or damage claim.
            towers.OnEventCast(new Actor(500, Job.DPS, left), new(new((uint)AID.Spellscatter)));
        }
        Verify(shapes.currentTowerSet == 9 && towers.Towers.Count == 0, "observed-w8-complete-boundary");
        Console.WriteLine($"LATE_RUNTIME_BINDING {SourceReceipt.Hashes}");
        Console.WriteLine($"LATE_FIXTURE_SHA256 {hash}");
        Console.WriteLine($"LATE_SOURCE_CONTROLS {checks-failures}/{checks} passed; {failures} failed; observed-boundary fixture only");
        return failures == 0 ? 0 : 1;
    }
}
