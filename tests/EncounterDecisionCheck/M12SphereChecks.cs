using BossMod;
using BossMod.Components;
using S2 = BossMod.Dawntrail.Savage.M12S2Lindwurm;

// M12S phase 2 Blood Mana: which shapes each black hole takes in which wave, and what they then fire.
internal static partial class EncounterChecks
{
    static partial void CheckM12Spheres()
    {
        RunGroup("M12S2 mana spheres and Blood Wakening", () =>
        {
            using var f = LindwurmFixture();
            var mana = f.Activate(M12S2 + "ManaSphere");
            foreach (var slot in Everyone)
                GiveStatus(f, Player(f, slot), (uint)(slot < 4 ? S2.SID.MutationA : S2.SID.MutationB), 30);
            CheckSlots([.. Everyone.Where(s => (bool)Call(mana, "IsBeta", s)!)], [4, 5, 6, 7], "M12S2 beta players");

            // West black hole is at (90, 100), east at (110, 100). Only the west side has spheres close to its hole.
            (S2.OID oid, WPos at)[] spawn =
            [
                (S2.OID.ManaSphereBlueSphere, new(90, 95)), (S2.OID.ManaSphereGreenDonut, new(90, 105)),
                (S2.OID.ManaSpherePurpleBowtie, new(83, 88)), (S2.OID.ManaSphereOrangeBowtie, new(83, 112)),
                (S2.OID.ManaSphereBlueSphere, new(110, 88)), (S2.OID.ManaSphereGreenDonut, new(110, 112)),
                (S2.OID.ManaSpherePurpleBowtie, new(119, 95)), (S2.OID.ManaSphereOrangeBowtie, new(119, 105)),
            ];
            Actor[] spheres = [.. spawn.Select((s, i) => Helper(f, 0x500u + (ulong)i, s.at, (uint)s.oid))];
            for (var i = 0; i < spheres.Length; ++i)
                EventAt(f, spheres[i], (uint)S2.AID.ManaSphereSpawn, spawn[i].at);
            object Sphere(int i) => Items(mana, "Spheres").Single(s => Read<Actor>(s, "Actor") == spheres[i]);
            int[] Delayed() => [.. Enumerable.Range(0, 8).Where(i => (bool)Call(mana, "ShouldDelay", Sphere(i))!)];
            for (var i = 0; i < 8; ++i)
            {
                Check(Read<int>(Sphere(i), "Side") == (i < 4 ? 0 : 1), $"M12S2 sphere {i} side");
                Check(Read<int>(Sphere(i), "Order") == (i is 2 or 3 ? 1 : 0), $"M12S2 sphere {i} wave before any is popped");
            }
            Check(Delayed().SequenceEqual([4, 5]), $"M12S2 beta delays the far spheres that match the close side (got {string.Join(' ', Delayed())})");

            Move(f, Player(f, 4), new(110, 89));
            EventAt(f, f.Boss, (uint)S2.AID.BloodyBurst, target: Player(f, 4).InstanceID);
            Check(Read<int>(Sphere(4), "Order") == 1 && Read<int>(Sphere(5), "Order") == 0, "M12S2 popping beside a sphere delays only that one");
            Move(f, Player(f, 5), new(110, 111));
            EventAt(f, f.Boss, (uint)S2.AID.BloodyBurst, target: Player(f, 5).InstanceID);
            Check(Read<int>(Sphere(5), "Order") == 1, "M12S2 the second delayed sphere moves to the second wave");

            foreach (var sphere in spheres)
                f.EventCast(sphere, (uint)S2.AID.BlackHoleAbsorb);
            string Holds(int side, int wave) => string.Join(' ', Enum.GetValues(mana.GetType().GetNestedType("Shape")!).Cast<object>()
                .Where(shape => (bool)Call(mana, "WaveHas", side, wave, shape)!));
            Check(Holds(0, 0) == "BlueSphere GreenDonut", $"M12S2 west hole first wave (got {Holds(0, 0)})");
            Check(Holds(0, 1) == "PurpleBowtie OrangeBowtie", $"M12S2 west hole second wave (got {Holds(0, 1)})");
            Check(Holds(1, 0) == "PurpleBowtie OrangeBowtie", $"M12S2 east hole first wave (got {Holds(1, 0)})");
            Check(Holds(1, 1) == "BlueSphere GreenDonut", $"M12S2 east hole second wave (got {Holds(1, 1)})");
            GiveStatus(f, Player(f, 0), (uint)S2.SID.MutatingCells, 30, 1);
            Check(Read<bool>(mana, "SwapDone"), "M12S2 debuff swap is noticed");

            var wakening = (GenericAOEs)f.Activate(M12S2 + "BloodWakeningReplay");
            f.StartCast(f.Boss, (uint)S2.AID.BloodWakening, 3);
            bool Hit(WPos p) => AOEs(f, wakening).Any(a => a.Check(p));
            void Wave(string what, double seconds, int count, (WPos at, bool hit)[] probes)
            {
                var aoes = AOEs(f, wakening);
                Check(aoes.Length == count, $"M12S2 {what}: {count} AOEs (got {aoes.Length})");
                CheckSeconds(f, aoes[0].Activation, seconds, $"M12S2 {what} timing");
                foreach (var (at, hit) in probes)
                    Check(Hit(at) == hit, $"M12S2 {what}: ({at.X}, {at.Z}) is {(hit ? "hit" : "safe")}");
            }

            // Wave 1: west fires water (8y circle) and aero (5y donut hole), east fires all four cones.
            Wave("first Blood Wakening", 5, 6, [(new(90, 102), true), (new(90, 110), true), (new(110, 106), true), (new(110, 94), true), (new(116, 100), true), (new(104, 100), true)]);
            var westWater = AOEs(f, wakening).Count(a => a.Shape is AOEShapeCircle { Radius: 8 } && a.Origin.AlmostEqual(new(90, 100), 0.1f));
            var westAero = AOEs(f, wakening).Count(a => a.Shape is AOEShapeDonut { InnerRadius: 5 } && a.Origin.AlmostEqual(new(90, 100), 0.1f));
            var eastCones = AOEs(f, wakening).Where(a => a.Shape is AOEShapeCone && a.Origin.AlmostEqual(new(110, 100), 0.1f))
                .Select(a => (int)MathF.Round(a.Rotation.Normalized().Deg)).Select(d => d == -180 ? 180 : d).Order().ToArray();
            Check(westWater == 1 && westAero == 1 && eastCones.SequenceEqual([-90, 0, 90, 180]), $"M12S2 first wave shapes (water {westWater}, aero {westAero}, cones {string.Join(' ', eastCones)})");
            for (var i = 0; i < 6; ++i)
                f.EventCast(f.Boss, (uint)S2.AID.LindwurmsWaterIII);
            Wave("second Blood Wakening", 10.1, 6, [(new(110, 102), true), (new(110, 110), true), (new(90, 106), true)]);
            Check(AOEs(f, wakening).Count(a => a.Shape is AOEShapeCone && a.Origin.AlmostEqual(new(90, 100), 0.1f)) == 4, "M12S2 second wave moves the cones to the west hole");
            for (var i = 0; i < 6; ++i)
                f.EventCast(f.Boss, (uint)S2.AID.SidewaysFireII);
            Check(AOEs(f, wakening).Length == 0 && ((CastCounter)wakening).NumCasts == 12, "M12S2 Blood Wakening ends after twelve hits");
        });

        foreach (var far in new[] { false, true })
        {
            RunGroup($"M12S2 Netherworld {(far ? "far" : "near")}", () =>
            {
                using var f = LindwurmFixture();
                foreach (var slot in Everyone)
                {
                    Move(f, Player(f, slot), Clock(slot, 4 + slot));
                    GiveStatus(f, Player(f, slot), (uint)(slot < 4 ? S2.SID.MutationA : S2.SID.MutationB), 30);
                }
                var netherworld = (GenericStackSpread)f.Activate(M12S2 + "Netherworld");
                f.StartCast(f.Boss, (uint)(far ? S2.AID.NetherworldFar : S2.AID.NetherworldNear), 4.3f);
                netherworld.Update();
                var stack = netherworld.Stacks.Single();
                CheckSlots([SlotOf(f, stack.Target)], [far ? 7 : 0], "M12S2 Netherworld stacks on the " + (far ? "farthest" : "closest") + " player");
                CheckSlots([.. Everyone.Where(s => stack.ForbiddenPlayers[s])], [0, 1, 2, 3], "M12S2 alphas stay out of the Netherworld stack");
                Check(stack.Radius == 6, "M12S2 Netherworld stack is 6y");
                CheckSeconds(f, stack.Activation, 5.9, "M12S2 Netherworld timing");
                f.EventCast(f.Boss, (uint)S2.AID.WailingWave);
                netherworld.Update();
                Check(netherworld.Stacks.Count == 0, "M12S2 Netherworld clears on the hit");
            });
        }
    }
}
