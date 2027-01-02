namespace BossMod.Dawntrail.Ultimate.DMU;

sealed class UltimateEmbrace(BossModule module) : Components.CastSharedTankbuster(module, (uint)AID.UltimateEmbrace, 5f);

sealed class Forsaken(BossModule module) : Components.RaidwideCast(module, (uint)AID.Forsaken);

sealed class LightOfJudgmentP2(BossModule module) : Components.RaidwideCast(module, (uint)AID.LightOfJudgmentP2);

sealed class P2Enrage(BossModule module) : Components.RaidwideCast(module, (uint)AID.LightOfJudgmentP2Enrage, "Enrage");

// Used for towers' spawn locations and marking them as SW or SE depending on the spawn point.
sealed class PathOfLight(BossModule module) : Components.GenericTowers(module, (uint)AID.ThePathOfLight)
{
    public int CurrentSW = -1;
    public int CurrentSE = -1;
    public BitMask Soakers;
    private readonly ForsakenShapes.Shape[] soakerShapes = new ForsakenShapes.Shape[PartyState.MaxPartySize];
    public DateTime SpellsAt;
    public const double SpellDelay = 0.65d;

    public override void OnMapEffect(byte index, uint state)
    {
        if (index >= 0x01 && index <= 0x08 && state == 0x00020001u)
        {
            var angle = (180f - (index - 1) * 45f).Degrees();
            var position = Arena.Center + angle.ToDirection() * 8f;
            var activation = WorldState.FutureTime(10.1d);
            // Ignore only an identical still-active map observation in the same world frame.
            // Real next-wave towers can arrive before the previous pair resolves.
            if (Towers.Any(t => t.Position == position && t.Activation == activation))
                return;
            Towers.Add(new(position, 4f, 2, 2, default, activation));
            UpdateCurrentTowers();
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == WatchedAction)
        {
            var count = Towers.Count;
            var towers = CollectionsMarshal.AsSpan(Towers);
            var pos = caster.Position;
            for (var i = 0; i < count; ++i)
            {
                if (towers[i].Position.AlmostEqual(pos, 1f))
                {
                    Towers.RemoveAt(i);
                    break;
                }
            }
            UpdateCurrentTowers();

            SpellsAt = WorldState.FutureTime(SpellDelay);
            var shapes = Module.FindComponent<ForsakenShapes>();
            var targets = CollectionsMarshal.AsSpan(spell.Targets);
            var len = targets.Length;
            for (var i = 0; i < len; ++i)
            {
                var slot = Raid.FindSlot(targets[i].ID);
                if (slot >= 0)
                {
                    Soakers.Set(slot);
                    soakerShapes[slot] = shapes?.shapes[slot] ?? ForsakenShapes.Shape.None;
                }
            }
        }
        else if (spell.Action.ID is (uint)AID.Spelldriver or (uint)AID.Spellscatter or (uint)AID.Spellwave)
        {
            Soakers.Reset();
        }
    }

    public override void Update()
    {
        UpdateCurrentTowers();
        if (Soakers != default && WorldState.CurrentTime > SpellsAt.AddSeconds(0.5d))
        {
            Soakers.Reset();
        }
    }

    public ForsakenShapes.Shape SpellShape(int slot, ForsakenShapes shapes) => Soakers[slot] ? soakerShapes[slot] : shapes.shapes[slot];

    public DateTime SpellActivation(int slot, Actor player)
    {
        if (Soakers[slot])
        {
            return SpellsAt;
        }

        var towers = CollectionsMarshal.AsSpan(Towers);
        var len = towers.Length;
        for (var i = 0; i < len; ++i)
        {
            ref var t = ref towers[i];
            if (player.Position.InCircle(t.Position, 4f))
            {
                return t.Activation.AddSeconds(SpellDelay);
            }
        }
        return default;
    }

    public void UpdateCurrentTowers()
    {
        if (Towers.Count != 2)
        {
            return;
        }

        var towers = CollectionsMarshal.AsSpan(Towers);
        var tower1 = towers[0].Position;
        var tower2 = towers[1].Position;

        var middleOfTowers = new WPos((tower1.X + tower2.X) * 0.5f, (tower1.Z + tower2.Z) * 0.5f);
        var southDirection = (middleOfTowers - Arena.Center).Normalized();

        if ((tower1 - middleOfTowers).Dot(southDirection.OrthoL()) <= (tower2 - middleOfTowers).Dot(southDirection.OrthoL()))
        {
            CurrentSW = 0;
            CurrentSE = 1;
        }
        else
        {
            CurrentSW = 1;
            CurrentSE = 0;
        }
    }
}

// Used for setting up each player's role, such as the shape the player has, the pair the player belongs, if the player is a helper or soaker, etc.
sealed class ForsakenShapes(BossModule module) : BossComponent(module)
{
    private static readonly PartyRolesConfig partyConfig = Service.Config.Get<PartyRolesConfig>();
    private static readonly DMUConfig dmuConfig = Service.Config.Get<DMUConfig>();
    public int currentTowerSet = 1; // We start on odd tower set
    private int pathOfLightCasts;
    private readonly HashSet<(ulong Caster, uint Sequence)> pathOfLightReceipts = [];

    public enum Shape { None, Spread, Cone, Stack }
    public Shape[] shapes = new Shape[8];
    public bool[] isFlexing = new bool[8];
    public enum TowerRole { Unknown, Helper, Taker }

    public BitMask swSoakers;
    public BitMask seSoakers;
    public BitMask supportHelpers;
    public BitMask dpsHelpers;

    // TODO merge these together
    public bool pairsLocked;
    private bool pairsSwapped;

    private readonly int[] previousSide = new int[8];
    private readonly bool[] previousRear = new bool[8];

    public sealed class PairInfo(PartyRolesConfig.Assignment player1, PartyRolesConfig.Assignment player2, bool isSupport)
    {
        public PartyRolesConfig.Assignment player1Assignment = player1;
        public PartyRolesConfig.Assignment player2Assignment = player2;
        public bool isSupport = isSupport;
        public TowerRole role = TowerRole.Unknown;
    }

