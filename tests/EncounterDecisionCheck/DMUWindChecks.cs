using BossMod;
using BossMod.Dawntrail.Ultimate.DMU;
using System.Numerics;

internal static partial class EncounterChecks
{
    static partial void CheckDMUWind()
    {
        foreach (var rotation in new[] { 0f, 90f, 180f, 270f })
            foreach (var mirror in new[] { false, true })
                foreach (var fireFirst in new[] { false, true })
                    CheckYarnCrystals(rotation, mirror, fireFirst);
        CheckYarnWindStack();
        CheckYarnWindReturnReference();
    }

    private static void CheckYarnCrystals(float rotation, bool mirror, bool fireFirst)
    {
        using var f = new Fixture("DMU");
        DMUParty(f);
        var config = Service.Config.Get<DMUConfig>();
        config.YarnPirenStrategy = true;
        f.Activate("BossMod.Dawntrail.Ultimate.DMU.Crystals");
        var center = f.Module.Center;
        var windDir = new WDir(1, -1).Normalized().Rotate(rotation.Degrees());
        var waterDir = new WDir(mirror ? 1 : -1, mirror ? 1 : -1).Normalized().Rotate(rotation.Degrees());
        var water = f.AddActor(0x200, (uint)OID.WaterP3, ActorType.EventObj, Class.None, center + waterDir * 14.142136f);
        var fire = f.AddActor(0x201, (uint)OID.FireP3, ActorType.EventObj, Class.None, center - waterDir * 14.142136f);
        f.AddActor(0x202, (uint)OID.WindP3, ActorType.EventObj, Class.None, center + windDir * 14.142136f);
        foreach (var slot in new[] { 0, 4 }) f.Status(f.World.Party[slot]!, 0, new((uint)SID.Entropy, 0, f.Now.AddSeconds(fireFirst ? 10 : 30), 0));
        foreach (var slot in new[] { 1, 5 }) f.Status(f.World.Party[slot]!, 0, new((uint)SID.DynamicFluid, 0, f.Now.AddSeconds(fireFirst ? 30 : 10), 0));
        var component = f.Activate("BossMod.Dawntrail.Ultimate.DMU." + (fireFirst ? "FireCrystal" : "WaterCrystal"));
        WPos[] expected = [center + windDir * 7, center + windDir * 7, center + windDir * 7, center + windDir * 7,
            center + windDir * 19.5f, center + windDir * 19.5f, center + waterDir * 16 - windDir * 7, center + waterDir * 16 + windDir * 7];
        for (var slot = 0; slot < 8; ++slot)
            f.World.Execute(new ActorState.OpMove(f.World.Party[slot]!.InstanceID, new Vector4(expected[slot].X, 0, expected[slot].Z, 0)));
        component.Update();
        // The live first Thunder III is drawn opposite the wind, as in Yarn diagram134.
        var exdeath = f.AddActor(0x203, (uint)OID.Exdeath, ActorType.Enemy, Class.None, center - windDir * 14.142136f);
        f.Activate("BossMod.Dawntrail.Ultimate.DMU.ThunderIII");
        f.StartCast(exdeath, (uint)AID.ThunderIII, 7);
        for (var slot = 0; slot < 8; ++slot)
        {
            var hints = f.ModuleHints(slot, (PartyRolesConfig.Assignment)slot);
            Check(hints.ForbiddenZones.All(z => z.shapeDistance.Distance(expected[slot]) >= 0),
                $"DMU Yarn crystals role{slot} rotation{rotation} mirror{mirror} fireFirst{fireFirst}: assigned point survives all native element/Thunder hints");
            Check(hints.ForbiddenZones.Any(z => z.shapeDistance.Distance(center) < 0),
                $"DMU Yarn crystals role{slot}: role destination is actual movement requirement");
        }
        f.FinishCast(exdeath);
        f.World.Execute(new ActorState.OpDestroy((fireFirst ? fire : water).InstanceID));
        Check(f.Hints(component, 0, PartyRolesConfig.Assignment.MT).ForbiddenZones.Count == 0,
            "DMU Yarn resolved crystal releases its route before next element");
        config.YarnPirenStrategy = false;
    }

