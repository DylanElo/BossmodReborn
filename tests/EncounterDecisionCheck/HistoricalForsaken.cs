using System.Reflection;
using System.Text.Json;
using BossMod;
using BossMod.Components;
using BossMod.Dawntrail.Ultimate.DMU;

internal static class HistoricalForsaken
{
    // Only mechanics, relative timestamps and anonymous role slots are retained.
    internal sealed record Event(string Kind, int Role = -1, uint Icon = 0, byte Map = 0, float X = 0, float Z = 0);
    internal sealed record Frame(long Ticks, List<Event> Events, string Expected);
    internal sealed record Pull(string Id, List<Frame> Frames);
    internal sealed record Corpus(int Schema, string Baseline, string Provenance, List<Pull> Pulls);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private const string Prefix = "BossMod.Dawntrail.Ultimate.DMU.";
    private const string Filename = "historical-forsaken-v1.json";

    internal static void Check()
    {
        var original = Path.Combine(AppContext.BaseDirectory, Filename);
        CheckFile(original, true);
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "historical-forsaken-*.json").Order(StringComparer.Ordinal))
            if (!string.Equals(file, original, StringComparison.OrdinalIgnoreCase))
                CheckFile(file);
    }

    internal static void CheckFile(string file, bool requireInitialCorpus = false)
    {
        var corpus = JsonSerializer.Deserialize<Corpus>(File.ReadAllText(file), Json) ?? throw new InvalidDataException("Empty historical corpus");
        if (corpus.Schema != 1 || corpus.Pulls.Count == 0 ||
            corpus.Baseline.Length != 40 || !corpus.Baseline.All(Uri.IsHexDigit) ||
            corpus.Pulls.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != corpus.Pulls.Count ||
            (requireInitialCorpus && (corpus.Pulls.Count < 7 || corpus.Pulls.Sum(p => p.Frames.Count) < 72)))
            throw new InvalidDataException("Invalid historical corpus metadata");

        var config = Service.Config.Get<DMUConfig>();
        var original = (config.YarnPirenStrategy, config.YarnPirenSouthAdjust);
        try
        {
            config.YarnPirenStrategy = true;
            config.YarnPirenSouthAdjust = false;
            foreach (var pull in corpus.Pulls)
            {
                if (pull.Frames.Count == 0)
                    throw new InvalidDataException($"No frames in {pull.Id}");
                using var f = new Fixture("DMU");
                var roles = Service.Config.Get<PartyRolesConfig>();
                roles.Assignments.Clear();
                Class[] jobs = [Class.WAR, Class.PLD, Class.WHM, Class.SCH, Class.VPR, Class.SAM, Class.MCH, Class.BRD];
                for (var i = 0; i < 8; i++)
                {
                    f.AddPlayer(i, jobs[i]);
                    roles.Assignments[(ulong)i + 1] = (PartyRolesConfig.Assignment)i;
                }
                var shapes = f.Activate(Prefix + "ForsakenShapes");
                var towers = (GenericTowers)f.Activate(Prefix + "PathOfLight");
                var helper = f.AddActor(0x900, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
                var start = f.Now;
                long previous = -1;
                var index = 0;
                foreach (var frame in pull.Frames)
                {
                    if (frame.Ticks < 0 || frame.Ticks <= previous || frame.Events.Count == 0 || string.IsNullOrWhiteSpace(frame.Expected))
                        throw new InvalidDataException($"Invalid frame order/input in {pull.Id}");
                    previous = frame.Ticks;
                    f.World.Frame.Timestamp = start.AddTicks(frame.Ticks);
                    foreach (var ev in frame.Events)
                    {
                        switch (ev.Kind)
                        {
                            case "icon" when ev.Role is >= 0 and < 8 && IsTowerIcon(ev.Icon):
                                f.World.Execute(new ActorState.OpIcon(f.World.Party[ev.Role]!.InstanceID, ev.Icon, 0));
                                break;
                            case "tower" when ev.Map is >= 1 and <= 8:
                                f.World.Execute(new WorldState.OpMapEffect(ev.Map, 0x00020001));
                                break;
                            case "resolve" when float.IsFinite(ev.X) && float.IsFinite(ev.Z):
                                f.World.Execute(new ActorState.OpMove(helper.InstanceID, new(ev.X, 0, ev.Z, 0)));
                                f.EventCast(helper, (uint)AID.ThePathOfLight);
                                break;
                            default: throw new InvalidDataException($"Unsupported historical event {ev.Kind} in {pull.Id}");
                        }
                    }
                    shapes.Update();
                    towers.Update();
                    var actual = Snapshot(shapes, towers, f.World.Party);
                    EncounterChecks.Check(actual == frame.Expected,
                        $"Historical {Path.GetFileName(file)} / {pull.Id} frame {++index}: {(!string.Equals(actual, frame.Expected, StringComparison.Ordinal) ? $"expected {frame.Expected}; got {actual}" : "all roles, shapes, towers and spots")}");
                }
            }
        }
        finally { (config.YarnPirenStrategy, config.YarnPirenSouthAdjust) = original; }
        Console.WriteLine($"HISTORICAL_FORSAKEN {corpus.Pulls.Count} pulls / {corpus.Pulls.Sum(p => p.Frames.Count)} frames; baseline {corpus.Baseline}");
    }

    // Explicit local-only capture. No active game or saved settings are changed; no names or identifiers
    // leave this process. The caller must supply a copied configuration for role assignments.
    internal static int Capture(string replayPath, string configPath, string sqpack, string outputPath, string baseline)
    {
        if (File.Exists(outputPath))
            throw new IOException("Refusing to overwrite a historical fixture; use a new output path for review");
        if (baseline.Length != 40 || !baseline.All(Uri.IsHexDigit))
            throw new ArgumentException("Provide the full baseline source commit");
        Service.Config.Initialize();
        Service.Config.LoadFromFile(new FileInfo(configPath));
        var dmu = Service.Config.Get<DMUConfig>();
        if (!dmu.YarnPirenStrategy || dmu.YarnPirenSouthAdjust)
            throw new InvalidDataException("Capture v1 supports the priority Piren configuration only");
        Service.LuminaGameData = new Lumina.GameData(sqpack);
        float progress = 0;
        var replay = ReplayParserLog.Parse(replayPath, ref progress, default, out var error);
        if (!string.IsNullOrEmpty(error))
            throw new InvalidDataException("Replay parser returned an error");
        var player = new ReplayPlayer(replay);
        using var manager = new BossModuleManager(player.WorldState);
        var world = player.WorldState;
        var roles = Service.Config.Get<PartyRolesConfig>();
        BossComponent? activeShapes = null;
        Pull? activePull = null;
        DateTime origin = default;
        List<Event> events = [];
        var pulls = new List<Pull>();
        var pullNumber = 0;

        using var icons = world.Actors.IconAppeared.Subscribe((actor, icon, _) =>
        {
            if (activeShapes == null || !IsTowerIcon(icon)) return;
            var slot = world.Party.FindSlot(actor.InstanceID);
            if (slot < 0) return;
            int role = (int)roles[world.Party.Members[slot].ContentId];
            if (role is < 0 or > 7) throw new InvalidDataException("Unassigned historical role");
            events.Add(new("icon", Role: role, Icon: icon));
        });
        using var maps = world.MapEffect.Subscribe(map =>
        {
            if (activeShapes != null && map.Index is >= 1 and <= 8 && map.State == 0x00020001)
                events.Add(new("tower", Map: map.Index));
        });
        using var casts = world.Actors.CastEvent.Subscribe((actor, cast) =>
        {
            if (activeShapes != null && cast.Action.ID == (uint)AID.ThePathOfLight)
                events.Add(new("resolve", X: actor.Position.X, Z: actor.Position.Z));
        });
        while (player.TickForward())
        {
            manager.Update();
            var module = manager.ActiveModule;
            var shapes = module?.Components.FirstOrDefault(c => c.GetType().Name == "ForsakenShapes");
            var towers = module?.Components.FirstOrDefault(c => c.GetType().Name == "PathOfLight") as GenericTowers;
            if (activeShapes != shapes)
            {
                activeShapes = shapes;
                activePull = shapes == null ? null : new Pull($"forsaken-{++pullNumber:00}", []);
                if (activePull != null) pulls.Add(activePull);
                origin = world.CurrentTime;
                // Events delivered before the component was activated are not observed by it.
                events.Clear();
            }
            if (events.Count > 0)
            {
                if (shapes == null || towers == null || activePull == null)
                    throw new InvalidDataException("Selected event without active Forsaken components");
                activePull.Frames.Add(new((world.CurrentTime - origin).Ticks, [.. events], Snapshot(shapes, towers, world.Party)));
                events.Clear();
            }
        }
        if (pulls.Count == 0 || pulls.Any(p => p.Frames.Count == 0))
            throw new InvalidDataException("Replay did not contain a complete selected event stream");
        var corpus = new Corpus(1, baseline, "Observed DMU P2 priority-Piren tower shape, map and resolution events. Partial progression pulls, anonymous role slots; no player coordinates or action targets.", pulls);
        using var output = new FileStream(outputPath, FileMode.CreateNew);
        JsonSerializer.Serialize(output, corpus, Json);
        Console.WriteLine($"Captured {pulls.Count} pulls / {pulls.Sum(p => p.Frames.Count)} frames");
        return 0;
    }

    private static bool IsTowerIcon(uint icon) => icon is (uint)IconID.TowerConeIcon or (uint)IconID.TowerSpreadIcon or (uint)IconID.TowerStackIcon;
    private static T Field<T>(object obj, string name) => (T)obj.GetType().GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(obj)!;
    private static string Spot(WPos pos) => FormattableString.Invariant($"{pos.X:F2},{pos.Z:F2}");
    private static string Snapshot(BossComponent shapes, GenericTowers towers, PartyState party)
    {
        var roles = Service.Config.Get<PartyRolesConfig>();
        var byRole = roles.SlotsPerAssignment(party);
        if (byRole.Length != 8) throw new InvalidDataException("A full role permutation is needed");
        var marks = Field<Array>(shapes, "shapes");
        var left = Field<BitMask>(shapes, "swSoakers");
        var right = Field<BitMask>(shapes, "seSoakers");
        var supports = Field<BitMask>(shapes, "supportHelpers");
        var dps = Field<BitMask>(shapes, "dpsHelpers");
        var towerCount = towers.Towers.Count;
        var leftTower = towerCount == 2 ? towers.Towers[Field<int>(towers, "CurrentSW")].Position : default;
        var rightTower = towerCount == 2 ? towers.Towers[Field<int>(towers, "CurrentSE")].Position : default;
        var draw = shapes.GetType().GetMethod("DrawPirenSafeSpot")!;
        var rows = new string[8];
        for (var role = 0; role < 8; role++)
        {
            int slot = byRole[role];
            var locations = new List<string>();
            Action<WPos, float, uint, float> collect = (pos, _, _, _) => locations.Add(Spot(pos));
            if (towerCount == 2)
                draw.Invoke(shapes, [slot, leftTower, rightTower, collect, (uint)0]);
            var group = left[slot] ? "L" : right[slot] ? "R" : supports[slot] ? "SH" : dps[slot] ? "DH" : "?";
            rows[role] = $"{(PartyRolesConfig.Assignment)role}/{marks.GetValue(slot)}/{group}/{string.Join('+', locations)}";
        }
        var towerSpots = towerCount == 2 ? $"{Spot(leftTower)}/{Spot(rightTower)}" : "-";
        return FormattableString.Invariant($"wave={Field<int>(shapes, "currentTowerSet")}|pairs={Field<bool>(shapes, "pairsLocked")}|towers={towerCount}:{towerSpots}|{string.Join(';', rows)}");
    }
}
