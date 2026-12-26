namespace BossMod.Dawntrail.Ultimate.FRU;

// TODO: can target change if boss is provoked mid cast?
sealed class P4AkhMorn(BossModule module) : Components.UniformStackSpread(module, 4f, default, 4)
{
    public int NumCasts;
    private bool _soloOT;
    private readonly FRUConfig _config = Service.Config.Get<FRUConfig>();
    private Actor? _soloSource;

    public void SetSoloOT(bool soloOT)
    {
        _soloOT = soloOT;
        if (!_config.ManaP4Active)
            return;
        // Activation replays in-progress casts before the state configures the solo tank.
        Stacks.Clear();
        Spreads.Clear();
        _soloSource = null;
        foreach (var caster in WorldState.Actors)
            if (caster.CastInfo is { } spell)
                OnCastStarted(caster, spell);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (_config.ManaP4Active && Stacks.Count == 1 && Spreads.Count == 1)
        {
            var solo = Spreads[0].Target == actor;
            var offset = _soloSource != null ? _soloSource.Position - Arena.Center : default;
            if (!solo || offset.LengthSq() > 1f)
                hints.AddForbiddenZone(new SDInvertedCircle(Arena.Center + (solo ? 12f * offset.Normalized() : default), 1f), Stacks[0].Activation);
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);
        if (!_config.UseNAUR || Stacks.Count == 0)
        {
            return;
        }

        var assignment = FRUNaur.Assignment(Module, slot);
        if (assignment == PartyRolesConfig.Assignment.Unassigned)
        {
            return;
        }

        var tank = actor.Role == Role.Tank;
        hints.Add(_config.NAURAkhMornStrategy switch
        {
            FRUConfig.NAURAkhMorn.LightParties => $"NAUR: light party stack {(FRUNaur.IsGroup1(assignment) ? "north" : "south")}",
            FRUConfig.NAURAkhMorn.TanksTogether => tank ? "NAUR: 6-2, stack with the other tank away from the party" : "NAUR: 6-2, party stack center",
            FRUConfig.NAURAkhMorn.TanksSolo => tank ? "NAUR: take your Akh Morn alone, away from the party and the other tank" : "NAUR: party stack center, stay away from both tanks",
            _ => tank ? "NAUR: 7-1, the agreed tank takes Akh Morn alone, the other stacks center with the party (swap after CT)" : "NAUR: 7-1, party stack center"
        }, false);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        base.DrawArenaForeground(pcSlot, pc);
        var assignment = FRUNaur.Assignment(Module, pcSlot);
        if (!_config.UseNAUR || Stacks.Count == 0 || assignment == PartyRolesConfig.Assignment.Unassigned)
        {
            return;
        }

        if (_config.NAURAkhMornStrategy == FRUConfig.NAURAkhMorn.LightParties)
        {
            FRUNaur.DrawSpot(Arena, Arena.Center + new WDir(default, FRUNaur.IsGroup1(assignment) ? -6f : 6f));
        }
        else if (pc.Role != Role.Tank)
        {
            FRUNaur.DrawSpot(Arena, Arena.Center);
        }
    }

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is (uint)AID.AkhMornOracle or (uint)AID.AkhMornUsurper && WorldState.Actors.Find(caster.TargetID) is var target && target != null)
        {
            var activation = Module.CastFinishAt(spell, 0.9d);
            if (!_config.ManaP4Active)
            {
                AddStack(target, activation);
                AssignTankStacks();
            }
            else if ((spell.Action.ID == (uint)AID.AkhMornOracle) == _soloOT)
            {
                _soloSource = caster;
                Spreads.Add(new(target, StackRadius, activation));
            }
            else
                Stacks.Add(new(target, StackRadius, 7, 7, activation));
            if (_config.ManaP4Active && Stacks.Count == 1 && Spreads.Count == 1)
            {
                var soloSlot = Raid.FindSlot(Spreads[0].Target.InstanceID);
                if (soloSlot >= 0)
                    Stacks.Ref(0).ForbiddenPlayers.Set(soloSlot);
            }
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.AkhMornAOEOracle)
        {
            ++NumCasts;
            var stacks = CollectionsMarshal.AsSpan(Stacks);
            for (var i = 0; i < stacks.Length; ++i)
            {
                stacks[i].Activation = WorldState.FutureTime(1.1d);
            }
        }
    }

    private void AssignTankStacks()
    {
        if (!_config.UseNAUR || Stacks.Count != 2)
        {
            return;
        }

        var stacks = CollectionsMarshal.AsSpan(Stacks);
        var singleTank = stacks[0].Target.Role == Role.Tank != (stacks[1].Target.Role == Role.Tank);
        var tankStackSize = _config.NAURAkhMornStrategy switch
        {
            FRUConfig.NAURAkhMorn.TankOut when singleTank => 1,
            FRUConfig.NAURAkhMorn.TanksTogether when singleTank => 2,
            FRUConfig.NAURAkhMorn.TanksSolo => 1,
            _ => 0
        };
        if (tankStackSize == 0)
        {
            return;
        }

        var tanks = Raid.WithSlot(true, true, true).WhereActor(p => p.Role == Role.Tank).Mask();
        for (var i = 0; i < stacks.Length; ++i)
        {
            ref var s = ref stacks[i];
            if (s.Target.Role == Role.Tank)
            {
                s.MinSize = s.MaxSize = tankStackSize;
                s.ForbiddenPlayers = new BitMask(ulong.MaxValue) ^ (tankStackSize == 2 ? tanks : BitMask.Build(Raid.FindSlot(s.Target.InstanceID)));
            }
            else if (tankStackSize == 2)
            {
                s.ForbiddenPlayers = tanks;
            }
        }
    }
}
