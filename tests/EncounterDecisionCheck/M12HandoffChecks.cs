using BossMod;
using BossMod.Components;
using S2 = BossMod.Dawntrail.Savage.M12S2Lindwurm;

// M12S phase 2 Replication 2: clone tethers, what each tether holder gets, and the reenactment.
// Roles are the module's default (DN) preset; this is not a claim about which strategy a group uses.
internal static partial class EncounterChecks
{
    // Clock slots of the six helper clones (0 is north, clockwise) and the shape each one tethers with.
    private static readonly (int clock, S2.TetherID tether)[] Rep2Clones =
        [(1, S2.TetherID.RepCone), (2, S2.TetherID.RepStack), (3, S2.TetherID.RepSpread), (5, S2.TetherID.RepSpread), (6, S2.TetherID.RepStack), (7, S2.TetherID.RepCone)];

    // Spawns the player clones and tethered helper clones. Shape tethers go to the players given in `grabbed`.
    private static (BossComponent staging, Actor[] understudies, Actor[] clones) SpawnReplication2(Fixture f, int[] grabbed)
    {
        var staging = f.Activate(M12S2 + "Replication2Staging");
        Actor[] understudies = [.. Everyone.Select(i => Helper(f, 0x500u + (ulong)i, Clock(i, 10), (uint)S2.OID.Understudy))];
        foreach (var understudy in understudies)
            Timeline(f, understudy, 0x11D2);
        foreach (var slot in Everyone)
        {
            Move(f, Player(f, slot), Clock(slot, 6));
            Tether(f, understudies[slot], (uint)S2.TetherID.Fixed, Player(f, slot));
        }
        Actor[] clones = [.. Rep2Clones.Select((c, i) => Helper(f, 0x600u + (ulong)i, Clock(c.clock, 14), (uint)S2.OID.Lindschrat))];
        foreach (var clone in clones)
            Timeline(f, clone, 0x1E46);
        for (var i = 0; i < clones.Length; ++i)
            Tether(f, clones[i], (uint)Rep2Clones[i].tether, Player(f, grabbed[i]));
        Tether(f, f.Boss, (uint)S2.TetherID.RepBoss, Player(f, grabbed[6]));
        return (staging, understudies, clones);
    }

    // The holders the default roles call for: NE cone, E stack, SE defamation, SW defamation, W stack, NW cone, boss.
    private static readonly int[] Rep2Holders = [1, 2, 3, 5, 6, 7, 0];

    private static void LockReplication2(Fixture f, Actor[] clones)
    {
        for (var i = 0; i < clones.Length; ++i)
            Tether(f, clones[i], (uint)S2.TetherID.Fixed, Player(f, Rep2Holders[i]));
        Tether(f, f.Boss, (uint)S2.TetherID.Fixed, Player(f, Rep2Holders[6]));
    }

    private static string RoleOf(BossComponent staging, string table, int slot, string member)
    {
        var entry = Read<Array>(staging, table).GetValue(slot);
        return entry == null ? "no tether" : Read<object?>(entry, member)?.ToString() ?? "unknown";
    }

