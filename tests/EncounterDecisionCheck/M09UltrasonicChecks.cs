using BossMod;
using BossMod.Components;
using M9 = BossMod.Dawntrail.Savage.M09SVampFatale;

internal static partial class EncounterChecks
{
    private static WPos LegacyCellPos(float degrees, float radius = 12f) => new WPos(100, 100) + radius * degrees.Degrees().ToDirection();

    static partial void CheckM09Ultrasonic()
    {
        RunGroup("M9 Ultrasonic upstream WTFDIG default unchanged", () =>
        {
            using var f = new Fixture("M09SVampFatale");
            AssignNavigationParty(f);
            var config = Service.Config.Get<M9.M09SVampFataleConfig>();
            var prevWtfd = config.UseWTFDIG;
            var prevLegacy = config.Game8LegacyUltrasonic;
            config.UseWTFDIG = true;
            config.Game8LegacyUltrasonic = false;
            try
            {
                var tank = (GenericBaitAway)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicSpreadTank");
                var rest = (GenericBaitAway)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicSpreadRest");
                var dps = (GenericBaitStack)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicSpreadDPS");
                var amp = (GenericBaitStack)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicAmp");
                f.StartCast(f.Boss, (uint)M9.AID.UltrasonicSpreadCast, 5f);
                Check(tank.CurrentBaits.Count > 0 || rest.CurrentBaits.Count > 0 || dps.CurrentBaits.Count > 0,
                    "M9 upstream Ultrasonic spread cast populates at least one bait component");
                Check(tank.CurrentBaits.Count == 1 && tank.CurrentBaits.All(b => b.Target.Role == Role.Tank && b.Shape is AOEShapeCone { HalfAngle.Deg: > 49.9f and < 50.1f }), "M9 upstream Ultrasonic aims the wide cone at one tank");
                Check(rest.CurrentBaits.Count == 1 && rest.CurrentBaits.All(b => b.Target.Role == Role.Healer), "M9 upstream Ultrasonic aims a narrow cone at one healer");
                Check(dps.CurrentBaits.Count == 1 && dps.CurrentBaits.All(b => b.Target.Role is Role.Melee or Role.Ranged), "M9 upstream Ultrasonic stacks the DPS cone on a DPS");
                f.EventCast(f.Boss, (uint)M9.AID.UltrasonicSpreadTank);
                f.EventCast(f.Boss, (uint)M9.AID.UltrasonicSpreadRest);
                f.FinishCast(f.Boss);
                Check(tank.CurrentBaits.Count == 0 && rest.CurrentBaits.Count == 0 && dps.CurrentBaits.Count == 0,
                    "M9 upstream Ultrasonic spread casts clear baits");

                f.StartCast(f.Boss, (uint)M9.AID.UltrasonicAmpCast, 5f);
                Check(amp.CurrentBaits.Count > 0, "M9 upstream UltrasonicAmp cast populates stack bait");
                f.EventCast(f.Boss, (uint)M9.AID.UltrasonicAmp);
                f.FinishCast(f.Boss);
                Check(amp.CurrentBaits.Count == 0, "M9 upstream UltrasonicAmp event clears bait");
            }
            finally
            {
                config.UseWTFDIG = prevWtfd;
                config.Game8LegacyUltrasonic = prevLegacy;
            }
        });

        RunGroup("M9 Ultrasonic opt-in legacy Game8 restored", () =>
        {
            using var f = new Fixture("M09SVampFatale");
            AssignNavigationParty(f);
            var config = Service.Config.Get<M9.M09SVampFataleConfig>();
            var prevWtfd = config.UseWTFDIG;
            var prevLegacy = config.Game8LegacyUltrasonic;
            var prevAssign = config.Assignments;
            config.UseWTFDIG = false;
            config.Game8LegacyUltrasonic = true;
            config.Assignments = M9.M09SVampFataleConfig.AssignmentStrategy.Game8;
            try
            {
                // 1) Lane isolation + late native cage-spawn completion
                var amp = f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.LegacyUltrasonicAmp");
                for (var slot = 0; slot < 8; slot += 2)
                    f.Status(f.World.Party[slot]!, 0, new((uint)M9.SID.HellAwaits, 0, f.Now.AddSeconds(20), 0));
                f.AddActor(0x700, (uint)M9.OID.CharnelCell, ActorType.Enemy, Class.None, LegacyCellPos(180));
                f.StartCast(f.Boss, (uint)M9.AID.UltrasonicAmpCast, 5f);
                Check(!f.Hints(amp, 1).ForbiddenZones.Any(z => z.shapeDistance is SDInvertedCone),
                    "M9 legacy: partial cages do not invent complete lane");
                for (var i = 0; i < 3; ++i)
                    f.AddActor((ulong)(0x701 + i), (uint)M9.OID.CharnelCell1, ActorType.Enemy, Class.None, LegacyCellPos(new[] { 90f, 45f, -45f }[i]));
                Check(f.Hints(amp, 1).ForbiddenZones.Any(z => z.shapeDistance is SDInvertedCone),
                    "M9 legacy: late native cage spawns complete Game8 SDInvertedCone lane");
                f.EventCast(f.Boss, (uint)M9.AID.UltrasonicAmp);
                f.FinishCast(f.Boss);

                // 2) Dead-anchor reassignment to surviving DPS
                var rest = (GenericBaitAway)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.LegacyUltrasonicSpreadRest");
                f.StartCast(f.Boss, (uint)M9.AID.UltrasonicSpreadCast, 5f);
                var missing = f.World.Party[5]!;
                Check(rest.CurrentBaits.Count == 2 && rest.CurrentBaits.Any(b => b.Target == missing),
                    "M9 legacy: initial DPS bait anchor selected");
                f.World.Execute(new ActorState.OpDead(missing.InstanceID, true));
                var survivor = f.Hints(rest, 7);
                Check(rest.CurrentBaits.Any(b => b.Target == f.World.Party[7]) && rest.CurrentBaits.All(b => b.Target != missing),
                    "M9 legacy: dead DPS anchor reassigned to surviving DPS");
                Check(survivor.ForbiddenZones.Any(z => z.shapeDistance is SDInvertedCone),
                    "M9 legacy: Game8 lane preserved after DPS death");
            }
            finally
            {
                config.UseWTFDIG = prevWtfd;
                config.Game8LegacyUltrasonic = prevLegacy;
                config.Assignments = prevAssign;
            }
        });

        // Runs the real state callbacks: the option is worthless if the encounter never activates its components.
        foreach (var (legacy, wtfdig) in new[] { (true, false), (true, true), (false, false), (false, true) })
        {
            RunGroup($"M9 Ultrasonic state wiring (legacy {legacy}, WTFDIG {wtfdig})", () =>
            {
                string[] upstream = ["UltrasonicSpreadTank", "UltrasonicSpreadRest", "UltrasonicSpreadDPS", "UltrasonicAmp"];
                string[] restored = ["LegacyUltrasonicSpreadTank", "LegacyUltrasonicSpreadRest", "LegacyUltrasonicAmp"];
                var expected = legacy && !wtfdig ? restored : upstream;
                var config = Service.Config.Get<M9.M09SVampFataleConfig>();
                var prevWtfd = config.UseWTFDIG;
                var prevLegacy = config.Game8LegacyUltrasonic;
                config.UseWTFDIG = wtfdig;
                config.Game8LegacyUltrasonic = legacy;
                try
                {
                    using var f = new Fixture("M09SVampFatale");
                    AssignNavigationParty(f);
                    string[] Active() => [.. f.Module.Components.Select(c => c.GetType().Name).Where(n => n.Contains("Ultrasonic")).Order()];
                    var towers = f.States().Single(s => s.Name == "Towers (party 1)");
                    f.EnterState(0, towers.ID);
                    Check(Active().Length == 0, "M9 Ultrasonic is inactive before the first towers");
                    f.TransitionTo(towers.NextStates![0].ID);
                    Check(Active().SequenceEqual(expected.Order()), $"M9 first towers activate exactly: {string.Join(", ", expected)}; got {string.Join(", ", Active())}");

                    // Toggling the option mid-mechanic must not strand the active set.
                    config.Game8LegacyUltrasonic = !legacy;
                    var puddles = f.States().Single(s => s.ID == towers.ID + 0x10u).NextStates![0];
                    f.TransitionTo(puddles.ID);
                    f.TransitionTo(puddles.NextStates![0].ID);
                    Check(Active().Length == 0, "M9 Ultrasonic is deactivated after the cells");
                    Check(!f.Errors.Any(e => e.Contains("Ultrasonic")), "M9 Ultrasonic wiring reports no activation errors");
                }
                finally
                {
                    config.UseWTFDIG = prevWtfd;
                    config.Game8LegacyUltrasonic = prevLegacy;
                }
            });
        }
    }
}