    public readonly PairInfo[] pairs = [
        new(PartyRolesConfig.Assignment.MT, PartyRolesConfig.Assignment.H1, true),
        new(PartyRolesConfig.Assignment.OT, PartyRolesConfig.Assignment.H2, true),
        new(PartyRolesConfig.Assignment.M1, PartyRolesConfig.Assignment.R1, false),
        new(PartyRolesConfig.Assignment.M2, PartyRolesConfig.Assignment.R2, false),
    ];

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID != (uint)AID.ThePathOfLight)
        {
            return;
        }

        // Only an identified action-effect duplicate is idempotent. Old replays and
        // synthetic fixtures may omit the sequence; never infer identity from the caster alone.
        if (spell.GlobalSequence != 0 && !pathOfLightReceipts.Add((caster.InstanceID, spell.GlobalSequence)))
            return;

        if (++pathOfLightCasts == 1)
        {
            RememberTowerPositions();
        }

        if (pathOfLightCasts < 2)
        {
            return;
        }

        pathOfLightCasts = 0;
        ++currentTowerSet;

        if (currentTowerSet is 4 or 8)
        {
            pairsSwapped = false;
        }
    }

    public override void OnEventIcon(Actor actor, uint iconID, ulong targetID)
    {
        var shape = iconID switch
        {
            (uint)IconID.TowerSpreadIcon => Shape.Spread,
            (uint)IconID.TowerConeIcon => Shape.Cone,
            (uint)IconID.TowerStackIcon => Shape.Stack,
            _ => default
        };

        if (shape != default)
        {
            var slot = Raid.FindSlot(actor.InstanceID);
            if (slot >= 0)
            {
                shapes[slot] = shape;
            }
        }
    }

    public override void Update()
    {
        swSoakers = default;
        seSoakers = default;
        supportHelpers = default;
        dpsHelpers = default;
        Array.Clear(isFlexing);

        var slots = partyConfig.SlotsPerAssignment(Raid);
        if (slots.Length == 0)
        {
            return;
        }

        SetupPairs(slots);

        var southAdjust = dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.South_Adjust;
        var useKroxyForSouthAdjust = southAdjust && (currentTowerSet is 1 or 4 || !HasPreviousSides(slots));

        if ((currentTowerSet == 4 || currentTowerSet == 8) && !pairsSwapped)
        {
            foreach (var pair in pairs)
            {
                pair.role = pair.role switch
                {
                    TowerRole.Helper => TowerRole.Taker,
                    TowerRole.Taker => TowerRole.Helper,
                    _ => pair.role
                };
            }

            pairsSwapped = true;
        }

        if (dmuConfig.YarnPirenStrategy)
        {
            UpdatePirenAssignments(slots);
            return;
        }

        foreach (var pair in pairs)
        {
            var slotPlayer1 = slots[(int)pair.player1Assignment];
            var slotPlayer2 = slots[(int)pair.player2Assignment];
            var shapeA = shapes[slotPlayer1];
            var shapeB = shapes[slotPlayer2];

            if (pair.role == TowerRole.Helper)
            {
                if (pair.isSupport)
                {
                    supportHelpers.Set(slotPlayer1);
                    supportHelpers.Set(slotPlayer2);
                }
                else
                {
                    dpsHelpers.Set(slotPlayer1);
                    dpsHelpers.Set(slotPlayer2);
                }
            }

            if (pair.role == TowerRole.Taker && dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                // First set of towers (tower set odd)
                if ((currentTowerSet & 1) != 0)
                {
                    // Case: for the first set of towers no adjustment is needed between the Melee & Tank
                    if (currentTowerSet == 1)
                    {
                        if (shapeA == Shape.Cone || shapeB == Shape.Cone)
                        {
                            swSoakers.Set(slotPlayer1);
                            swSoakers.Set(slotPlayer2);
                        }

                        if (shapeA == Shape.Spread || shapeB == Shape.Spread)
                        {
                            seSoakers.Set(slotPlayer1);
                            seSoakers.Set(slotPlayer2);
                        }
                    }

                    // Case: every odd tower beyond the first set, the Melee & Tank may need to adjust base on pair shapes
                    if (currentTowerSet > 1)
                    {
                        // Cones and spreads are forced, where cone is always SW and spread is always SE
                        if (shapeA == Shape.Cone)
                        {
                            swSoakers.Set(slotPlayer1);
                        }

                        if (shapeB == Shape.Cone)
                        {
                            swSoakers.Set(slotPlayer2);
                        }

                        if (shapeA == Shape.Spread)
                        {
                            seSoakers.Set(slotPlayer1);
                        }

                        if (shapeB == Shape.Spread)
                        {
                            seSoakers.Set(slotPlayer2);
                        }

                        // If the pairs has the same shape, an adjustment is needed
                        if (shapeA == shapeB)
                        {
                            isFlexing[slotPlayer1] = true;
                            // If supports are the same shape, MT/OT has to go to the SE tower
                            if (pair.isSupport)
                            {
                                seSoakers.Set(slotPlayer1);
                                swSoakers.Set(slotPlayer2);
                            }

                            // If dps are the same shape, M1/M2 goes to the SW tower
                            if (!pair.isSupport)
                            {
                                swSoakers.Set(slotPlayer1);
                                seSoakers.Set(slotPlayer2);
                            }
                        }
                        else
                        { // Otherwise people just go to their default side
                            if (pair.isSupport)
                            {
                                if (shapeA == Shape.Stack)
                                {
                                    swSoakers.Set(slotPlayer1);
                                }

                                if (shapeB == Shape.Stack)
                                {
                                    swSoakers.Set(slotPlayer2);
                                }
                            }

                            if (!pair.isSupport)
                            {
                                if (shapeA == Shape.Stack)
                                {
                                    seSoakers.Set(slotPlayer1);
                                }

                                if (shapeB == Shape.Stack)
                                {
                                    seSoakers.Set(slotPlayer2);
                                }
                            }
                        }
                    }
                }

                // Second set of towers (tower set even)
                if ((currentTowerSet & 1) == 0)
                {
                    if (pair.isSupport)
                    {
                        // They have different shapes - both go to the same tower which is west tower
                        if (shapeA != shapeB)
                        {
                            swSoakers.Set(slotPlayer1);
                            swSoakers.Set(slotPlayer2);
                        }
                        else
                        { // healer goes to SW tower, tank goes to SE tower - player2 is healer, player1 is tank
                            swSoakers.Set(slotPlayer2);
                            seSoakers.Set(slotPlayer1);
                        }
                    }

                    if (!pair.isSupport)
                    {
                        if (shapeA != shapeB)
                        {
                            // They have different shapes - both go to the same tower which is east tower
                            seSoakers.Set(slotPlayer1);
                            seSoakers.Set(slotPlayer2);
                        }
                        else
                        {
                            // range goes to SE tower, melee goes to SE tower - player2 is range, player1 is melee
                            seSoakers.Set(slotPlayer2);
                            swSoakers.Set(slotPlayer1);
                        }
                    }
                }
            }

            if (pair.role == TowerRole.Taker && (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.LPDU || useKroxyForSouthAdjust))
            {
                // First set of towers (tower set odd)
                if ((currentTowerSet & 1) != 0)
                {
                    // Cones and spreads are forced, where cone is always SW and spread is always SE
                    if (shapeA == Shape.Cone)
                    {
                        swSoakers.Set(slotPlayer1);
                    }

                    if (shapeB == Shape.Cone)
                    {
                        swSoakers.Set(slotPlayer2);
                    }

                    if (shapeA == Shape.Spread)
                    {
                        seSoakers.Set(slotPlayer1);
                    }

                    if (shapeB == Shape.Spread)
                    {
                        seSoakers.Set(slotPlayer2);
                    }

                    // If the pairs have the same shape, an adjustment is needed
                    if (shapeA == shapeB)
                    {
                        isFlexing[slotPlayer1] = true;
                        // If supports are the same shape, MT/OT has to go to the SE tower
                        if (pair.isSupport)
                        {
                            seSoakers.Set(slotPlayer1);
                            swSoakers.Set(slotPlayer2);
                        }

                        // If dps are the same shape, M1/M2 goes to the SW tower
                        if (!pair.isSupport)
                        {
                            swSoakers.Set(slotPlayer1);
                            seSoakers.Set(slotPlayer2);
                        }
                    }
                    else
                    {
                        if (pair.isSupport)
                        {
                            if (shapeA == Shape.Stack)
                            {
                                swSoakers.Set(slotPlayer1);
                            }

                            if (shapeB == Shape.Stack)
                            {
                                swSoakers.Set(slotPlayer2);
                            }
                        }

                        if (!pair.isSupport)
                        {
                            if (shapeA == Shape.Stack)
                            {
                                seSoakers.Set(slotPlayer1);
                            }

                            if (shapeB == Shape.Stack)
                            {
                                seSoakers.Set(slotPlayer2);
                            }
                        }
                    }
                }

                // Second set of towers (tower set even)
                if ((currentTowerSet & 1) == 0)
                {
                    if (pair.isSupport)
                    {
                        // They have different shapes - both go to the same tower which is west tower
                        if (shapeA != shapeB)
                        {
                            swSoakers.Set(slotPlayer1);
                            swSoakers.Set(slotPlayer2);
                        }
                        else
                        { // healer goes to SW tower, tank goes to SE tower - player2 is healer, player1 is tank
                            isFlexing[slotPlayer1] = true;
                            swSoakers.Set(slotPlayer2);
                            seSoakers.Set(slotPlayer1);
                        }
                    }

                    if (!pair.isSupport)
                    {
                        if (shapeA != shapeB)
                        {
                            // They have different shapes - both go to the same tower which is east tower
                            seSoakers.Set(slotPlayer1);
                            seSoakers.Set(slotPlayer2);
                        }
                        else
                        {
                            // range goes to SE tower, melee goes to SW tower - player2 is range, player1 is melee
                            isFlexing[slotPlayer1] = true;
                            seSoakers.Set(slotPlayer2);
                            swSoakers.Set(slotPlayer1);
                        }
                    }
                }
            }
        }

        if (southAdjust && !useKroxyForSouthAdjust)
        {
            ApplySouthAdjust(slots);
        }
    }

    private bool HasPreviousSides(int[] slots)
    {
        foreach (var pair in pairs)
        {
            if (pair.role == TowerRole.Taker && (previousSide[slots[(int)pair.player1Assignment]] == 0 || previousSide[slots[(int)pair.player2Assignment]] == 0))
            {
                return false;
            }
        }
        return true;
    }

    private void ApplySouthAdjust(int[] slots)
    {
        Span<int> takers = stackalloc int[4];
        var count = 0;
        foreach (var pair in pairs)
        {
            if (pair.role == TowerRole.Taker && count <= 2)
            {
                takers[count++] = slots[(int)pair.player1Assignment];
                takers[count++] = slots[(int)pair.player2Assignment];
            }
        }

        var oddSet = (currentTowerSet & 1) != 0;
        for (var i = 0; i < count; ++i)
        {
            var slot = takers[i];
            var shape = shapes[slot];
            var side = previousSide[slot];
            var buddy = -1;
            for (var j = 0; j < count; ++j)
            {
                if (j != i && previousSide[takers[j]] == side)
                {
                    buddy = takers[j];
                }
            }

            var duplicate = buddy >= 0 && shapes[buddy] == shape;
            if (oddSet && shape == Shape.Cone)
            {
                side = 1;
            }
            else if (oddSet && shape == Shape.Spread)
            {
                side = 2;
            }
            else if (duplicate && previousRear[slot])
            {
                side = 3 - side;
                isFlexing[slot] = true;
            }

            if (side == 1)
            {
                swSoakers.Set(slot);
            }
            else
            {
                seSoakers.Set(slot);
            }
        }
    }

    private void RememberTowerPositions()
    {
        var oddSet = (currentTowerSet & 1) != 0;
        for (var slot = 0; slot < previousSide.Length; ++slot)
        {
            if (!swSoakers[slot] && !seSoakers[slot])
            {
                continue;
            }

            previousSide[slot] = swSoakers[slot] ? 1 : 2;
            previousRear[slot] = oddSet ? shapes[slot] != Shape.Stack : shapes[slot] == Shape.Spread;
        }
    }

    private void UpdatePirenAssignments(int[] slots)
    {
        if (!pairsLocked)
            return;
        for (var i = 0; i < shapes.Length; ++i)
        {
            if (shapes[i] == Shape.None)
                return;
        }

        BitMask takers = default;
        foreach (var pair in pairs)
        {
            var members = new BitMask((1ul << slots[(int)pair.player1Assignment]) | (1ul << slots[(int)pair.player2Assignment]));
            if (pair.role == TowerRole.Taker)
                takers |= members;
            else if (pair.isSupport)
                supportHelpers |= members;
            else
                dpsHelpers |= members;
        }

        if (currentTowerSet == 8)
        {
            // Yarn/Piren uses the actual bind/stop numbers here, not a newly inferred role priority.
            ulong[] left = [WorldState.Waymarks[Sign.Bind1], WorldState.Waymarks[Sign.Ignore1]];
            ulong[] right = [WorldState.Waymarks[Sign.Bind2], WorldState.Waymarks[Sign.Ignore2]];
            if (left[0] == 0 || left[1] == 0 || right[0] == 0 || right[1] == 0
                || left[0] == left[1] || right[0] == right[1]
                || left[0] == right[0] || left[0] == right[1]
                || left[1] == right[0] || left[1] == right[1])
                return;
            BitMask leftSoakers = default, rightSoakers = default;
            for (var i = 0; i < left.Length; ++i)
            {
                var slot = Raid.FindSlot(left[i]);
                // Bind = cone, Ignore (stop) = spread. Swapped marker kinds are invalid even if the pair has one of each.
                if (slot < 0 || !takers[slot] || shapes[slot] != (i == 0 ? Shape.Cone : Shape.Spread))
                    return;
                leftSoakers.Set(slot);
            }
            for (var i = 0; i < right.Length; ++i)
            {
                var slot = Raid.FindSlot(right[i]);
                if (slot < 0 || !takers[slot] || shapes[slot] != (i == 0 ? Shape.Cone : Shape.Spread))
                    return;
                rightSoakers.Set(slot);
            }
            // Each tower takes one cone and one spread; marks that pair two of a kind are a mistake, so show no spots.
            if (!OneConeOneSpread(leftSoakers) || !OneConeOneSpread(rightSoakers))
                return;
            swSoakers = leftSoakers;
            seSoakers = rightSoakers;
            return;
        }

        if (dmuConfig.YarnPirenSouthAdjust)
        {
            UpdatePirenSouthAdjustAssignments(slots, takers);
            return;
        }

        var priority = new[] { PartyRolesConfig.Assignment.H1, PartyRolesConfig.Assignment.H2,
            PartyRolesConfig.Assignment.MT, PartyRolesConfig.Assignment.OT, PartyRolesConfig.Assignment.M1,
            PartyRolesConfig.Assignment.M2, PartyRolesConfig.Assignment.R1, PartyRolesConfig.Assignment.R2 };
        if ((currentTowerSet & 1) != 0)
        {
            foreach (var slot in takers.SetBits())
            {
                if (shapes[slot] == Shape.Cone)
                    swSoakers.Set(slot);
                else if (shapes[slot] == Shape.Spread)
                    seSoakers.Set(slot);
            }
            foreach (var assignment in priority)
            {
                var slot = slots[(int)assignment];
                if (takers[slot] && shapes[slot] == Shape.Stack)
                {
                    if (swSoakers.NumSetBits() < 2)
                        swSoakers.Set(slot);
                    else
                        seSoakers.Set(slot);
                }
            }
        }
        else
        {
            var coneLeft = false;
            var spreadLeft = false;
            foreach (var assignment in priority)
            {
                var slot = slots[(int)assignment];
                if (!takers[slot])
                    continue;
                if (shapes[slot] == Shape.Cone)
                {
                    if (!coneLeft)
                    {
                        swSoakers.Set(slot);
                        coneLeft = true;
                    }
                    else
                        seSoakers.Set(slot);
                }
                else if (shapes[slot] == Shape.Spread)
                {
                    if (!spreadLeft)
                    {
                        swSoakers.Set(slot);
                        spreadLeft = true;
                    }
                    else
                        seSoakers.Set(slot);
                }
            }
        }
        if (swSoakers.NumSetBits() != 2 || seSoakers.NumSetBits() != 2)
            swSoakers = seSoakers = default;
    }

    private bool OneConeOneSpread(BitMask soakers)
    {
        var cones = 0;
        var spreads = 0;
        foreach (var slot in soakers.SetBits())
        {
            if (shapes[slot] == Shape.Cone)
                ++cones;
            else if (shapes[slot] == Shape.Spread)
                ++spreads;
        }
        return cones == 1 && spreads == 1;
    }

    // Yan Flash Pilen South-Adjust (ぴれん南調整): isolated from NA South_Adjust and priority YarnPirenStrategy.
    // Fixed pairs (MT/H1, ST/H2, D1/D3, D2/D4), 1238/4567 schedule, Set 1 TH/DPS, Set 4 H/M left vs T/R right,
    // subsequent-set southern-collision swap (previousRear == true moves).
    private void UpdatePirenSouthAdjustAssignments(int[] slots, BitMask takers)
    {
        if ((currentTowerSet & 1) != 0)
        {
            int stack1 = -1, stack2 = -1;
            foreach (var slot in takers.SetBits())
            {
                if (shapes[slot] == Shape.Cone)
                    swSoakers.Set(slot);
                else if (shapes[slot] == Shape.Spread)
                    seSoakers.Set(slot);
                else if (shapes[slot] == Shape.Stack)
                {
                    if (stack1 < 0)
                        stack1 = slot;
                    else
                        stack2 = slot;
                }
            }
            if (stack1 < 0 || stack2 < 0)
            {
                swSoakers = seSoakers = default;
                return;
            }
            if (currentTowerSet == 1 || previousSide[stack1] == 0 || previousSide[stack2] == 0)
            {
                var isSup1 = Raid[stack1]?.Class.IsSupport() == true;
                var isSup2 = Raid[stack2]?.Class.IsSupport() == true;
                if (isSup1 == isSup2)
                {
                    swSoakers = seSoakers = default;
                    return;
                }
                swSoakers.Set(isSup1 ? stack1 : stack2);
                seSoakers.Set(isSup1 ? stack2 : stack1);
            }
            else
            {
                var side1 = previousSide[stack1];
                var side2 = previousSide[stack2];
                if (side1 == side2)
                {
                    if (previousRear[stack1])
                        side1 = side1 == 1 ? 2 : 1;
                    else
                        side2 = side2 == 1 ? 2 : 1;
                }
                (side1 == 1 ? ref swSoakers : ref seSoakers).Set(stack1);
                (side2 == 1 ? ref swSoakers : ref seSoakers).Set(stack2);
            }
        }
        else
        {
            var allHavePrev = true;
            foreach (var slot in takers.SetBits())
            {
                if (previousSide[slot] == 0)
                {
                    allHavePrev = false;
                    break;
                }
            }
            if (currentTowerSet == 4 || !allHavePrev)
            {
                var hmLeft = new[] { PartyRolesConfig.Assignment.H1, PartyRolesConfig.Assignment.H2,
                    PartyRolesConfig.Assignment.M1, PartyRolesConfig.Assignment.M2 };
                foreach (var slot in takers.SetBits())
                {
                    var isHM = false;
                    for (var i = 0; i < hmLeft.Length; ++i)
                    {
                        if (slots[(int)hmLeft[i]] == slot)
                        {
                            isHM = true;
                            break;
                        }
                    }
                    if (isHM)
                        swSoakers.Set(slot);
                    else
                        seSoakers.Set(slot);
                }
            }
            else
            {
                var swList = new List<int>(2);
                var seList = new List<int>(2);
                foreach (var slot in takers.SetBits())
                {
                    if (previousSide[slot] == 1)
                        swList.Add(slot);
                    else
                        seList.Add(slot);
                }
                int swapFromSW = -1, swapFromSE = -1;
                if (swList.Count == 2 && shapes[swList[0]] == shapes[swList[1]])
                    swapFromSW = previousRear[swList[0]] ? swList[0] : swList[1];
                if (seList.Count == 2 && shapes[seList[0]] == shapes[seList[1]])
                    swapFromSE = previousRear[seList[0]] ? seList[0] : seList[1];
                if (swapFromSW >= 0)
                {
                    swList.Remove(swapFromSW);
                    seList.Add(swapFromSW);
                }
                if (swapFromSE >= 0)
                {
                    seList.Remove(swapFromSE);
                    swList.Add(swapFromSE);
                }
                foreach (var s in swList)
                    swSoakers.Set(s);
                foreach (var s in seList)
                    seSoakers.Set(s);
            }
        }
        if (swSoakers.NumSetBits() != 2 || seSoakers.NumSetBits() != 2)
            swSoakers = seSoakers = default;
    }

    public override void AddGlobalHints(Actor actor, GlobalHints hints)
    {
        if (dmuConfig.YarnPirenStrategy && currentTowerSet == 8 && (swSoakers.None() || seSoakers.None()))
            hints.Add("Piren tower 8: Bind 1/2 on cones, Ignore 1/2 on spreads (1 left, 2 right); awaiting four valid marks");
    }

    public void DrawPirenSafeSpot(int slot, WPos leftTower, WPos rightTower, Action<WPos, float, uint, float> add, uint color)
    {
        var south = ((leftTower + (rightTower - leftTower) * 0.5f) - Arena.Center).Normalized();
        var right = (rightTower - leftTower).Normalized();
        const float a = 5.656854f;
        var assignment = partyConfig[Raid.Members[slot].ContentId];
        var odd = (currentTowerSet & 1) != 0;
        WDir? offset = null;
        // Yarn's Piren diagrams: tower bottoms, inner stack edge, and north melee clone baits.
        // Towers are 4y: keep the outer soakers at least 0.5y inside (same points as the Splatoon JP preset).
        if (swSoakers[slot])
            offset = shapes[slot] switch
            {
                Shape.Cone => right * -a + south * (odd ? a + 3 : 2.4f),
                Shape.Spread when !odd => right * -a + south * (a + 3.5f),
                Shape.Stack when odd => right * -a + south * (a - 1),
                _ => null
            };
        else if (seSoakers[slot])
            offset = shapes[slot] switch
            {
                Shape.Cone when !odd => right * a + south * 2.4f,
                Shape.Spread => right * a + south * (a + 3.5f),
                Shape.Stack when odd => right * 4.2f + south * 2.8f,
                _ => null
            };
        else if (supportHelpers[slot])
            offset = assignment is PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2
                ? (odd ? right * -a + south * (a + 5.1f) : right * (-a - 4.5f) + south * a)
                : (odd ? right * -2.5f + south * 2.8f : right * -4.2f - south * 4.2f);
        else if (dpsHelpers[slot])
            offset = odd ? right * 2.4f + south * 2.8f
                : assignment is PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2
                    ? right * 4.2f - south * 4.2f : right * (a + 4.5f) + south * a;
        if (offset is WDir position)
            add(Arena.Center + position, 0.2f, color, 1f);
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (dmuConfig.YarnPirenStrategy || dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.ForsakenNone || !pairsLocked || currentTowerSet > 8)
        {
            return;
        }

        var swapPrefix = currentTowerSet is 4 or 8 ? "SWAP! " : "";
        if (swSoakers[slot] || seSoakers[slot])
        {
            var side = swSoakers[slot] ? "SW" : "SE";
            var flexSuffix = isFlexing[slot] ? " [FLEX]" : "";
            hints.Add($"{swapPrefix}Tower {currentTowerSet}/8: TAKER ({side}, {shapes[slot]}){flexSuffix}", false);
            return;
        }

        if (supportHelpers[slot] || dpsHelpers[slot])
        {
            var assignment = partyConfig[Raid.Members[slot].ContentId];
            string job;
            if ((currentTowerSet & 1) != 0)
            {
                job = supportHelpers[slot]
                    ? (assignment is PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2 ? "Bait SW Cone" : "Help SW Stack")
                    : "Help SE Stack";
            }
            else
            {
                job = assignment switch
                {
                    PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.OT => "Bait Left Clone",
                    PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2 => "Bait Right Clone",
                    PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2 => "Bait Left Cone",
                    _ => "Bait Right Cone",
                };
            }

            hints.Add($"{swapPrefix}Tower {currentTowerSet}/8: HELPER ({job})", false);
        }
    }

    private void SetupPairs(int[] slots)
    {
        if (pairsLocked)
        {
            return;
        }

        pairsLocked = true;

        foreach (var pair in pairs)
        {
            if (pair.role != TowerRole.Unknown)
            {
                continue;
            }

            var shapeA = shapes[slots[(int)pair.player1Assignment]];
            var shapeB = shapes[slots[(int)pair.player2Assignment]];

            if (shapeA == Shape.None || shapeB == Shape.None)
            {
                pairsLocked = false;
                continue;
            }

            pair.role = shapeA == shapeB ? TowerRole.Helper : TowerRole.Taker;
        }

        foreach (var pair in pairs)
        {
            if (pair.role == TowerRole.Unknown)
            {
                pairsLocked = false;
                break;
            }
        }
    }
}

