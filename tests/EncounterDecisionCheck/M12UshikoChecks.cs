using System.Reflection;
using BossMod;
using S2 = BossMod.Dawntrail.Savage.M12SLindwurm;

// M12S phase 2 Replication 2 with the JP Ushiko strategy (B marker / east is north).
// Expected values are the JP preset of the Splatoon script M12S_P2_Clones_2 and the Kitten guide's Ushiko diagrams,
// listed by where the player's own clone stands: N, NE, E, SE, S, SW, W, NW.
internal static partial class EncounterChecks
{
    static partial void CheckM12Ushiko()
    {
        RunGroup("M12S2 Replication 2 Ushiko", () =>
        {
            var config = Service.Config.Get<S2.M12SLindwurmConfig>();
            var (strategy, wtfdig, wtfdigRep2) = (config.Rep2Strategy, config.UseP2WTFDIG, config.WTFDIGReplication2Strategy);
            WithConfig(() => (config.Rep2Strategy, config.UseP2WTFDIG, config.WTFDIGReplication2Strategy) =
                (S2.Replication2Strategy.Ushiko, false, S2.M12SLindwurmConfig.WTFDIGReplication2.Default),
                () => (config.Rep2Strategy, config.UseP2WTFDIG, config.WTFDIGReplication2Strategy) = (strategy, wtfdig, wtfdigRep2), () =>
            {
                using var f = LindwurmFixture();
                var hints = f.Activate(M12S2 + "P2WTFDIGPositions");
                var staging = f.Activate(M12S2 + "Replication2Staging");
                Actor[] understudies = [.. Everyone.Select(i => Helper(f, 0x500u + (ulong)i, Clock(i, 10), (uint)S2.OID.Understudy))];
                foreach (var understudy in understudies)
                    Timeline(f, understudy, 0x11D2);
                foreach (var slot in Everyone)
                {
                    Move(f, Player(f, slot), Clock(slot, 6));
                    Tether(f, understudies[slot], (uint)S2.TetherID.Fixed, Player(f, slot));
                }

                string[] wanted = ["Cone2", "Stack2", "Boss", "Stack1", "Cone1", "Defam1", "None", "Defam2"];
                foreach (var slot in Everyone)
                    Check(RoleOf(staging, "PlayersBySlot", slot, "WantedRole") == wanted[slot], $"Ushiko: clone at clock {slot} wants {wanted[slot]} (got {RoleOf(staging, "PlayersBySlot", slot, "WantedRole")})");

                // clockwise from east: stack, cone, defamation | defamation, cone, stack
                (int clock, S2.TetherID tether, int holder)[] helpers =
                    [(3, S2.TetherID.RepStack, 3), (4, S2.TetherID.RepCone, 4), (5, S2.TetherID.RepSpread, 5), (7, S2.TetherID.RepSpread, 7), (0, S2.TetherID.RepCone, 0), (1, S2.TetherID.RepStack, 1)];
                Actor[] clones = [.. helpers.Select((h, i) => Helper(f, 0x600u + (ulong)i, Clock(h.clock, 14), (uint)S2.OID.Lindschrat))];
                foreach (var clone in clones)
                    Timeline(f, clone, 0x1E46);
                for (var i = 0; i < clones.Length; ++i)
                    Tether(f, clones[i], (uint)helpers[i].tether, Player(f, helpers[i].holder));
                Tether(f, f.Boss, (uint)S2.TetherID.RepBoss, Player(f, 2));
                for (var i = 0; i < clones.Length; ++i)
                    Tether(f, clones[i], (uint)S2.TetherID.Fixed, Player(f, helpers[i].holder));
                Tether(f, f.Boss, (uint)S2.TetherID.Fixed, Player(f, 2));
                foreach (var slot in Everyone)
                    Check(RoleOf(staging, "WurmsBySlot", slot, "AssignedRole") == (slot == 6 ? "no tether" : wanted[slot]), $"Ushiko: clone at clock {slot} ends with {wanted[slot]}");

                var table = typeof(BossModule).Assembly.GetType(M12S2 + "Replication2Ushiko", true)!;
                void Spots(string method, params (float x, float z)[] expected)
                {
                    foreach (var slot in Everyone)
                    {
                        var role = Enum.Parse<S2.Replication2Role>(wanted[slot]);
                        var spot = (WPos)table.GetMethod(method, BindingFlags.Public | BindingFlags.Static)!.Invoke(null, [role])!;
                        CheckAt(spot, new(expected[slot].x, expected[slot].z), $"Ushiko {method} spot for the clone at clock {slot}");
                    }
                }
                Spots("Spread", (118, 93), (119, 97.5f), (113.75f, 100), (119, 104), (117.5f, 108), (100, 119.5f), (80.5f, 100), (100, 80.5f));
                Spots("Stack", (108.5f, 97.5f), (106, 95.5f), (106, 104.5f), (106, 104.5f), (108.5f, 102.5f), (106, 104.5f), (106, 95.5f), (106, 95.5f));
                Spots("Netherwrath", (117.5f, 94.5f), (115.8f, 97.5f), (108, 99.5f), (115.8f, 102.5f), (117.5f, 105.5f), (108, 99.5f), (108, 99.5f), (108, 99.5f));

                config.UseP2WTFDIG = true;
                Check(config.Replication2 == S2.Replication2Strategy.Ushiko, "Ushiko stays effective when enabling P2 WTFDIG");
                Check(Everyone.All(slot => WtfdigSpots(f, hints, slot).Length == 0), "Ushiko: the WTFDIG option adds no spots from another strategy");
            });
        });
    }
}
