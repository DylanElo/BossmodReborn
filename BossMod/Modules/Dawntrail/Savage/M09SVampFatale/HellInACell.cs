namespace BossMod.Dawntrail.Savage.M09SVampFatale;

// draw hints based on hector guide? config file for different strats? let user handle it?
// if soaked 1st tower, hell awaits status lasts enough to prevent soaking 2nd
// need to set up party config roles to determine 1st set of towers
sealed class BloodyBondage(BossModule module) : Components.CastTowers(module, (uint)AID.BloodyBondage, 4f, 1, 1)
{
    private static readonly M09SVampFataleConfig _config = Service.Config.Get<M09SVampFataleConfig>();
    private static readonly PartyRolesConfig _partyConfig = Service.Config.Get<PartyRolesConfig>();
    private BitMask _soaked;
    // Role that takes each tower, clockwise from north. Game8 (JP): tank, melee, ranged, healer.
    private static string[] TowerLabels => _config.Assignments == M09SVampFataleConfig.AssignmentStrategy.Game8 ? ["T", "M", "R", "H"] : ["T", "H", "M", "R"];

    // (towers[i].Position - Arena.Center).ToAngle().Deg, Util/Angle says S=0, W=-90, E=90, N=-/+180
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            Towers.Add(new(spell.LocXZ, Radius, MinSoakers, MaxSoakers, _soaked, Module.CastFinishAt(spell), caster.InstanceID));