sealed class ForsakenBaitsSpreadStacks(BossModule module) : Components.UniformStackSpread(module, 5f, 5f, 3, 3)
{
    private readonly ForsakenShapes? shapes = module.FindComponent<ForsakenShapes>();
    private readonly PathOfLight? towers = module.FindComponent<PathOfLight>();

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        if (!Service.Config.Get<DMUConfig>().YarnPirenStrategy)
        {
            base.AddAIHints(slot, actor, assignment, hints);
            return;
        }
        // Piren deliberately uses the full 5y stack radius; generic half-radius buddy chasing breaks that layout.
        foreach (var spread in Spreads)
        {
            if (spread.Target != actor)
                hints.AddForbiddenZone(new SDCircle(spread.Target.Position, spread.Radius), spread.Activation);
            else
                foreach (var other in Raid.WithoutSlot().Exclude(actor))
                    hints.AddForbiddenZone(new SDCircle(other.Position, spread.Radius), spread.Activation);
        }
        foreach (var stack in Stacks)
            if (stack.Target != actor && Stacks.Any(other => other.Target == actor))
                hints.AddForbiddenZone(new SDCircle(stack.Target.Position, stack.Radius), stack.Activation);
        if (Spreads.Count > 0)
        {
            BitMask affected = default;
            foreach (var spread in Spreads)
                affected.Set(Raid.FindSlot(spread.Target.InstanceID));
            hints.AddPredictedDamage(affected, Spreads.Min(spread => spread.Activation), AIHints.PredictedDamageType.Raidwide);
        }
        if (Stacks.Count > 0)
        {
            BitMask affected = default;
            foreach (var (index, _) in Raid.WithSlot())
                affected.Set(index);
            hints.AddPredictedDamage(affected, Stacks.Min(stack => stack.Activation), AIHints.PredictedDamageType.Shared);
        }
    }

    public override void Update()
    {
        if (towers == null || shapes == null)
        {
            return;
        }

        Stacks.Clear();
        Spreads.Clear();

        foreach (var (i, player) in Raid.WithSlot(true, true, true))
        {
            var activation = towers.SpellActivation(i, player);
            if (activation != default)
            {
                var shape = towers.SpellShape(i, shapes);
                if (shape == ForsakenShapes.Shape.Stack)
                {
                    AddStack(player, activation);
                }
                else if (shape == ForsakenShapes.Shape.Spread)
                {
                    AddSpread(player, activation);
                }
            }
        }
    }
}

