using BossMod;
using BossMod.Components;
using BossMod.Dawntrail.Ultimate.DMU;
using System.Numerics;

internal static partial class EncounterChecks
{
    private static void CheckDMULateSynthetic()
    {
        RunGroup("DMU P2 complete native Forsaken timeline", CheckForsakenNativeTimeline);
        RunGroup("DMU P2 repeated observations", CheckForsakenObservationDuplicates);
        RunGroup("DMU P5 elemental assignments across party roles", CheckCelestriadRolePermutations);
        RunGroup("DMU P4 mixed AntiLight roles", CheckAntiLightMixedRoles);
    }

    // Synthetic event sequence, not a recorded clear. The existing eight-round geometry matrix uses
    // manually activated solvers; this one tests their actual activation/deactivation callbacks.
    private static void CheckForsakenNativeTimeline()
    {
        var cfg = Service.Config.Get<DMUConfig>();
        var oldYarn = cfg.YarnPirenStrategy;
        var oldSouth = cfg.YarnPirenSouthAdjust;
        try
        {
            cfg.YarnPirenStrategy = true;
            foreach (var south in new[] { false, true })
            foreach (var future in new[] { false, true })
            {
                cfg.YarnPirenSouthAdjust = south;
                using var f = new Fixture("DMU");
                DMUParty(f);
                var boss = f.AddActor(0x205, (uint)OID.BossP2, ActorType.Enemy, Class.None, new(100, 100));
                f.EnterState(1, f.Module.StateMachine.Phases[1].InitialState.ID);
                f.Tick();
                f.TransitionTo(0x01000020);
                f.StartCast(boss, (uint)AID.Forsaken, 7);
                f.Advance(8.2);
                f.EventCast(boss, (uint)AID.Forsaken);
                f.FinishCast(boss);
                f.Advance(7);
                Check(StateIs(0x01000030), "DMU Forsaken synthetic starts first tower state after actual raidwide");
                var shape = Get("ForsakenShapes");
                var towers = (GenericTowers)Get("PathOfLight");
                var helper = f.AddActor(0x300, (uint)OID.Helper, ActorType.Enemy, Class.None, new(100, 100));
                var clones = Enumerable.Range(0, 4).Select(i => f.AddActor((ulong)(0x400 + i), (uint)OID.P2KefkaHelpers, ActorType.Enemy, Class.None, new(80 + i * 10, 100))).ToArray();
                uint[] towerStates = [0x01000030, 0x01000040, 0x01000060, 0x01000070, 0x01000090, 0x01000100, 0x01000120, 0x01000130];
                uint[] waitStates = [0x01000050, 0x01000080, 0x01000110, 0x01000140];
                uint[] nextStates = [0x01000040, 0x01000050, 0x01000070, 0x01000080, 0x01000100, 0x01000110, 0x01000130, 0x01000140];


                for (var wave = 1; wave <= 8; ++wave)
                {
                    // Valid fixed pairs, switches at rounds 4 and 8; alternating odd/even marker patterns.
                    bool groupB = wave is >= 4 and <= 7;
                    int tank = groupB ? 1 : 0;
                    int healer = tank + 2, melee = tank + 4, ranged = tank + 6;
                    var icons = Enumerable.Repeat((uint)IconID.TowerSpreadIcon, 8).ToArray();
                    if ((wave & 1) == 1)
                    {
                        icons[tank] = icons[melee] = (uint)IconID.TowerStackIcon;
                        icons[healer] = (uint)IconID.TowerConeIcon;
                    }
                    else
                    {
                        icons[tank] = icons[melee] = (uint)IconID.TowerConeIcon;
                    }
                    for (var slot = 0; slot < 8; ++slot)
                        f.World.Execute(new ActorState.OpIcon(f.World.Party[slot]!.InstanceID, icons[slot], 0));
                    shape.Update();
                    if (wave == 8)
                    {
                        // Both priority and south-adjust must reject crossed marker kinds before accepting valid marks.
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind1, f.World.Party[healer]!.InstanceID));
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore1, f.World.Party[melee]!.InstanceID));
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind2, f.World.Party[ranged]!.InstanceID));
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore2, f.World.Party[tank]!.InstanceID));
                        shape.Update();
                        Check(Read<BitMask>(shape, "swSoakers").None() && Read<BitMask>(shape, "seSoakers").None(),
                            $"DMU Forsaken synthetic wave 8 ({(south ? "south-adjust" : "priority")}): reject crossed kinds");
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore1, f.World.Party[healer]!.InstanceID));
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind1, f.World.Party[melee]!.InstanceID));
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Bind2, f.World.Party[tank]!.InstanceID));
                        f.World.Execute(new WaymarkState.OpSignChange(Sign.Ignore2, f.World.Party[ranged]!.InstanceID));
                        shape.Update();
                    }
                    f.World.Execute(new WorldState.OpMapEffect(4, 0x00020001));
                    f.World.Execute(new WorldState.OpMapEffect(6, 0x00020001));
                    towers.Update();

                    if (wave is 3 or 5 or 7)
                        CheckCloneWait(waitStates[wave / 2 - 1], new WPos(100, future ? 92.65685f : 107.65685f), towerStates[wave - 1]);
                    Check(StateIs(towerStates[wave - 1]), $"DMU Forsaken native wave {wave} enters expected tower state");
                    var solver = Get((wave & 1) == 1 ? "ForsakenSolverSet1" : "ForsakenSolverSet2");
                    for (var slot = 0; slot < 8; ++slot)
                        Check(f.Hints(solver, slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones.Count == 1,
                            $"DMU Forsaken native wave {wave}, role {slot} has assigned route");

                    var resolving = towers.Towers.ToArray();
                    void ResolveTower(int i)
                    {
                        var p = resolving[i].Position;
                        f.World.Execute(new ActorState.OpMove(helper.InstanceID, new(p.X, 0, p.Z, 0)));
                        f.EventCast(helper, (uint)AID.ThePathOfLight);
                    }
                    f.Advance(Math.Max(0, f.Module.StateMachine.ActiveState!.Duration - 0.1));
                    ResolveTower(0);
                    f.Advance(0.1);
                    Check(StateIs(towerStates[wave - 1]), $"DMU Forsaken native wave {wave} does not advance on only one tower");
                    if (wave is 3 or 5 or 7)
                    {
                        for (var i = 0; i < 3; ++i) f.EventCast(clones[i], (uint)AID.AllThingsEnding);
                        f.Advance(0);
                    }
                    ResolveTower(1);
                    f.Advance(0);
                    if (wave is 3 or 5 or 7)
                    {
                        Check(StateIs(towerStates[wave - 1]), $"DMU Forsaken native wave {wave} still waits for fourth kick");
                        f.EventCast(clones[3], (uint)AID.AllThingsEnding);
                        foreach (var clone in clones) f.FinishCast(clone);
                        f.Advance(0);
                    }
                    Check(StateIs(nextStates[wave - 1]), $"DMU Forsaken native wave {wave} advances only once both towers and required kicks resolved");
                    Check(towers.Towers.Count == 0, $"DMU Forsaken native wave {wave} clears both towers");
                }
                CheckCloneWait(waitStates[3], new WPos(100, 82), 0x01000145);
                for (var i = 0; i < 3; ++i) f.EventCast(clones[i], (uint)AID.AllThingsEnding);
                f.Advance(f.Module.StateMachine.ActiveState!.Duration);
                Check(StateIs(0x01000145), "DMU final Forsaken waits for fourth clone resolution");
                f.EventCast(clones[3], (uint)AID.AllThingsEnding);
                foreach (var clone in clones) f.FinishCast(clone);
                f.Advance(0);
                Check(StateIs(0x01000150), "DMU final Forsaken advances to the raidwide");
                Check(!f.Module.Components.Any(c => c.GetType().Name.StartsWith("Forsaken") || c.GetType().Name.StartsWith("AllThingsEnding")), "DMU final Forsaken clears route and clone components");
                Check(f.Errors.Count == 0, "DMU native Forsaken sequence no missing component/timeout fallback");
                f.Module.StateMachine.Reset();
                Check(f.Module.Components.Count == 0, "DMU native Forsaken wipe leaves no components");

                bool StateIs(uint id) => f.Module.StateMachine.ActiveState?.ID == id;
                BossComponent Get(string name) => f.Module.Components.Single(c => c.GetType().Name == name);
                void CheckCloneWait(uint waitID, WPos target, uint nextID)
                {
                    Check(StateIs(waitID), $"DMU native clone wait {waitID:X}");
                    var bait = Get("AllThingsEnding");
                    f.StartCast(boss, (uint)(future ? AID.FuturesEndCast : AID.PastsEndCast), 5);
                    foreach (var clone in clones)
                        f.EventCast(clone, (uint)(future ? AID.FuturesEndSpread1 : AID.PastsEndSpread1));
                    f.FinishCast(boss);
                    bait.Update();
                    if (waitID == 0x01000140)
                    {
                        for (var slot = 0; slot < 8; ++slot)
                            Check(f.Hints(bait, slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones.Count == 0,
                                $"DMU final Forsaken role {slot} does not invent a destination without waymark A");
                        f.World.Execute(new WaymarkState.OpWaymarkChange(Waymark.A, new(100, 0, 82)));
                    }
                    for (var slot = 0; slot < 8; ++slot)
                    {
                        var zones = f.Hints(bait, slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones;
                        Check(zones.Count == 1 && zones[0].shapeDistance.Distance(target) >= 0,
                            $"DMU native clone wait {waitID:X} role {slot} targets expected bait side");
                    }
                    f.Advance(f.Module.StateMachine.ActiveState!.Duration);
                    Check(StateIs(waitID), "DMU native clone wait cannot advance without lock cast");
                                        // Synthetic locked cleaves face out from the north edge, leaving tower-side destinations clear.
                    // Other existing fixtures deliberately cover the destination and check that routing is held.
                    for (var i = 0; i < clones.Length; ++i)
                    {
                        var clone = clones[i];
                        f.World.Execute(new ActorState.OpMove(clone.InstanceID, new(91 + i * 6, 0, 80, 180f.Degrees().Rad)));
                        f.StartCast(clone, (uint)AID.AllThingsEnding, 5);
                    }
                    bait.Update();
                    f.Advance(0);
                    Check(StateIs(nextID), $"DMU native clone lock advances to {nextID:X}");
                    for (var slot = 0; slot < 8; ++slot)
                        Check(!f.Hints(bait, slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones.Any(z => z.shapeDistance is SDInvertedCircle),
                            $"DMU native clone lock releases waiting route role {slot}");
                }
            }
        }
        finally
        {
            cfg.YarnPirenStrategy = oldYarn;
            cfg.YarnPirenSouthAdjust = oldSouth;
        }
    }

    // Existing fixture checks one element ordering and a fixed role assignment. Permute the element blocks
    // and shift the role assignments, so no tank/healer/melee/ranged slot always has the same debuff.
    // Expected values come from the documented Yan rule: advance one element clockwise each wave;
    // neutral pair takes the second clockwise tower of the doubled element.
    private static void CheckCelestriadRolePermutations()
    {
        var cfg = Service.Config.Get<DMUConfig>();
        var oldYarn = cfg.YarnPirenStrategy;
        try
        {
            cfg.YarnPirenStrategy = true;
            OID[] oids = [OID.IceTower, OID.FireTower, OID.ThunderTower];
            SID[] debuffs = [SID.IceResistanceDownII, SID.FireResistanceDownII, SID.LightningResistanceDownII];
            int[][] orders = [[0, 1, 2], [0, 2, 1], [1, 0, 2], [1, 2, 0], [2, 0, 1], [2, 1, 0]];
            int[][] waves = [[0, 1, 3, 6], [1, 3, 4, 6], [1, 4, 6, 7]];
            int[][] expectedByBlock = [[3, 6, 0, 1], [6, 1, 3, 4], [1, 4, 6, 7]];
            foreach (var order in orders)
            for (var shift = 0; shift < 8; ++shift)
            {
                using var f = new Fixture("DMU");
                OrchestraBoss(f);
                f.Module.ClearComponents(_ => true);
                var component = (GenericTowers)f.Activate("BossMod.Dawntrail.Ultimate.DMU.Celestriad");
                Actor[] actors = new Actor[9];
                for (var i = 8; i >= 0; --i)
                    actors[i] = f.AddActor((ulong)(0x300 + i), (uint)oids[order[i / 3]], ActorType.EventObj, Class.None,
                        f.Module.Center + 14 * (180 - i * 40).Degrees().ToDirection());
                for (var slot = 0; slot < 8; ++slot)
                {
                    var block = ((slot + shift) % 8) / 2;
                    if (block < 3) f.Status(f.World.Party[slot]!, 0, new((uint)debuffs[order[block]], 0, f.Now.AddSeconds(12), 0));
                }
                for (var wave = 0; wave < 3; ++wave)
                {
                    foreach (var i in waves[wave].Reverse()) Animation(actors[i], Animations.TowerGlow);
                    component.Update();
                    for (var slot = 0; slot < 8; ++slot)
                    {
                        var block = ((slot + shift) % 8) / 2;
                        var dest = actors[expectedByBlock[wave][block]];
                        var eligible = component.Towers.Where(t => !t.ForbiddenSoakers[slot]).ToArray();
                        Check(eligible.Length == 1 && eligible[0].ActorID == dest.InstanceID,
                            $"DMU P5 Celestriad order {string.Join("", order)} shift {shift} wave {wave + 1} role {slot}");
                        f.World.Execute(new ActorState.OpMove(f.World.Party[slot]!.InstanceID, new(dest.Position.X, 0, dest.Position.Z, 0)));
                    }
                    for (var slot = 0; slot < 8; ++slot)
                    {
                        var zones = f.ModuleHints(slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones;
                        Check(zones.Count > 0 && zones.All(z => z.shapeDistance.Distance(f.World.Party[slot]!.Position) >= 0),
                            $"DMU P5 Celestriad order {string.Join("", order)} shift {shift} wave {wave + 1} role {slot} assigned position permitted");
                    }
                    f.World.Frame.Timestamp = f.Now.AddSeconds(6.1);
                    foreach (var i in waves[wave]) Animation(actors[i], Animations.TowerExplosion);
                    component.Update();
                    for (var slot = 0; slot < 8; ++slot) f.Status(f.World.Party[slot]!, 0, default);
                    Check(component.Towers.Count == 0 && component.NumCasts == (wave + 1) * 4,
                        "DMU P5 Celestriad full wave clears all four towers");
                }
                void Animation(Actor actor, Animations anim)
                {
                    var state = (uint)anim;
                    f.World.Execute(new ActorState.OpEventObjectAnimation(actor.InstanceID, (ushort)(state >> 16), (ushort)state));
                }
            }
        }
        finally { cfg.YarnPirenStrategy = oldYarn; }
    }
    // Mixed statuses in one party expose slot leakage that homogeneous all-role or slot-zero-only
    // tests cannot catch. Rotate the same diagram and swap the physical beam sides.
    private static void CheckAntiLightMixedRoles()
    {
        var cfg = Service.Config.Get<DMUConfig>();
        var oldYarn = cfg.YarnPirenStrategy;
        try
        {
            cfg.YarnPirenStrategy = true;
            foreach (var facing in new[] { 0f, 90f, 180f, 270f })
            foreach (var whiteOnLeft in new[] { false, true })
            foreach (var truth in new[] { false, true })
            foreach (var swap in new[] { false, true })
            {
                using var f = new Fixture("DMU");
                DMUParty(f);
                f.Activate("BossMod.Dawntrail.Ultimate.DMU.GrandCrossOrder");
                var anti = f.Activate("BossMod.Dawntrail.Ultimate.DMU.AntiLight");
                var north = -facing.Degrees().ToDirection();
                var east = north.OrthoR();
                var neo = f.AddActor(0x700, (uint)OID.NeoExdeath, ActorType.Enemy, Class.None, f.Module.Center + north * 20);
                for (var set = 0; set < 3; ++set)
                {
                    f.Status(neo, 0, new(2056, truth ? (ushort)0x462 : (ushort)0x461, f.Now.AddSeconds(30), 0));
                    f.StartCast(neo, 47892, 9);
                    f.FinishCast(neo);
                    f.Status(neo, 0, default);
                }
                for (var slot = 0; slot < 8; ++slot)
                {
                    bool death = slot % 4 < 2;
                    bool black = (slot & 1) == 0;
                    f.Status(f.World.Party[slot]!, 0, new(death ? 1382u : 454u, 0, f.Now.AddSeconds(8), 0));
                    if (slot != 7)
                        f.Status(f.World.Party[slot]!, 1, new(black ? 4888u : 4887u, 0, f.Now.AddSeconds(8), 0));
                }
                float whiteSide = whiteOnLeft ? -1f : 1f;
                var white = AddFacing(f, 0x701, f.Module.Center + north * 20 + east * (10.5f * whiteSide), facing);
                var blackBeam = AddFacing(f, 0x702, f.Module.Center + north * 20 - east * (10.5f * whiteSide), facing);
                f.StartCast(blackBeam, 50069, 5.5f);
                f.StartCast(white, 50068, 5.5f);
                f.StartCast(neo, swap ? 50066u : 50081u, 5);
                anti.Update();
                Check(f.Hints(anti, 7, PartyRolesConfig.Assignment.R2).ForbiddenZones.Count == 0,
                    "DMU mixed AntiLight incomplete R2 wound does not copy another role's answer");
                f.Status(f.World.Party[7]!, 1, new(4887u, 0, f.Now.AddSeconds(8), 0));
                anti.Update();
                for (var slot = 0; slot < 8; ++slot)
                {
                    var death = slot % 4 < 2;
                    var black = (slot & 1) == 0;
                    var requirePhysicalWhite = (death == black) ^ !truth ^ swap;
                    var side = requirePhysicalWhite ? whiteSide : -whiteSide;
                    var expected = f.Module.Center + east * (7 * side) + north * (slot < 4 ? 9 : -9);
                    var wrong = f.Module.Center - east * (7 * side) + north * (slot < 4 ? 9 : -9);
                    var role = (PartyRolesConfig.Assignment)slot;
                    var label = $"DMU mixed AntiLight facing {facing} white-left {whiteOnLeft} truth {truth} swap {swap} role {slot}";
                    Check(SameSpot(ComponentSpot(anti, "YarnSpot", slot, role), expected), label + " expected role spot");
                    var zones = f.Hints(anti, slot, role);
                    Check(zones.ForbiddenZones.Count == 2 && zones.GoalZones.Count == 1 &&
                        zones.ForbiddenZones.All(z => z.shapeDistance.Distance(expected) >= 0) &&
                        zones.ForbiddenZones.Any(z => z.shapeDistance.Distance(wrong) < 0), label + " required beam permits spot, rejects opposite");
                }
                f.FinishCast(white);
                f.FinishCast(blackBeam);
                for (var slot = 0; slot < 8; ++slot)
                    Check(f.Hints(anti, slot, (PartyRolesConfig.Assignment)slot).ForbiddenZones.Count == 0,
                        "DMU mixed AntiLight beam completion clears every role");
            }
        }
        finally { cfg.YarnPirenStrategy = oldYarn; }
    }


}