            if (Towers.Count == 4)
            {
                Towers.Sort(delegate (Tower x, Tower y)
                {
                    var north = Angle.AnglesCardinals[2];
                    var xAngle = (x.Position - Arena.Center).ToAngle();
                    var yAngle = (y.Position - Arena.Center).ToAngle();

                    var xDeg = xAngle.AlmostEqual(north, 0.01f) ? 180f : xAngle.Deg;
                    var yDeg = yAngle.AlmostEqual(north, 0.01f) ? 180f : yAngle.Deg;

                    return xDeg < yDeg ? 1 : -1;
                });
            }
        }
    }

    public override void OnStatusGain(Actor actor, ref ActorStatus status)
    {
        if (status.ID == (uint)SID.HellAwaits)
        {
            var slot = Raid.FindSlot(actor.InstanceID);
            _soaked.Set(slot);
        }
    }
    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (!_config.ShowTowerOrder)
        {
            base.DrawArenaForeground(pcSlot, pc);
            return;
        }

        if (Towers.Count != 4)
        {
            return;
        }

        var index = GetTowerIndex(pcSlot);
        var towers = CollectionsMarshal.AsSpan(Towers);
        var len = towers.Length;

        // couldn't get tower index (party not configured or index error)
        if (index == -1)
        {
            //base.DrawArenaForeground(pcSlot, pc);
            for (var i = 0; i < len; ++i)
            {
                var isInside = towers[i].IsInside(pc);
                var numInside = towers[i].NumInside(Module);

                if (isInside && numInside == 1)
                {
                    towers[i].Shape.Outline(Arena, towers[i].Position, towers[i].Rotation, Colors.Safe);
                }
                else if (isInside && numInside > 1)
                {
                    towers[i].Shape.Draw(Arena, towers[i].Position, towers[i].Rotation, default);
                }
                else if (numInside == 0)
                {
                    towers[i].Shape.Outline(Arena, towers[i].Position, towers[i].Rotation, default, 2f);
                    Arena.TextWorld(towers[i].Position, TowerLabels[i], Colors.Safe);
                }
            }
        }
        else
        {
            var actorParty = (NumCasts / 4 + 1) == GetLightParty(pcSlot);

            // not in light party that's doing towers
            if (!actorParty)
            {
                for (var i = 0; i < len; ++i)
                {
                    towers[i].Shape.Draw(Arena, towers[i].Position, towers[i].Rotation, default);
                }
                return;
            }

            ref readonly var mytower = ref towers[index];
            var isInside = mytower.IsInside(pc);
            mytower.Shape.Outline(Arena, mytower.Position, mytower.Rotation, isInside ? Colors.Safe : default, 2f);
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (!_config.ShowTowerOrder)
        {
            base.AddHints(slot, actor, hints);
            return;
        }

        if (Towers.Count != 4)
        {
            return;
        }

        var index = GetTowerIndex(slot);

        // couldn't get tower index (party not configured or index error)
        if (index == -1)
        {
            base.AddHints(slot, actor, hints);
            return;
        }
        else
        {
            var actorParty = (NumCasts / 4 + 1) == GetLightParty(slot);

            // not in light party that's doing towers
            if (!actorParty)
            {
                return;
            }

            base.AddHints(slot, actor, hints);
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!_config.EnableTowerOrder)
        {
            base.AddAIHints(slot, actor, assignment, hints);
            return;
        }

        if (Towers.Count != 4)
        {
            return;
        }

        var index = GetTowerIndex(slot);
        var towers = CollectionsMarshal.AsSpan(Towers);

        // couldn't get tower index (party not configured or index error)
        if (index == -1)
        {
            base.AddAIHints(slot, actor, assignment, hints);
            return;
        }
        else
        {
            var actorParty = (NumCasts / 4 + 1) == GetLightParty(slot);

            // not in light party that's doing towers
            if (!actorParty)
            {
                var len = towers.Length;
                for (var i = 0; i < len; ++i)
                {
                    hints.AddForbiddenZone(towers[i].Shape, towers[i].Position, default, towers[i].Activation);
                }
            }
            else
            {
                ref readonly var t = ref towers[index];
                if (_config.Assignments == M09SVampFataleConfig.AssignmentStrategy.Game8)
                {
                    // be in the tower by the time the cast finishes, melee keep uptime while there is still time to walk
                    hints.AddForbiddenZone(new SDInvertedCircle(t.Position, Radius), t.Activation);
                    var len = towers.Length;
                    for (var i = 0; i < len; ++i)
                    {
                        if (i != index)
                        {
                            hints.AddForbiddenZone(towers[i].Shape, towers[i].Position, default, towers[i].Activation);
                        }
                    }
                }
                else
                {
                    hints.GoalZones.Add(AIHints.GoalSingleTarget(t.Position, 3f, 9f));
                }
            }
        }
    }

    private int GetTowerIndex(int pcSlot)
    {
        if (_partyConfig.SlotsPerAssignment(Raid).Length == 0)
        {
            return -1;
        }

        var assignment = _partyConfig[Raid.Members[pcSlot].ContentId];
        var index = assignment switch
        {
            PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.OT => 0,
            PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2 => 1,
            PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2 => 2,
            PartyRolesConfig.Assignment.R1 or PartyRolesConfig.Assignment.R2 => 3,
            _ => -1
        };

        return _config.Assignments != M09SVampFataleConfig.AssignmentStrategy.Game8 ? index : index switch
        {
            1 => 3, // healer
            2 => 1, // melee
            3 => 2, // ranged
            _ => index
        };
    }

    private int GetLightParty(int pcSlot)
    {
        if (_partyConfig.SlotsPerAssignment(Raid).Length == 0)
        {
            return 0;
        }

        var assignment = _partyConfig[Raid.Members[pcSlot].ContentId];
        var lp = assignment switch
        {
            PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.R1 or PartyRolesConfig.Assignment.H1 => 1,
            PartyRolesConfig.Assignment.OT or PartyRolesConfig.Assignment.M2 or PartyRolesConfig.Assignment.R2 or PartyRolesConfig.Assignment.H2 => 2,
            _ => 0
        };

        return lp;
    }
}
// TODO: only draw adds if sharing the same status; set priority based on status; any difference between 3 adds?
// draw circle around cell that player is in; if player isn't inside cell, draw circles around all cells to avoid
sealed class CharnelCells(BossModule module) : Components.AddsMulti(module, [(uint)OID.CharnelCell, (uint)OID.CharnelCell1, (uint)OID.CharnelCell2]);
sealed class BloodyBondageUndeadDeathmatch(BossModule module) : Components.CastTowers(module, (uint)AID.BloodyBondageUndeadDeathmatch, 6f, 4, 4)
{
    private static readonly M09SVampFataleConfig _config = Service.Config.Get<M09SVampFataleConfig>();
    private static readonly PartyRolesConfig _partyConfig = Service.Config.Get<PartyRolesConfig>();

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!_config.EnableDeathmatch)
        {
            base.AddAIHints(slot, actor, assignment, hints);
            return;
        }

        if (Towers.Count != 2)
        {
            return;
        }

        var lightparty = GetLightParty(slot);
        if (lightparty == 0)
        {
            return;
        }

        var lpTowers = new Tower[2];
        var towers = CollectionsMarshal.AsSpan(Towers);
        var len = towers.Length;

        for (var i = 0; i < len; ++i)
        {
            var angle = (towers[i].Position - Arena.Center).ToAngle();
            if (angle.AlmostEqual(Angle.AnglesCardinals[0], 0.01f) || angle.AlmostEqual(Angle.AnglesCardinals[2], 0.01f))
            {
                lpTowers[0] = towers[i];
            }
            else if (angle.AlmostEqual(Angle.AnglesCardinals[1], 0.01f) || angle.AlmostEqual(Angle.AnglesCardinals[3], 0.01f))
            {
                lpTowers[1] = towers[i];
            }
        }

        hints.GoalZones.Add(AIHints.GoalSingleTarget(lpTowers[lightparty - 1].Position, 5f, 9f));
    }

    private int GetLightParty(int pcSlot)
    {
        if (_partyConfig.SlotsPerAssignment(Raid).Length == 0)
        {
            return 0;
        }

        var assignment = _partyConfig[Raid.Members[pcSlot].ContentId];
        var lp = assignment switch
        {
            PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.R1 or PartyRolesConfig.Assignment.H1 => 1,
            PartyRolesConfig.Assignment.OT or PartyRolesConfig.Assignment.M2 or PartyRolesConfig.Assignment.R2 or PartyRolesConfig.Assignment.H2 => 2,
            _ => 0
        };

        return lp;
    }
}
// add hint on where to stand as tank (middle of long side)
sealed class UltrasonicSpreadTank(BossModule module) : Components.GenericBaitAway(module, (uint)AID.UltrasonicSpreadTank)
{
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.UltrasonicSpreadCast)
        {
            var party = Raid.WithoutSlot(false, true, true);
            var len = party.Length;

            for (var i = 0; i < len; ++i)
            {
                if (party[i].Role == Role.Tank)
                {
                    // 1st party has .5s or so of status left when next baits happen
                    var status = party[i].FindStatus((uint)SID.HellAwaits);
                    if (status == null || status.Value.ExpireAt.AddSeconds(-1) < WorldState.CurrentTime)
                    {
                        CurrentBaits.Add(new(caster, party[i], new AOEShapeCone(40f, 50f.Degrees())));
                        return;
                    }
                }
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            CurrentBaits.Clear();
        }
    }
}
// add hint on where to stand if healer/dps
sealed class UltrasonicSpreadRest(BossModule module) : Components.GenericBaitAway(module, (uint)AID.UltrasonicSpreadRest)
{
    private readonly AOEShapeCone _cone = new(40f, 22.5f.Degrees());
    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.UltrasonicSpreadCast)
        {
            var party = Raid.WithoutSlot(false, true, true);
            var len = party.Length;

            for (var i = 0; i < len; ++i)
            {
                if (party[i].Role == Role.Healer && !UltrasonicAmp.InCell(party[i], WorldState.CurrentTime))
                {
                    CurrentBaits.Add(new(caster, party[i], _cone, Module.CastFinishAt(spell)));
                    return;
                }
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            CurrentBaits.Clear();
        }
    }
}