sealed class ForsakenBaitsCone(BossModule module) : Components.GenericBaitAway(module, (uint)AID.Spellwave, damageType: AIHints.PredictedDamageType.Raidwide)
{
    private readonly ForsakenShapes? shapes = module.FindComponent<ForsakenShapes>();
    private readonly PathOfLight? towers = module.FindComponent<PathOfLight>();
    private readonly AOEShapeCone cone = new(40f, 45f.Degrees());

    public override void Update()
    {
        if (towers == null || shapes == null)
        {
            return;
        }

        CurrentBaits.Clear();

        foreach (var (i, player) in Raid.WithSlot(true, true, true))
        {
            var activation = towers.SpellActivation(i, player);
            if (activation != default)
            {
                if (towers.SpellShape(i, shapes) == ForsakenShapes.Shape.Cone)
                {
                    Actor? closestPlayer = null;
                    var bestDistSq = float.MaxValue;
                    var party = Raid.WithoutSlot(false, true, true);
                    for (var j = 0; j < party.Length; ++j)
                    {
                        var p = party[j];
                        if (p == player)
                        {
                            continue;
                        }

                        var distSq = (p.Position - player.Position).LengthSq();
                        if (distSq < bestDistSq)
                        {
                            bestDistSq = distSq;
                            closestPlayer = p;
                        }
                    }
                    if (closestPlayer != null)
                    {
                        CurrentBaits.Add(new(player, closestPlayer, cone, activation));
                    }
                }
            }
        }
    }
}