    static partial void CheckM12Handoff()
    {
        RunGroup("M12S2 Replication 2 tether handoff", () =>
        {
            using var f = LindwurmFixture();
            // MT starts with the boss tether; OT's cone clone is grabbed by H1, and OT holds H1's stack clone.
            var (staging, _, clones) = SpawnReplication2(f, [2, 1, 3, 5, 6, 7, 0]);
            string[] wanted = ["Boss", "Cone1", "Stack1", "Defam1", "None", "Defam2", "Stack2", "Cone2"];
            foreach (var slot in Everyone)
                Check(RoleOf(staging, "PlayersBySlot", slot, "WantedRole") == wanted[slot], $"M12S2 {SlotNames[slot]} wants {wanted[slot]} (got {RoleOf(staging, "PlayersBySlot", slot, "WantedRole")})");

            var text = new BossComponent.TextHints();
            staging.AddHints(1, Player(f, 1), text);
            Check(text.Any(h => h.Item1 == "Grab correct tether!") && text.Any(h => h.Item1 == "Pass tether!"), "M12S2 holding the wrong tether says to pass it and grab the right one");

            var hints = f.Hints(staging, 1);
            var intercept = clones[0].Position + 2 * (Player(f, 2).Position - clones[0].Position).Normalized();
            Check(hints.ForbiddenZones.Count > 0 && hints.ForbiddenZones.All(z => z.shapeDistance.Distance(intercept) > 0), "M12S2 OT is routed to cross their own clone's tether");
            Check(hints.ForbiddenZones.Any(z => z.shapeDistance.Distance(Player(f, 1).Position) <= 0), "M12S2 OT is pushed off their starting spot to take the tether");

            LockReplication2(f, clones);
            Check(Read<bool>(staging, "WurmsAssigned"), "M12S2 tethers lock once every clone has a fixed holder");
            string[] held = ["Boss", "Cone1", "Stack1", "Defam1", "no tether", "Defam2", "Stack2", "Cone2"];
            foreach (var slot in Everyone)
                Check(RoleOf(staging, "WurmsBySlot", slot, "AssignedRole") == held[slot], $"M12S2 {SlotNames[slot]} ends with {held[slot]} (got {RoleOf(staging, "WurmsBySlot", slot, "AssignedRole")})");
            Check(f.Hints(staging, 1).ForbiddenZones.Count == 0, "M12S2 tether routing stops once tethers are locked");
        });

        RunGroup("M12S2 Replication 2 tether mechanics and reenactment", () =>
        {
            using var f = LindwurmFixture();
            var (_, understudies, clones) = SpawnReplication2(f, Rep2Holders);
            LockReplication2(f, clones);

            var splash = (GenericStackSpread)f.Activate(M12S2 + "Replication2FirefallSplash");
            var waves = (GenericBaitProximity)f.Activate(M12S2 + "Replication2ScaldingWaves");
            var burst = (GenericStackSpread)f.Activate(M12S2 + "Replication2ManaBurst");
            var slam = (GenericStackSpread)f.Activate(M12S2 + "Replication2HeavySlam");
            var projection = (GenericBaitAway)f.Activate(M12S2 + "Replication2HemorrhagicProjection");

            CheckSlots([.. splash.Spreads.Select(s => SlotOf(f, s.Target))], [0], "M12S2 the boss jumps on the boss-tether holder");
            Check(splash.Spreads.All(s => s.Radius == 5), "M12S2 Firefall Splash is 5y");
            CheckSeconds(f, splash.Spreads[0].Activation, 5.9, "M12S2 Firefall Splash timing");
            CheckSlots([.. burst.Spreads.Select(s => SlotOf(f, s.Target)).Order()], [3, 4, 5], "M12S2 defamations go to the two holders and the player without a tether");
            Check(burst.Spreads.All(s => s.Radius == 20), "M12S2 defamation is 20y");
            CheckSeconds(f, burst.Spreads[0].Activation, 8, "M12S2 defamation timing");
            CheckSlots([.. slam.Stacks.Select(s => SlotOf(f, s.Target)).Order()], [2, 6], "M12S2 stacks go to the stack-tether holders");
            Check(slam.Stacks.All(s => s.Radius == 5 && s.MinSize == 3), "M12S2 Heavy Slam needs three in 5y");
            CheckSeconds(f, slam.Stacks[0].Activation, 7, "M12S2 Heavy Slam timing");

            Move(f, Player(f, 1), Player(f, 1).Position, 135);
            projection.Update();
            CheckSlots([.. projection.CurrentBaits.Select(b => SlotOf(f, b.Target)).Order()], [1, 7], "M12S2 cleaves come from the cone-tether holders");
            var cleave = projection.CurrentBaits.Single(b => b.Target == Player(f, 1));
            Check(projection.CenterAtTarget && Math.Abs((cleave.Rotation - 135.Degrees()).Normalized().Deg) < 0.1f, "M12S2 a cone holder's cleave starts on them and follows their facing");
            CheckSeconds(f, cleave.Activation, 8.8, "M12S2 cone timing");
            var facing = f.Hints(projection, 1).ForbiddenDirections;
            bool Forbidden(Angle a) => facing.Any(d => Math.Abs((a - d.center).Normalized().Rad) <= d.halfWidth.Rad + 0.001f);
            Check(Everyone.Where(s => s != 1).All(s => Forbidden(Player(f, 1).AngleTo(Player(f, s)))), "M12S2 a cone holder may not face any ally");
            Check(!Forbidden(135.Degrees()), "M12S2 a cone holder may face away from the party");

            Move(f, Player(f, 0), new(100, 82));
            waves.Update();
            int[] Targets() => [.. waves.GetTargets(waves.CurrentBaits.Single()).ToArray().Select(a => SlotOf(f, a)).Order()];
            CheckSlots(Targets(), [1, 2, 6, 7], "M12S2 proteans go to the four nearest the boss-tether holder");
            var jumped = Helper(f, 0x700, new(103, 118));
            EventAt(f, jumped, (uint)S2.AID.FirefallSplash, new(103, 118));
            Check(splash.Spreads.Count == 0, "M12S2 Firefall Splash clears on the hit");
            waves.Update();
            CheckSlots(Targets(), [2, 3, 4, 5], "M12S2 proteans move to where the boss landed");
            foreach (var slot in new[] { 2, 3, 4, 5 })
                EventAt(f, jumped, (uint)S2.AID.ScaldingWaves, degrees: (Player(f, slot).Position - jumped.Position).ToAngle().Deg);
            var baited = Read<BitMask>(waves, "Targets");
            CheckSlots([.. Everyone.Where(s => baited[s])], [2, 3, 4, 5], "M12S2 the module remembers who took each protean");

            var order = f.Activate(M12S2 + "Replication2ReenactmentOrder");
            var replay = (GenericAOEs)f.Activate(M12S2 + "Replication2ReenactmentAOEs");
            var towers = (GenericTowers)f.Activate(M12S2 + "Replication2ReenactmentTowers");
            var repeat = (GenericBaitAway)f.Activate(M12S2 + "Replication2ReenactmentScaldingWaves");
            f.StartCast(f.Boss, (uint)S2.AID.Reenactment, 3);

            void Shown(string what, params (int clock, float radius, double seconds, bool risky)[] expected)
            {
                var aoes = AOEs(f, replay);
                Check(aoes.Length == expected.Length, $"M12S2 {what}: {expected.Length} replayed AOEs shown (got {aoes.Length})");
                for (var i = 0; i < expected.Length; ++i)
                {
                    var (clock, radius, seconds, risky) = expected[i];
                    CheckAt(aoes[i].Origin, Clock(clock, 10), $"M12S2 {what} #{i + 1} origin");
                    var size = aoes[i].Shape switch { AOEShapeCircle c => c.Radius, AOEShapeCone c => c.Radius, _ => 0 };
                    Check(size == radius && aoes[i].Risky == risky, $"M12S2 {what} #{i + 1}: size {radius}, risky {risky} (got {size}, {aoes[i].Risky})");
                    CheckSeconds(f, aoes[i].Activation, seconds, $"M12S2 {what} #{i + 1} timing");
                }
            }

            Shown("first wave", (0, 5, 11.5, true), (1, 50, 13.4, true), (3, 20, 16.7, false));
            repeat.Update();
            var understudyOrigin = understudies[0];
            Check(repeat.CurrentBaits.Count == 4 && repeat.CurrentBaits.All(b => b.Source == understudyOrigin), "M12S2 the boss-tether clone repeats all four proteans");
            CheckSlots([.. repeat.CurrentBaits.Select(b => SlotOf(f, b.Target)).Order()], [2, 3, 4, 5], "M12S2 repeated proteans aim at the same players");
            CheckSeconds(f, repeat.CurrentBaits[0].Activation, 13.4, "M12S2 repeated protean timing");

            f.EventCast(f.Boss, (uint)S2.AID.FirefallSplashReplay);
            f.EventCast(f.Boss, (uint)S2.AID.HemorrhagicProjectionReplay);
            Shown("second wave", (3, 20, 16.7, true), (4, 20, 20.7, false), (5, 20, 20.7, false));
            towers.Update();
            Check(towers.Towers.Count == 1 && towers.Towers[0].MinSoakers == 1 && towers.Towers[0].MaxSoakers == 4, "M12S2 the stack clone replays as one soak");
            CheckAt(towers.Towers[0].Position, Clock(2, 10), "M12S2 replayed stack position");
            CheckSeconds(f, towers.Towers[0].Activation, 17.1, "M12S2 replayed stack timing");
        });

        foreach (var far in new[] { false, true })
        {
            RunGroup($"M12S2 Netherwrath {(far ? "far" : "near")}", () =>
            {
                using var f = LindwurmFixture();
                SpawnReplication2(f, Rep2Holders);
                var spite = (GenericStackSpread)f.Activate(M12S2 + "Replication2TimelessSpite");
                foreach (var slot in Everyone)
                    Move(f, Player(f, slot), Clock(slot, 4 + slot));
                f.StartCast(f.Boss, (uint)(far ? S2.AID.NetherwrathFar : S2.AID.NetherwrathNear), 5);
                spite.Update();
                CheckSlots([.. spite.Stacks.Select(s => SlotOf(f, s.Target)).Order()], far ? [6, 7] : [0, 1], "M12S2 Netherwrath stacks on the two " + (far ? "farthest" : "nearest") + " players");
                Check(spite.Stacks.All(s => s.Radius == 6), "M12S2 Netherwrath stack is 6y");
                CheckSeconds(f, spite.Stacks[0].Activation, 6.5, "M12S2 Netherwrath timing");
            });
        }
    }
}