sealed class UltrasonicSpreadDPS(BossModule module) : Components.GenericBaitStack(module, (uint)AID.UltrasonicSpreadRest)
{
    private readonly AOEShapeCone _cone = new(40f, 22.5f.Degrees());

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.UltrasonicSpreadCast)
        {
            Actor? target = null;
            BitMask allowed = default;
            var party = Raid.WithSlot(false, true, true);
            var len = party.Length;

            for (var i = 0; i < len; ++i)
            {
                ref readonly var p = ref party[i];
                if (p.Item2.Role is Role.Melee or Role.Ranged && !UltrasonicAmp.InCell(p.Item2, WorldState.CurrentTime))
                {
                    target ??= p.Item2;
                    allowed.Set(p.Item1);
                }
            }

            if (target != null)
            {
                CurrentBaits.Add(new(caster, target, _cone, Module.CastFinishAt(spell), forbidden: ~allowed));
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            CurrentBaits.Clear();
        }
    }
}

sealed class UltrasonicAmp(BossModule module) : Components.GenericBaitStack(module, (uint)AID.UltrasonicAmp)
{
    private readonly AOEShapeCone _cone = new(40f, 50f.Degrees());

    public static bool InCell(Actor actor, DateTime now) => actor.FindStatus((uint)SID.HellAwaits) is { } status && status.ExpireAt.AddSeconds(-1d) >= now;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.UltrasonicAmpCast)
        {
            Actor? target = null;
            BitMask forbidden = default;
            var party = Raid.WithSlot(false, true, true);
            var len = party.Length;

            for (var i = 0; i < len; ++i)
            {
                ref readonly var p = ref party[i];
                if (InCell(p.Item2, WorldState.CurrentTime))
                {
                    forbidden.Set(p.Item1);
                }
                else if (p.Item2.Role == Role.Tank)
                {
                    target ??= p.Item2;
                }
            }

            if (target != null)
            {
                CurrentBaits.Add(new(caster, target, _cone, Module.CastFinishAt(spell), forbidden: forbidden));
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            CurrentBaits.Clear();
        }
    }
}