sealed class ForsakenBaitsBossClones(DMU module) : Components.UniformStackSpread(module, 5f, 5f)
{
    private readonly List<Actor> clones = []; // Also includes the boss since he will cast the same spell
    private readonly List<Actor> baiters = []; // List of players currently baiting - prevents dupes
    private readonly List<Actor> _clones = module.Enemies((uint)OID.P2KefkaHelpers);
    private readonly Actor bossP2 = module.BossP2()!;
    private int NumCasts = 0;
    private DateTime activation;

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID is ((uint)AID.FuturesEndCast) or ((uint)AID.PastsEndCast))
        {
            var count = _clones.Count;
            for (var i = 0; i < count; ++i)
            {
                clones.Add(_clones[i]);
            }
            clones.Add(bossP2);
            activation = Module.CastFinishAt(spell, 0.25d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID is ((uint)AID.PastsEndSpread) or ((uint)AID.PastsEndSpread1) or ((uint)AID.FuturesEndSpread) or ((uint)AID.FuturesEndSpread1))
        {
            ++NumCasts;

            if (NumCasts == 4)
            {
                clones.Clear();
                NumCasts = 0;
            }
        }
    }

    public override void Update()
    {
        Spreads.Clear();
        baiters.Clear();

        if (clones.Count == 0)
        {
            return;
        }

        foreach (var clone in clones)
        {
            Actor? baiter = null;
            var bestDistSq = float.MaxValue;
            var party = Raid.WithoutSlot();
            for (var i = 0; i < party.Length; ++i)
            {
                var p = party[i];
                if (baiters.Contains(p))
                {
                    continue;
                }

                var d = (p.Position - clone.Position).LengthSq();
                if (d < bestDistSq)
                {
                    bestDistSq = d;
                    baiter = p;
                }
            }
            if (baiter == null)
            {
                continue;
            }

            baiters.Add(baiter);
            AddSpread(baiter, activation);
        }
    }
}

// Used for odd tower sets in figuring out what each player is responsible for
sealed class ForsakenSolverSet1(BossModule module) : BossComponent(module)
{
    private readonly ForsakenShapes? shapes = module.FindComponent<ForsakenShapes>();
    private readonly PathOfLight? towers = module.FindComponent<PathOfLight>();
    private readonly PartyRolesConfig partyConfig = Service.Config.Get<PartyRolesConfig>();
    private readonly DMUConfig dmuConfig = Service.Config.Get<DMUConfig>();
    public uint colourCircle = Colors.Safe;

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        DrawSafeSpots(pcSlot, pc, HoldWhileCleaved(pcSlot, pc, Arena.ZoneCircleOutline));
    }

    // A spot inside an All Things Ending cleave that has not gone off yet is not safe to stand on. When a short step
    // takes it clear without leaving its tower (or stepping into one), move it there; otherwise show it as not yet.
    private Action<WPos, float, uint, float> HoldWhileCleaved(int slot, Actor actor, Action<WPos, float, uint, float> add) => (position, radius, color, thickness) =>
    {
        if (color == Colors.Safe && Module.FindComponent<AllThingsEndingCasts>() is { } cleaves)
        {
            const float clearance = 0.5f;
            var aoes = cleaves.ActiveAOEs(slot, actor);
            var moved = position;
            var covered = false;
            foreach (ref readonly var aoe in aoes)
            {
                covered |= aoe.Check(position);
                // the cleave is a half-plane in front of its caster
                var forward = aoe.Rotation.ToDirection();
                var depth = (moved - aoe.Origin).Dot(forward);
                if (depth > -clearance)
                    moved -= forward * (depth + clearance);
            }
            // Keep the existing bounded correction; do not invent a new destination when it fails.
            // In Piren, even an outside center can have almost no room to move, and a later cone's
            // correction can reduce clearance from an earlier one.
            if (CanStepTo(position, moved, aoes)
                && (!dmuConfig.YarnPirenStrategy || HasCleavedSpotClearance(moved, aoes, clearance)))
                position = moved;
            else if (covered || (dmuConfig.YarnPirenStrategy && !HasCleavedSpotClearance(position, aoes, clearance)))
                color = Colors.AOE;
        }
        add(position, radius, color, thickness);
    };

    private static bool HasCleavedSpotClearance(WPos position, ReadOnlySpan<Components.GenericAOEs.AOEInstance> aoes, float clearance)
    {
        // All Things Ending casts are 180-degree sectors across the entire arena.
        // Preserve the original 0.5y clearance target, allowing only float rounding error.
        foreach (ref readonly var aoe in aoes)
        {
            var depth = (position - aoe.Origin).Dot(aoe.Rotation.ToDirection());
            if (!float.IsFinite(depth) || depth > -clearance + 0.001f)
                return false;
        }
        return true;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (!dmuConfig.YarnPirenStrategy || colourCircle != Colors.Safe)
            return;
        bool held = false;
        DrawSafeSpots(slot, actor, HoldWhileCleaved(slot, actor, (_, _, color, _) => held |= color != Colors.Safe));
        if (held)
            hints.Add("Assigned spot has insufficient clone cleave clearance; verify your footing and keep your tower responsibility.");
    }

    private bool CanStepTo(WPos from, WPos to, ReadOnlySpan<Components.GenericAOEs.AOEInstance> aoes)
    {
        if ((to - from).Length() > 1.6f)
            return false;
        foreach (ref readonly var aoe in aoes)
            if (aoe.Check(to))
                return false;
        if (towers != null)
        {
            foreach (var tower in towers.Towers)
            {
                var before = (from - tower.Position).Length();
                var after = (to - tower.Position).Length();
                const float radius = 4f;
                if (before <= radius ? after > Math.Max(radius - 0.3f, before) : after < Math.Min(radius + 0.3f, before))
                    return false;
            }
        }
        return true;
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (assignment == PartyRolesConfig.Assignment.Unassigned || colourCircle != Colors.Safe)
            return;
        List<ShapeDistance> safeSpots = [];
        DrawSafeSpots(slot, actor, HoldWhileCleaved(slot, actor, (position, radius, color, _) =>
        {
            if (color == Colors.Safe)
                safeSpots.Add(new SDCircle(position, radius));
        }));
        if (safeSpots.Count > 0)
            hints.AddForbiddenZone(new SDInvertedUnion([.. safeSpots]), default);
    }

    private void DrawSafeSpots(int pcSlot, Actor pc, Action<WPos, float, uint, float> add)
    {
        if ((!dmuConfig.YarnPirenStrategy && dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.ForsakenNone) || shapes == null || towers == null)
        {
            return;
        }

        if (towers.Towers.Count != 2 || shapes.swSoakers.None() || shapes.seSoakers.None())
        {
            return;
        }

        if ((shapes.currentTowerSet & 1) == 0)
        {
            return;
        }
        var towersSpan = CollectionsMarshal.AsSpan(towers.Towers);
        ref var towerSW = ref towersSpan[towers.CurrentSW];
        ref var towerSE = ref towersSpan[towers.CurrentSE];
        if (dmuConfig.YarnPirenStrategy)
        {
            shapes.DrawPirenSafeSpot(pcSlot, towerSW.Position, towerSE.Position, add, colourCircle);
            return;
        }
        var posSW = towerSW.Position;
        var posSE = towerSE.Position;
        var midpoint = new WPos((posSW.X + posSE.X) * 0.5f, (posSW.Z + posSE.Z) * 0.5f);
        var newSouth = (midpoint - Arena.Center).Normalized();

        var towardSW = (posSW - midpoint).Normalized();
        var towardSE = (posSE - midpoint).Normalized();
        var center = Arena.Center;

        if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.LPDU)
        {
            if (LpduOddSpot(pcSlot, posSW, posSE, midpoint, towardSE) is WPos lpduSpot)
            {
                add(lpduSpot, 1.0f, colourCircle, 2.0f);
            }
            return;
        }

        // Case: SW players with different debuffs
        if (shapes.swSoakers[pcSlot])
        {
            var shape = shapes.shapes[pcSlot];

            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (shape == ForsakenShapes.Shape.Stack)
                {
                    add(posSW + -towardSW * 0.5f + -newSouth * 1.0f, 1.0f, colourCircle, 2.0f);
                }
                else if (shape == ForsakenShapes.Shape.Cone)
                {
                    add(posSW + newSouth * 3.0f, 1.0f, colourCircle, 2.0f);
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var toCenter = (center - posSW).Normalized();
                if (shape == ForsakenShapes.Shape.Stack)
                {
                    add(posSW + toCenter + 0.5f * toCenter.OrthoL(), 1.0f, colourCircle, 2.0f);
                }
                else if (shape == ForsakenShapes.Shape.Cone)
                {
                    add(posSW - 2.5f * toCenter, 1.0f, colourCircle, 2.0f);
                }
            }
        }

        // Case: SW players with same debuffs
        else if (shapes.supportHelpers[pcSlot])
        {
            var assignment = partyConfig[Raid.Members[pcSlot].ContentId];

            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (assignment is PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2)
                {
                    add(posSW + newSouth * 4.5f, 1.0f, colourCircle, 2.0f);
                }
                else if (assignment is PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.OT)
                {
                    add(posSW - towardSW * 3.0f - newSouth * 4.0f, 1.0f, colourCircle, 2.0f);
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var toCenter = (center - posSW).Normalized();
                if (assignment is PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2)
                {
                    add(posSW - 4.5f * toCenter, 1.0f, colourCircle, 2.0f);
                }
                else if (assignment is PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.OT)
                {
                    add(posSW + 4.5f * toCenter + 0.5f * toCenter.OrthoL(), 1.0f, colourCircle, 2.0f);
                }
            }
        }

        // Case: SE players with different debuffs
        else if (shapes.seSoakers[pcSlot])
        {
            var shape = shapes.shapes[pcSlot];

            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (shape == ForsakenShapes.Shape.Stack)
                {
                    add(posSE - towardSE * 2.5f + newSouth * 2.5f, 1.0f, colourCircle, 2.0f);
                }
                else if (shape == ForsakenShapes.Shape.Spread)
                {
                    add(posSE + towardSE * 2.0f - newSouth * 3.0f, 1.0f, colourCircle, 2.0f);
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var toCenter = (center - posSE).Normalized();
                var orthoL = toCenter.OrthoL();
                if (shape == ForsakenShapes.Shape.Stack)
                {
                    add(posSE + 3.0f * toCenter - 1.0f * orthoL, 1.0f, colourCircle, 2.0f);
                }
                else if (shape == ForsakenShapes.Shape.Spread)
                {
                    add(posSE - 3.0f * toCenter + 0.8f * orthoL, 1.0f, colourCircle, 2.0f);
                }
            }
        }

        // Case: SE players with same debuffs
        else if (shapes.dpsHelpers[pcSlot])
        {
            var assignment = partyConfig[Raid.Members[pcSlot].ContentId];

            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (assignment is PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2 or PartyRolesConfig.Assignment.R1 or PartyRolesConfig.Assignment.R2)
                {
                    add(posSE - towardSE * 4.0f + newSouth * 3.0f, 1.0f, colourCircle, 2.0f);
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var toCenter = (center - posSE).Normalized();
                if (assignment is PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2 or PartyRolesConfig.Assignment.R1 or PartyRolesConfig.Assignment.R2)
                {
                    add(posSE + 4.5f * toCenter + toCenter.OrthoL(), 1.0f, colourCircle, 2.0f);
                }
            }
        }
    }

    private WPos? LpduOddSpot(int pcSlot, WPos posSW, WPos posSE, WPos midpoint, WDir towardSE)
    {
        if (shapes == null)
        {
            return null;
        }

        var center = Arena.Center;
        var swToCenter = (center - posSW).Normalized();
        var shape = shapes.shapes[pcSlot];
        if (shapes.swSoakers[pcSlot])
        {
            return shape switch
            {
                ForsakenShapes.Shape.Stack => posSW + swToCenter + 0.5f * swToCenter.OrthoL(),
                ForsakenShapes.Shape.Cone => posSW - 3.0f * swToCenter + towardSE,
                _ => null
            };
        }

        if (shapes.seSoakers[pcSlot])
        {
            return shape switch
            {
                ForsakenShapes.Shape.Stack => posSE - 2.5f * towardSE,
                ForsakenShapes.Shape.Spread => posSE + 3.0f * towardSE,
                _ => null
            };
        }

        var assignment = partyConfig[Raid.Members[pcSlot].ContentId];
        if (shapes.supportHelpers[pcSlot])
        {
            return assignment is PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.OT
                ? center + 3.0f * (posSW - center).Normalized()
                : posSW - 4.5f * swToCenter + towardSE;
        }

        if (shapes.dpsHelpers[pcSlot])
        {
            return midpoint + 1.5f * towardSE;
        }

        return null;
    }

    public override void Update()
    {
        if (shapes == null || towers == null)
        {
            return;
        }

        if (towers.Towers.Count != 2)
        {
            return;
        }

        if ((shapes.currentTowerSet & 1) == 0)
        {
            return;
        }

        var party = new BitMask(0xFF);
        var towersSpan = CollectionsMarshal.AsSpan(towers.Towers);
        var tSE = towers.CurrentSE;
        var tSW = towers.CurrentSW;
        for (var i = 0; i < 2; ++i)
        {
            ref var t = ref towersSpan[i];
            if (i == tSW)
            {
                t.ForbiddenSoakers = party & ~shapes.swSoakers;
            }
            else if (i == tSE)
            {
                t.ForbiddenSoakers = party & ~shapes.seSoakers;
            }
        }
    }
}