    private static void CheckYarnWindStack()
    {
        using var f = new Fixture("DMU");
        DMUParty(f);
        var config = Service.Config.Get<DMUConfig>();
        config.YarnPirenStrategy = true;
        var center = f.Module.Center;
        var source = f.AddActor(0x200, (uint)OID.Exdeath, ActorType.Enemy, Class.None, center + new WDir(10, -10));
        var kb = f.Activate("BossMod.Dawntrail.Ultimate.DMU.HeadTailWind");
        var cyclone = (BossMod.Components.GenericStackSpread)f.Activate("BossMod.Dawntrail.Ultimate.DMU.Cyclone");
        var preposition = center + new WDir(1, -1).Normalized() * 10;
        for (var slot = 0; slot < 8; ++slot)
        {
            f.Status(f.World.Party[slot]!, 0, new((uint)((slot & 1) == 0 ? SID.Headwind : SID.Tailwind), 0, f.Now.AddSeconds(30), 0));
            var toSource = (source.Position - preposition).Normalized();
            var facing = ((slot & 1) == 0 ? -toSource : toSource).ToAngle();
            f.World.Execute(new ActorState.OpMove(f.World.Party[slot]!.InstanceID, new(preposition.X, 0, preposition.Z, facing.Rad)));
        }
        f.StartCast(source, (uint)AID.VacuumWave, 8);
        cyclone.Update();
        Check(cyclone.Stacks.Count == 0, "DMU Yarn wind: center stack does not override pre-knockback positioning");
        config.YarnPirenStrategy = false;
        cyclone.Update();
        Check(cyclone.Stacks.Count == 8 && cyclone.Stacks.All(s => s.MinSize == 2),
            "DMU legacy wind remains eight individual two-person mechanics instead of Yarn eight-person formation");
        config.YarnPirenStrategy = true;
        cyclone.Update();
        for (var slot = 0; slot < 8; ++slot)
        {
            var hints = f.ModuleHints(slot, (PartyRolesConfig.Assignment)slot);
            Check(hints.ForbiddenZones.All(z => z.shapeDistance.Distance(preposition) >= 0), $"DMU Yarn wind role{slot}: required facing and10y knockback permit center landing");
            Check(hints.ForbiddenDirections.Count == 1 && hints.ForbiddenDirections[0].activation > f.Now.AddSeconds(7), $"DMU Yarn wind role{slot}: facing deadline follows actual cast finish");
            Check(hints.ForbiddenZones.Any(z => z.shapeDistance.Distance(center) < 0), $"DMU Yarn wind role{slot}: prevents premature center arrival before knockback");
        }
        f.EventCast(source, (uint)AID.VacuumWave);
        for (var slot = 0; slot < 8; ++slot)
        {
            f.Status(f.World.Party[slot]!, 0, default);
            f.World.Execute(new ActorState.OpMove(f.World.Party[slot]!.InstanceID, new(center.X, 0, center.Z, 0)));
        }
        cyclone.Update();
        Check(cyclone.Stacks.Count == 1 && cyclone.Stacks[0].MinSize == 8 && cyclone.Stacks[0].MaxSize == 8,
            "DMU Yarn wind: real Vacuum event creates8person stack even after wind debuffs cleanse");
        for (var slot = 0; slot < 8; ++slot)
        {
            var hints = f.ModuleHints(slot, (PartyRolesConfig.Assignment)slot);
            Check(hints.ForbiddenZones.All(z => z.shapeDistance.Distance(center) >= 0) && hints.ForbiddenZones.Any(z => z.shapeDistance.Distance(preposition) < 0),
                $"DMU Yarn wind role{slot}: all native active components permit center stack and reject old outer positions");
        }
        for (var slot = 0; slot < 8; ++slot) f.EventCast(source, (uint)AID.Cyclone, f.World.Party[slot]!.InstanceID);
        cyclone.Update();
        Check(cyclone.Stacks.Count == 0 && f.Hints(cyclone, 0).ForbiddenZones.Count == 0, "DMU Yarn wind: all8 actual Cyclone effects release stack movement");
        config.YarnPirenStrategy = false;
    }
    // The visual-only guide is exercised through real world cast/status callbacks and the
    // exact production assembly; the separate source check inspects circle color/coords.
    private static void CheckYarnWindReturnReference()
    {
        foreach (var radius in new[] { 8.52f, 9.99f, 10f, 10.01f, 12f })
        foreach (var rotation in new[] { 0f, 90f, 180f, 270f })
        {
            using var f = new Fixture("DMU");
            DMUParty(f);
            var config = Service.Config.Get<DMUConfig>();
            config.YarnPirenStrategy = true;
            try
            {
                var center = f.Module.Center;
                var dir = new WDir(-1, -1).Normalized().Rotate(rotation.Degrees());
                f.Activate("BossMod.Dawntrail.Ultimate.DMU.Crystals");
                f.AddActor(0x230, (uint)OID.WindP3, ActorType.EventObj, Class.None, center + dir * 14.142136f);
                var water = f.AddActor(0x231, (uint)OID.WaterP3, ActorType.EventObj, Class.None, center + dir.OrthoL() * 14.142136f);
                var fire = f.AddActor(0x232, (uint)OID.FireP3, ActorType.EventObj, Class.None, center - dir.OrthoL() * 14.142136f);
                f.World.Execute(new ActorState.OpDestroy(water.InstanceID));
                f.World.Execute(new ActorState.OpDestroy(fire.InstanceID));
                var source = f.AddActor(0x233, (uint)OID.Exdeath, ActorType.Enemy, Class.None, center + dir * radius);
                var chaos = f.AddActor(0x234, (uint)OID.Chaos, ActorType.Enemy, Class.None, center + dir * (radius + 1f));
                var expected = source.Position - dir * 5f;
                for (var i = 0; i < 8; ++i)
                {
                    var actor = f.World.Party[i]!;
                    var pos = i == 6 ? center - dir * 19f : expected;
                    f.World.Execute(new ActorState.OpMove(actor.InstanceID, new Vector4(pos.X, 0, pos.Z, 0)));
                    f.Status(actor, 0, new((uint)((i & 1) == 0 ? SID.Headwind : SID.Tailwind), 0, f.Now.AddSeconds(30), 0));
                }

                // Alternate live callback delivery and preexisting cast hydration.
                BossComponent guide;
                if (rotation % 180f == 0)
                {
                    guide = f.Activate("BossMod.Dawntrail.Ultimate.DMU.YarnWindReturnGuide");
                    Check(!Reference(guide, out _), "DMU Yarn return has no prelock spot");
                    f.StartCast(chaos, (uint)AID.UmbraSmash, 5f);
                    var text = new BossComponent.TextHints();
                    guide.AddHints(6, f.World.Party[6]!, text);
                    Check(!Reference(guide, out _) && text.Any(x => x.Item1.Contains("NOW")), "DMU Yarn return lock is urgent before Vacuum cast");
                    f.StartCast(source, (uint)AID.VacuumWave, 8f);
                }
                else
                {
                    f.StartCast(chaos, (uint)AID.UmbraSmash, 5f);
                    f.StartCast(source, (uint)AID.VacuumWave, 8f);
                    guide = f.Activate("BossMod.Dawntrail.Ultimate.DMU.YarnWindReturnGuide");
                }

                Check(Reference(guide, out var observed) && (observed - expected).Length() < 0.01f,
                    $"DMU Yarn return observed support centroid radius{radius} rotation{rotation} (no 10y cutoff)");
                for (var i = 0; i < 8; ++i)
                {
                    var text = new BossComponent.TextHints();
                    guide.AddHints(i, f.World.Party[i]!, text);
                    Check(text.Any(x => x.Item1.Contains((i & 1) == 0 ? "AWAY" : "TOWARD"))
                        && text.Any(x => x.Item1.Contains("reference only")), $"DMU Yarn return role{i}: facing and provenance");
                    var hints = f.Hints(guide, i, (PartyRolesConfig.Assignment)i);
                    Check(hints.ForbiddenZones.Count == 0 && hints.ForbiddenDirections.Count == 0,
                        $"DMU Yarn return role{i}: strictly visual; no AI constraint");
                }
                f.EventCast(chaos, (uint)AID.UmbraSmash);
                Check(Reference(guide, out _), "DMU Yarn return survives Umbra event until knockback");
                f.EventCast(source, (uint)AID.VacuumWave);
                var finished = new BossComponent.TextHints();
                guide.AddHints(6, f.World.Party[6]!, finished);
                Check(!Reference(guide, out _) && finished.Count == 0, "DMU Yarn return ends on observed Vacuum event");
            }
            finally { config.YarnPirenStrategy = false; }
        }

        static bool Reference(BossComponent component, out WPos point)
        {
            object[] arguments = [default(WPos)];
            var ok = (bool)component.GetType().GetMethod("TryStackReference")!.Invoke(component, arguments)!;
            point = (WPos)arguments[0];
            return ok;
        }
    }

}
