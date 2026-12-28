using BossMod;
using BossMod.Components;
using S2 = BossMod.Dawntrail.Savage.M12S2Lindwurm;

// M12S phase 2 Idyllic Dream: who holds what, when each clone mechanic is due, and where it is replayed.
internal static partial class EncounterChecks
{
    static partial void CheckRemainingTiming()
    {
        RunGroup("M12S2 Idyllic Dream clone timing and replay", () =>
        {
            using var f = LindwurmFixture();
            var staging = f.Activate(M12S2 + "IdyllicDreamStaging");
            Actor[] understudies = [.. Everyone.Select(i => Helper(f, 0x500u + (ulong)i, Clock(i, 10), (uint)S2.OID.Understudy))];
            // Cardinal player clones appear first, then intercardinals.
            foreach (var i in new[] { 0, 2, 4, 6, 1, 3, 5, 7 })
                Timeline(f, understudies[i], 0x11D2);
            foreach (var slot in Everyone)
                Tether(f, understudies[slot], (uint)S2.TetherID.Fixed, Player(f, slot));
            string[] wanted = ["Stack1", "Stack2", "Stack3", "Stack4", "Defam1", "Defam2", "Defam3", "Defam4"];
            foreach (var slot in Everyone)
                Check(RoleOf(staging, "PlayersBySlot", slot, "WantedRole") == wanted[slot], $"M12S2 default Idyllic role of {SlotNames[slot]} (got {RoleOf(staging, "PlayersBySlot", slot, "WantedRole")})");

            // Helper clones appear clockwise in pairs, alternating stack and defamation.
            Actor[] clones = [.. Everyone.Select(i => Helper(f, 0x600u + (ulong)i, Clock(i, 14), (uint)S2.OID.Lindschrat))];
            foreach (var clone in clones)
                Timeline(f, clone, 0x1E46);
            foreach (var i in Everyone)
                Tether(f, clones[i], (uint)(i % 2 == 0 ? S2.TetherID.RepStack : S2.TetherID.RepSpread), Player(f, i));
            int[] holderOfClock = [0, 4, 1, 5, 2, 6, 3, 7];
            foreach (var i in Everyone)
                Tether(f, clones[i], (uint)S2.TetherID.Fixed, Player(f, holderOfClock[i]));
            Check(Read<bool>(staging, "WurmsAssigned"), "M12S2 Idyllic tethers lock");
            foreach (var slot in Everyone)
                Check(RoleOf(staging, "WurmsBySlot", slot, "AssignedRole") == wanted[slot], $"M12S2 {SlotNames[slot]} holds the clone for their role (got {RoleOf(staging, "WurmsBySlot", slot, "AssignedRole")})");

            var sequence = (GenericStackSpread)f.Activate(M12S2 + "IdyllicDreamWurmStackSpread");
            void Due(int stack, double stackIn, int spread, double spreadIn)
            {
                sequence.Update();
                Check(sequence.Stacks.Count == 1 && sequence.Spreads.Count == 1, $"M12S2 one clone stack and one defamation due (got {sequence.Stacks.Count}, {sequence.Spreads.Count})");
                CheckSlots([SlotOf(f, sequence.Stacks[0].Target), SlotOf(f, sequence.Spreads[0].Target)], [stack, spread], "M12S2 clone mechanic holders in spawn order");
                Check(sequence.Stacks[0].Radius == 5 && sequence.Spreads[0].Radius == 20, "M12S2 clone mechanic sizes");
                CheckSeconds(f, sequence.Stacks[0].Activation, stackIn, "M12S2 clone stack timing");
                CheckSeconds(f, sequence.Spreads[0].Activation, spreadIn, "M12S2 clone defamation timing");
            }
            Due(0, 10.5, 4, 11.7);
            f.EventCast(f.Boss, (uint)S2.AID.IdyllicDreamHeavySlam);
            f.EventCast(f.Boss, (uint)S2.AID.IdyllicDreamManaBurst);
            Due(1, 15.5, 5, 16.7);

            var defams = (GenericAOEs)f.Activate(M12S2 + "IdyllicDreamManaBurstPlayer");
            var soaks = (GenericTowers)f.Activate(M12S2 + "IdyllicDreamHeavySlamPlayer");
            void Predict(int order)
            {
                defams.GetType().GetMethod("Predict")!.Invoke(defams, [order]);
                soaks.GetType().GetMethod("Predict")!.Invoke(soaks, [order]);
            }
            void Replayed(string what, double seconds, int[] defamClocks, int[] soakClocks)
            {
                var aoes = AOEs(f, defams);
                Check(aoes.Length == defamClocks.Length && soaks.Towers.Count == soakClocks.Length, $"M12S2 {what}: {defamClocks.Length} defamations and {soakClocks.Length} stacks (got {aoes.Length}, {soaks.Towers.Count})");
                for (var i = 0; i < defamClocks.Length; ++i)
                {
                    CheckAt(aoes[i].Origin, Clock(defamClocks[i], 10), $"M12S2 {what} defamation position");
                    Check(aoes[i].Shape is AOEShapeCircle { Radius: 20 }, $"M12S2 {what} defamation is 20y");
                    CheckSeconds(f, aoes[i].Activation, seconds, $"M12S2 {what} defamation timing");
                }
                for (var i = 0; i < soakClocks.Length; ++i)
                {
                    CheckAt(soaks.Towers[i].Position, Clock(soakClocks[i], 10), $"M12S2 {what} stack position");
                    Check(soaks.Towers[i].MinSoakers == 2 && soaks.Towers[i].MaxSoakers == 6, $"M12S2 {what} stack needs two");
                    CheckSeconds(f, soaks.Towers[i].Activation, seconds, $"M12S2 {what} stack timing");
                }
            }
            // A player's clone replays what that player's helper clone gave them, in the order the player clones appeared.
            Predict(0);
            Replayed("first reenactment", 13.7, [4, 6], [0, 2]);
            EventAt(f, f.Boss, (uint)S2.AID.ManaBurstReplay, target: understudies[4].InstanceID);
            f.EventCast(Helper(f, 0x700, Clock(0, 10)), (uint)S2.AID.HeavySlamReplay);
            Check(AOEs(f, defams).Length == 1 && soaks.Towers.Count == 1, "M12S2 each replay hit clears its own marker");
            EventAt(f, f.Boss, (uint)S2.AID.ManaBurstReplay, target: understudies[6].InstanceID);
            f.EventCast(Helper(f, 0x701, Clock(2, 10)), (uint)S2.AID.HeavySlamReplay);
            Predict(1);
            Replayed("second reenactment", 10.9, [5, 7], [1, 3]);
        });

        RunGroup("M12S2 stored cleaves follow the clone", () =>
        {
            using var f = LindwurmFixture();
            var stored = (GenericAOEs)f.Activate(M12S2 + "IdyllicDreamPowerGusherSnakingKick");
            var cone = Helper(f, 0x500, new(90, 90));
            var circle = Helper(f, 0x501, new(110, 100));
            f.StartCast(cone, (uint)S2.AID.PowerGusherAOEVisual, 3);
            f.StartCast(circle, (uint)S2.AID.SnakingKickCastFirst, 3);
            f.FinishCast(cone);
            f.FinishCast(circle);
            Check(AOEs(f, stored).Length == 0, "M12S2 stored cleaves stay hidden until replayed");
            stored.GetType().GetMethod("Show")!.Invoke(stored, [8.4]);
            var shown = AOEs(f, stored);
            Check(shown.Length == 2 && shown.All(a => !a.Risky), "M12S2 stored cleaves are previewed before they are dangerous");
            Check(shown[0].Shape is AOEShapeCone { Radius: 60 } && shown[1].Shape is AOEShapeCircle { Radius: 10 }, "M12S2 stored shapes");
            CheckSeconds(f, shown[0].Activation, 8.4, "M12S2 stored cleave timing");
            stored.GetType().GetField("Risky")!.SetValue(stored, true);
            Check(AOEs(f, stored).All(a => a.Risky), "M12S2 stored cleaves become dangerous");

            stored.GetType().GetField("WatchTeleport")!.SetValue(stored, true);
            EventAt(f, circle, (uint)S2.AID.TemporalTearEnter);
            Check(AOEs(f, stored).Length == 1, "M12S2 a clone entering a tear takes its cleave with it");
            EventAt(f, circle, (uint)S2.AID.TemporalTearExit, new(90, 110));
            CheckAt(AOEs(f, stored)[1].Origin, new(90, 110), "M12S2 the cleave comes out at the exit");
            EventAt(f, cone, (uint)S2.AID.Dash, new(110, 90));
            CheckAt(AOEs(f, stored)[0].Origin, new(110, 90), "M12S2 the cleave follows a dashing clone");
            f.EventCast(cone, (uint)S2.AID.PowerGusher);
            Check(AOEs(f, stored).Length == 0, "M12S2 stored cleaves clear when they fire");
        });
    }
}