// Used for even tower sets in figuring out what each player is responsible for
sealed class ForsakenSolverSet2(BossModule module) : BossComponent(module)
{
    private readonly ForsakenShapes? shapes = module.FindComponent<ForsakenShapes>();
    private readonly PathOfLight? towers = module.FindComponent<PathOfLight>();
    private readonly PartyRolesConfig partyConfig = Service.Config.Get<PartyRolesConfig>();
    private readonly DMUConfig dmuConfig = Service.Config.Get<DMUConfig>();

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        DrawSafeSpots(pcSlot, pc, Arena.ZoneCircleOutline);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (assignment == PartyRolesConfig.Assignment.Unassigned)
            return;
        List<ShapeDistance> safeSpots = [];
        DrawSafeSpots(slot, actor, (position, radius, color, _) =>
        {
            if (color == Colors.Safe)
                safeSpots.Add(new SDCircle(position, radius));
        });
        if (safeSpots.Count > 0)
            hints.AddForbiddenZone(new SDInvertedUnion([.. safeSpots]), default);
    }

    private void DrawSafeSpots(int pcSlot, Actor pc, Action<WPos, float, uint, float> add)
    {
        if ((!dmuConfig.YarnPirenStrategy && dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.ForsakenNone) || shapes == null || towers == null)
        {
            return;
        }

        if (towers.Towers.Count != 2 || shapes.swSoakers.None() || shapes.seSoakers.None())
        {
            return;
        }

        if ((shapes.currentTowerSet & 1) != 0)
        {
            return;
        }
        var towersSpan = CollectionsMarshal.AsSpan(towers.Towers);
        var towerSW = towersSpan[towers.CurrentSW].Position;
        var towerSE = towersSpan[towers.CurrentSE].Position;
        if (dmuConfig.YarnPirenStrategy)
        {
            shapes.DrawPirenSafeSpot(pcSlot, towerSW, towerSE, add, Colors.Safe);
            return;
        }
        var center = Arena.Center;
        // Case: SW players with different debuffs (soakers)
        if (shapes.swSoakers[pcSlot])
        {
            var toCenter = (center - towerSW).Normalized();
            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Cone)
                {
                    add(towerSW + toCenter * 3.5f, 0.75f, Colors.Safe, 1.0f);
                }
                else if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Spread)
                {
                    if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_Markerless)
                    {
                        add(towerSW - toCenter * 3.5f, 0.75f, Colors.Safe, 1.0f);
                    }
                    else if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
                    {
                        add(towerSW + (-toCenter).Rotate(34f.Degrees()) * 3.57f, 0.75f, Colors.Safe, 1.0f);
                    }
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var offset = 2.0f * toCenter.OrthoL();
                if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Cone)
                {
                    add(towerSW + 3.0f * toCenter + offset, 0.75f, Colors.Safe, 1.0f);
                }
                else if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Spread)
                {
                    add(towerSW - 3.0f * toCenter - offset, 0.75f, Colors.Safe, 1.0f);
                }
            }
        }

        // Case: SW players with same debuffs (helpers)
        else if (shapes.supportHelpers[pcSlot])
        {
            var assignment = partyConfig[Raid.Members[pcSlot].ContentId];

            var toCenter = (center - towerSW).Normalized();

            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (assignment is PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2)
                {
                    if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_Markerless)
                    {
                        add(towerSW + toCenter.OrthoL() * 4.5f, 0.75f, Colors.Safe, 1.0f);
                    }
                    else if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
                    {
                        add(towerSW + toCenter.Rotate(82f.Degrees()) * 7.07f, 0.75f, Colors.Safe, 1.0f);
                    }
                }
                else if (assignment is PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.OT)
                {
                    add(towerSW + toCenter.Rotate(35.0f.Degrees()) * 11.5f, 0.75f, Colors.Safe, 1.0f);
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var offset = toCenter.OrthoL();
                if (assignment is PartyRolesConfig.Assignment.H1 or PartyRolesConfig.Assignment.H2)
                {
                    add(towerSW + toCenter + 7.0f * offset, 0.75f, Colors.Safe, 1.0f);
                }

                if (assignment is PartyRolesConfig.Assignment.MT or PartyRolesConfig.Assignment.OT)
                {
                    add(towerSW + 9.0f * toCenter + 6.0f * offset, 0.75f, Colors.Safe, 1.0f);
                }
            }
        }

        // Case: SE players with different debuffs (soakers)
        else if (shapes.seSoakers[pcSlot])
        {
            var toCenter = (Arena.Center - towerSE).Normalized();

            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Cone)
                {
                    add(towerSE + toCenter * 3.5f, 0.75f, Colors.Safe, 1.0f);
                }
                else if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Spread)
                {
                    if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_Markerless)
                    {
                        add(towerSE - toCenter * 3.5f, 0.75f, Colors.Safe, 1.0f);
                    }
                    else if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
                    {
                        add(towerSE + (-toCenter).Rotate(-26f.Degrees()) * 3.6f, 0.75f, Colors.Safe, 1.0f);
                    }
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var offset = 2.0f * toCenter.OrthoL();
                if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Cone)
                {
                    add(towerSE + 3.0f * toCenter - offset, 0.75f, Colors.Safe, 1.0f);
                }
                else if (shapes.shapes[pcSlot] == ForsakenShapes.Shape.Spread)
                {
                    add(towerSE - 3.0f * toCenter + offset, 0.75f, Colors.Safe, 1.0f);
                }
            }
        }

        // Case: SE players with same debuffs (helpers)
        else if (shapes.dpsHelpers[pcSlot])
        {
            var assignment = partyConfig[Raid.Members[pcSlot].ContentId];
            var toCenter = (center - towerSE).Normalized();

            if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Meow_Markerless or DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
            {
                if (assignment is PartyRolesConfig.Assignment.R1 or PartyRolesConfig.Assignment.R2)
                {
                    if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_Markerless)
                    {
                        add(towerSE + toCenter.OrthoR() * 4.5f, 0.75f, Colors.Safe, 1.0f);
                    }
                    else if (dmuConfig.Forsaken == DMUConfig.P2ForsakenStrategy.Meow_DN_ZENITH_Markers)
                    {
                        add(towerSE + toCenter.Rotate(-82f.Degrees()) * 7.07f, 0.75f, Colors.Safe, 1.0f);
                    }
                }
                else if (assignment is PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2)
                {
                    add(towerSE + toCenter.Rotate(-35.0f.Degrees()) * 11.5f, 0.75f, Colors.Safe, 1.0f);
                }
            }
            else if (dmuConfig.Forsaken is DMUConfig.P2ForsakenStrategy.Kroxy_Rinon_Melee_Flex or DMUConfig.P2ForsakenStrategy.South_Adjust or DMUConfig.P2ForsakenStrategy.LPDU)
            {
                var offset = toCenter.OrthoL();
                if (assignment is PartyRolesConfig.Assignment.R1 or PartyRolesConfig.Assignment.R2)
                {
                    add(towerSE + toCenter - 7.0f * offset, 0.75f, Colors.Safe, 1.0f);
                }
                else if (assignment is PartyRolesConfig.Assignment.M1 or PartyRolesConfig.Assignment.M2)
                {
                    add(towerSE + 9.0f * toCenter - 6.0f * offset, 0.75f, Colors.Safe, 1.0f);
                }
            }
        }
    }

    public override void Update()
    {
        if (shapes == null || towers == null)
        {
            return;
        }

        if (towers.Towers.Count != 2)
        {
            return;
        }

        if ((shapes.currentTowerSet & 1) != 0)
        {
            return;
        }

        var party = new BitMask(0xFF);
        var towersSpan = CollectionsMarshal.AsSpan(towers.Towers);
        var tSE = towers.CurrentSE;
        var tSW = towers.CurrentSW;
        for (var i = 0; i < 2; ++i)
        {
            ref var t = ref towersSpan[i];
            if (i == tSW)
            {
                t.ForbiddenSoakers = party & ~shapes.swSoakers;
            }
            else if (i == tSE)
            {
                t.ForbiddenSoakers = party & ~shapes.seSoakers;
            }
        }
    }
}