// Opt-in legacy Game8 Ultrasonic lane isolation restored from pre-merge 252a1d92f.
// Only active when M09SVampFataleConfig.Game8LegacyUltrasonic == true && !UseWTFDIG.
// Upstream WTFDIG classes (UltrasonicSpreadTank/Rest/DPS/Amp) remain completely untouched.
abstract class UltrasonicBaitsLegacy(BossModule module, AID aid, bool spread, bool tanks) : Components.GenericBaitAway(module, (uint)aid)
{
    private readonly List<WPos> _cells = [];
    private readonly HashSet<ulong> _participants = [];
    private DateTime _activation;
    private Actor? _source;
    private bool _groupResolved;
    private static readonly M09SVampFataleConfig _config = Service.Config.Get<M09SVampFataleConfig>();

    private bool Enabled => _config.Game8LegacyUltrasonic && !_config.UseWTFDIG;
    private static int Group(Actor actor) => actor.Role == Role.Tank ? 0 : actor.Role == Role.Healer ? 2 : 1;
    private bool Present(Actor actor) => !actor.IsDead && !actor.IsDestroyed && Raid.FindSlot(actor.InstanceID) >= 0;
    private bool Participant(Actor actor) => Present(actor) && _participants.Contains(actor.InstanceID);
    private bool SameGroup(Actor a, Actor b) => a == b || _groupResolved && Participant(a) && Participant(b) && (!spread || Group(a) == Group(b));

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (!Enabled || spell.Action.ID != (uint)(spread ? AID.UltrasonicSpreadCast : AID.UltrasonicAmpCast))
            return;
        CurrentBaits.Clear();
        _cells.Clear();
        _participants.Clear();
        _source = caster;
        _activation = Module.CastFinishAt(spell);
        foreach (var actor in Raid.WithoutSlot(false, true, true))
        {
            var status = actor.FindStatus((uint)SID.HellAwaits);
            if (status == null || status.Value.ExpireAt.AddSeconds(-1) < WorldState.CurrentTime)
                _participants.Add(actor.InstanceID);
        }
        var participants = Raid.WithoutSlot(false, true, true).Where(Participant).ToArray();
        _groupResolved = participants.Length == 4 && participants.Count(p => p.Role == Role.Tank) == 1
            && participants.Count(p => p.Role == Role.Healer) == 1 && participants.Count(p => p.Role is Role.Melee or Role.Ranged) == 2;
        foreach (var actor in Raid.WithoutSlot(false, true, true))
        {
            if (!Participant(actor) || (tanks ? actor.Role != Role.Tank : actor.Role == Role.Tank))
                continue;
            if (CurrentBaits.Any(b => !spread || Group(b.Target) == Group(actor)))
                continue;
            CurrentBaits.Add(new(caster, actor, new AOEShapeCone(40f, (tanks ? 50f : 22.5f).Degrees()), _activation));
        }
        ObserveCells();
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            ++NumCasts;
            CurrentBaits.Clear();
            _cells.Clear();
            _participants.Clear();
            _source = null;
            _groupResolved = false;
        }
    }

    private void ObserveCells()
    {
        if (_cells.Count == 4)
            return;
        _cells.Clear();
        foreach (var oid in new[] { OID.CharnelCell, OID.CharnelCell1, OID.CharnelCell2 })
            foreach (var cell in Module.Enemies((uint)oid))
                if (!cell.IsDead && !cell.IsDestroyed)
                    _cells.Add(cell.Position);
    }

    private Angle? Lane(int group)
    {
        if (_source == null || _cells.Count != 4)
            return null;
        var angles = _cells.Select(p => (p - _source.Position).ToAngle().Rad).OrderDescending().ToArray();
        var gaps = new float[4];
        var widest = 0;
        for (var i = 0; i < 4; ++i)
        {
            gaps[i] = angles[i] - angles[(i + 1) % 4] + (i == 3 ? 2f * MathF.PI : 0f);
            if (gaps[i] > gaps[widest])
                widest = i;
        }
        if (gaps[widest] < 104f.Degrees().Rad)
            return null;
        for (var offset = 0; offset < 4; ++offset)
        {
            var i = (widest + offset) % 4;
            if (offset != 0 && gaps[i] < 49f.Degrees().Rad)
                continue;
            if (group-- == 0)
                return new Angle(angles[i] - gaps[i] * 0.5f);
        }
        return null;
    }

    private void RefreshBaits()
    {
        for (var i = CurrentBaits.Count - 1; i >= 0; --i)
        {
            var bait = CurrentBaits[i];
            if (Participant(bait.Target))
                continue;
            var replacement = Raid.WithoutSlot(false, true, true).FirstOrDefault(a => Participant(a) && Group(a) == Group(bait.Target));
            if (replacement == null)
                CurrentBaits.RemoveAt(i);
            else
            {
                bait.Target = replacement;
                CurrentBaits[i] = bait;
            }
        }
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!Enabled || _source == null || !Present(actor))
            return;
        RefreshBaits();
        ObserveCells();
        var mine = CurrentBaits.Any(b => SameGroup(actor, b.Target));
        foreach (var bait in CurrentBaits)
        {
            if (SameGroup(actor, bait.Target))
            {
                var halfAngle = ((AOEShapeCone)bait.Shape).HalfAngle;
                foreach (var other in Raid.WithoutSlot(false, true, true))
                    if (!SameGroup(actor, other) && (other.Position - _source.Position).LengthSq() > 1)
                        hints.AddForbiddenZone(new SDCone(_source.Position, 40f, (other.Position - _source.Position).ToAngle(), halfAngle), _activation);
                foreach (var cell in _cells)
                    hints.AddForbiddenZone(new SDCone(_source.Position, 40f, (cell - _source.Position).ToAngle(), halfAngle), _activation);
            }
            else
                hints.AddForbiddenZone(bait.Shape, bait.Source.Position, bait.Rotation, _activation);
        }
        if (!Participant(actor))
            return;
        foreach (var cell in _cells)
            hints.AddForbiddenZone(new SDCircle(cell, 4f), _activation);
        if (mine && _groupResolved && _config.Assignments == M09SVampFataleConfig.AssignmentStrategy.Game8 && Lane(spread ? Group(actor) : 0) is { } lane)
        {
            hints.AddForbiddenZone(new SDInvertedCone(_source.Position, 40f, lane, 2f.Degrees()), _activation);
            hints.AddForbiddenZone(new SDCircle(_source.Position, 3f), _activation);
        }
    }
}

sealed class LegacyUltrasonicSpreadTank(BossModule module) : UltrasonicBaitsLegacy(module, AID.UltrasonicSpreadTank, true, true);
sealed class LegacyUltrasonicSpreadRest(BossModule module) : UltrasonicBaitsLegacy(module, AID.UltrasonicSpreadRest, true, false);
sealed class LegacyUltrasonicAmp(BossModule module) : UltrasonicBaitsLegacy(module, AID.UltrasonicAmp, false, true);