sealed class WingsOfDestructionLeftRight(BossModule module) : Components.SimpleAOEGroups(module, [(uint)AID.WingsOfDestructionLeft, (uint)AID.WingsOfDestructionRight], new AOEShapeRect(80f, 20f));

sealed class WingsOfDestructionTB(BossModule module) : Components.GenericBaitAway(module, (uint)AID.WingsOfDestructionTB, true, true, true, damageType: AIHints.PredictedDamageType.Tankbuster)
{
    private Actor? casterPosition;
    private DateTime activation;
    private readonly AOEShapeCircle circle = new(7f);
    private readonly PartyRolesConfig partyConfig = Service.Config.Get<PartyRolesConfig>();

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (spell.Action.ID == (uint)AID.WingsOfDestructionTB)
        {
            casterPosition = caster;
            activation = Module.CastFinishAt(spell, 0.1d);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (spell.Action.ID == (uint)AID.WingsOfDestructionTB1)
        {
            casterPosition = null;
            NumCasts++;
        }
    }

    public override void Update()
    {
        CurrentBaits.Clear();

        if (casterPosition == null)
        {
            return;
        }

        var party = Raid.WithoutSlot();
        if (party.Length > 1)
        {
            Actor closest = party[0], farthest = party[0];
            float minD = float.MaxValue, maxD = float.MinValue;
            for (var i = 0; i < party.Length; ++i)
            {
                var d = (party[i].Position - casterPosition.Position).LengthSq();
                if (d < minD)
                {
                    minD = d;
                    closest = party[i];
                }
                if (d >= maxD)
                {
                    maxD = d;
                    farthest = party[i];
                }
            }
            CurrentBaits.Add(new(casterPosition, closest, circle, activation));
            CurrentBaits.Add(new(casterPosition, farthest, circle, activation));
        }
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        base.AddHints(slot, actor, hints);

        if (casterPosition == null)
        {
            return;
        }

        var slots = partyConfig.SlotsPerAssignment(Raid);
        if (slots.Length == 0)
        {
            return;
        }

        var assignment = partyConfig[Raid.Members[slot].ContentId];
        var msg = assignment switch
        {
            PartyRolesConfig.Assignment.MT => "MT: Bait NEAR TB",
            PartyRolesConfig.Assignment.OT => "OT: Bait FAR TB (outer edge)",
            _ => "Party: Stay mid-range (2 rings from edge)"
        };
        hints.Add(msg, false);
    }
}

sealed class Trine(DMU module) : Components.GenericAOEs(module, (uint)AID.Trine)
{
    private readonly List<AOEInstance> aoes = [];
    private readonly List<Actor> triangles = [];
    private const float radius = 5.77350269189626f; // 10f * MathF.Sqrt(3f) / 3f;
    private const float halfradius = 5.77350269189626f * 0.5f;
    private readonly AOEShapeCircle circle = new(6f);
    private readonly PartyRolesConfig partyConfig = Service.Config.Get<PartyRolesConfig>();
    private readonly DMUConfig dmuConfig = Service.Config.Get<DMUConfig>();
    private readonly Actor bossP2 = module.BossP2()!;

    public override void OnActorCreated(Actor actor)
    {
        if (actor.OID is var oid && oid is not (uint)OID.YellowTriangle and not (uint)OID.YellowTriangle1)
        {
            return;
        }

        triangles.Add(actor);

        var direction = oid == (uint)OID.YellowTriangle ? 1f : -1f;
        var pos = actor.Position;
        var activation = WorldState.FutureTime(11.9d);

        aoes.Add(new(circle, pos + new WDir(direction * radius, 0f), default, activation));
        aoes.Add(new(circle, pos + new WDir(direction * -halfradius, 5f), default, activation));
        aoes.Add(new(circle, pos + new WDir(direction * -halfradius, -5f), default, activation));
    }

    public override void OnActorEAnim(Actor actor, uint state)
    {
        if (actor.OID is ((uint)OID.YellowTriangle) or ((uint)OID.YellowTriangle1))
        {
            if (state == (uint)Animations.TriangleExplosion)
            {
                aoes.RemoveRange(0, 3);
                NumCasts += 3;
            }
        }
    }

    public override ReadOnlySpan<AOEInstance> ActiveAOEs(int slot, Actor actor)
    {
        if (aoes.Count == 0)
        {
            return CollectionsMarshal.AsSpan(aoes);
        }

        (int currentWave, int nextWave)[] wave = [(9, 3), (3, 9), (9, 0)];
        var (currentSize, nextSize) = wave[NumCasts < 9 ? 0 : NumCasts < 12 ? 1 : 2];
        var count = Math.Min(currentSize + nextSize, aoes.Count);
        for (var i = 0; i < count; ++i)
        {
            aoes[i] = aoes[i] with
            {
                Color = i < currentSize ? Colors.Danger : default,
                Risky = i < currentSize
            };
        }

        return CollectionsMarshal.AsSpan(aoes)[..count];
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (dmuConfig.Trine == DMUConfig.P2TrineStrategy.TrineNone || triangles.Count < 3)
        {
            return;
        }

        if (NumCasts < 9)
        {
            hints.Add("Wait mid -> dodge into 1st Trine (red preview)", false);
            return;
        }

        var slots = partyConfig.SlotsPerAssignment(Raid);
        if (slots.Length == 0)
        {
            return;
        }

        var assignment = partyConfig[Raid.Members[slot].ContentId];
        var old = dmuConfig.Trine == DMUConfig.P2TrineStrategy.OldTrines;
        var msg = assignment switch
        {
            PartyRolesConfig.Assignment.MT => old ? "MT: Dodge into northmost 1st Trine (near boss)" : "MT: Dodge CCW from 1 (near boss)",
            PartyRolesConfig.Assignment.OT => old ? "OT: Dodge into northmost 1st Trine (outer edge)" : "OT: Dodge CCW from 1 (outer edge)",
            _ => old ? "Party: Dodge into southmost 1st Trine" : "Party: Dodge CW from A (mid-range)"
        };
        hints.Add(msg, false);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        DrawSafeSpots(pcSlot, pc, Arena.ZoneCircleOutline);
    }

    public override void AddAIHints(int slot, Actor actor, PartyRolesConfig.Assignment assignment, AIHints hints)
    {
        base.AddAIHints(slot, actor, assignment, hints);
        if (assignment == PartyRolesConfig.Assignment.Unassigned || triangles.Count < 3)
            return;
        List<ShapeDistance> safeSpots = [];
        DrawSafeSpots(slot, actor, (position, radius, color, _) =>
        {
            if (color == Colors.Safe)
                safeSpots.Add(new SDCircle(position, radius));
        });
        if (safeSpots.Count > 0)
            hints.AddForbiddenZone(new SDInvertedUnion([.. safeSpots]), default);
    }

    internal void DrawSafeSpots(int pcSlot, Actor pc, Action<WPos, float, uint, float> add)
    {
        if (dmuConfig.Trine == DMUConfig.P2TrineStrategy.TrineNone || triangles.Count < 3)
        {
            return;
        }

        var slots = partyConfig.SlotsPerAssignment(Raid);
        if (slots.Length == 0)
        {
            return;
        }
        var assignment = partyConfig[Raid.Members[pcSlot].ContentId];

        var center = Arena.Center;
        var firstWave = new WPos[Math.Min(3, triangles.Count)];
        for (var i = 0; i < firstWave.Length; ++i)
        {
            firstWave[i] = triangles[i].Position;
        }

        WPos partySpot, tankSpot;
        if (dmuConfig.Trine == DMUConfig.P2TrineStrategy.OldTrines)
        {
            // Yan Flash's method from before 2026/11/19: tanks take the 1st Trine nearest north (tie: west), everyone else the one nearest south (tie: east)
            tankSpot = NearestBearing(firstWave, center, 180f.Degrees(), -1f);
            partySpot = NearestBearing(firstWave, center, default, 1f);
        }
        else if (!MidTrineSpots(firstWave, center, out partySpot, out tankSpot))
        {
            return;
        }

        var drawColor = NumCasts < 9 ? Colors.Danger : Colors.Safe;
        if (assignment is not PartyRolesConfig.Assignment.MT and not PartyRolesConfig.Assignment.OT)
        {
            add(partySpot, 1f, drawColor, 2f);
            return;
        }

        if (assignment == PartyRolesConfig.Assignment.OT)
        {
            add(center + (tankSpot - center).Normalized() * 18.5f, 1f, drawColor, 2f);
            return;
        }

        if (NumCasts < 9)
        {
            add(tankSpot, 1f, Colors.Danger, 2f);
            return;
        }

        var closestSpot = tankSpot;
        var bossP = bossP2.Position;
        var counter = (tankSpot - bossP).Length();
        var angleTank = (tankSpot - bossP).ToAngle();
        for (var r = 0.5f; r <= counter; r += 0.5f)
        {
            var found = false;
            var bestDeg = float.MaxValue;
            for (var degree = -60f; degree <= 60f; degree += 5f)
            {
                var spot = bossP + r * (angleTank + degree.Degrees()).ToDirection();

                if (!DMUHelpers.AnyContains(aoes, spot))
                {
                    var deg = ((spot - bossP).ToAngle() - angleTank).Abs().Deg;
                    if (deg < bestDeg)
                    {
                        bestDeg = deg;
                        closestSpot = spot;
                        found = true;
                    }
                }
            }

            if (found)
            {
                break;
            }
        }

        if (assignment == PartyRolesConfig.Assignment.MT)
        {
            add(closestSpot, 1f, Colors.Safe, 2f);
        }
    }

    private static WPos NearestBearing(WPos[] spots, WPos center, Angle bearing, float tieSide)
    {
        var best = spots[0];
        var bestScore = float.MaxValue;
        foreach (var spot in spots)
        {
            var offset = spot - center;
            if (offset.LengthSq() < 25f)
            {
                continue; // the centre Trine is not one of the listed safe spots
            }

            var score = Math.Abs((offset.ToAngle() - bearing).Normalized().Deg) - (offset.X * tieSide > 0f ? 1f : 0f);
            if (score < bestScore)
            {
                bestScore = score;
                best = spot;
            }
        }
        return best;
    }

    // Party: first Trine clockwise from waymark A. Tanks: first other Trine counterclockwise from waymark 1.
    private bool MidTrineSpots(WPos[] firstWave, WPos center, out WPos partySpot, out WPos tankSpot)
    {
        partySpot = tankSpot = firstWave[0];
        if (WorldState.Waymarks.GetFieldMark((int)Waymark.A) is not Vector3 wayA || WorldState.Waymarks.GetFieldMark((int)Waymark.N1) is not Vector3 way1)
        {
            return false;
        }

        var waymarkAAngle = (new WPos(wayA) - center).ToAngle();
        var waymark1Angle = (new WPos(way1) - center).ToAngle();
        var bestCW = float.MaxValue;
        for (var i = 0; i < firstWave.Length; ++i)
        {
            var cw = (waymarkAAngle - (firstWave[i] - center).ToAngle()).Normalized().Deg;
            if (cw < 0f)
            {
                cw += 360f;
            }

            if (cw is < 0.5f or > 359.5f)
            {
                cw = 0f;
            }

            if (cw < bestCW)
            {
                bestCW = cw;
                partySpot = firstWave[i];
            }
        }

        var bestCCW = float.MaxValue;
        for (var i = 0; i < firstWave.Length; ++i)
        {
            if (firstWave[i].AlmostEqual(partySpot, 0.5f))
            {
                continue;
            }

            var ccw = ((firstWave[i] - center).ToAngle() - waymark1Angle).Normalized().Deg;
            if (ccw < 0f)
            {
                ccw += 360f;
            }

            if (ccw is < 0.5f or > 359.5f)
            {
                ccw = 0f;
            }

            if (ccw < bestCCW)
            {
                bestCCW = ccw;
                tankSpot = firstWave[i];
            }
        }
        return true;
    }
}

static class DMUHelpers
{
    public static bool AllWithin(ReadOnlySpan<Actor> actors, WPos pos, float radius)
    {
        var len = actors.Length;
        for (var i = 0; i < len; ++i)
        {
            if (!actors[i].Position.InCircle(pos, radius))
            {
                return false;
            }
        }
        return true;
    }

    public static bool InAnyTower(List<Components.GenericTowers.Tower> towers, WPos pos, float radius)
    {
        var count = towers.Count;
        for (var i = 0; i < count; ++i)
        {
            if (pos.InCircle(towers[i].Position, radius))
            {
                return true;
            }
        }
        return false;
    }

    public static bool AnyContains(List<Components.GenericAOEs.AOEInstance> aoes, WPos pos, int start = 0, int count = int.MaxValue)
    {
        var end = Math.Min(aoes.Count, start + Math.Min(count, aoes.Count));
        for (var i = start; i < end; ++i)
        {
            if (aoes[i].Check(pos))
            {
                return true;
            }
        }
        return false;
    }

    public static List<Actor> ClosestPlayers(Actor[] party, WPos origin, List<Actor> result, int n = int.MaxValue)
    {
        party.SortedByRange(origin, result);
        if (result.Count > n)
        {
            result.RemoveRange(n, result.Count - n);
        }
        return result;
    }
}

static class DMUShapes
{
    public static readonly AOEShapeCircle Circle15 = new(15.0f);
    public static readonly AOEShapeCircle Circle5 = new(5.0f);
    public static readonly AOEShapeCircle Circle6 = new(6.0f);
    public static readonly AOEShapeCircle Circle8 = new(8.0f);
    public static readonly AOEShapeDonut Donut4_10 = new(4.0f, 10.0f);
    public static readonly AOEShapeDonut Donut6_40 = new(6.0f, 40.0f);
}
