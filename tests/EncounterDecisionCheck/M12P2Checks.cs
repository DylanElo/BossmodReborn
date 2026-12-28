using BossMod;
using BossMod.Components;
using S2 = BossMod.Dawntrail.Savage.M12S2Lindwurm;

// M12S phase 2: state wiring, Replication 1, the tankbusters and the Idyllic Dream hazards.
// Expected shapes, targets and timings are what the module does today, not verified against the fight.
// Timings counted from a cast include the 0.3s the module adds for when a cast really resolves.
internal static partial class EncounterChecks
{
    private const string M12S2 = "BossMod.Dawntrail.Savage.M12S2Lindwurm.";

    private static Fixture LindwurmFixture() => SavageFixture("M12S2TheLindwurm");

    static partial void CheckM12P2()
    {
        RunGroup("M12S2 state wiring", () =>
        {
            void Expect(uint state, params string[] components)
            {
                using var f = LindwurmFixture();
                f.EnterState(0, state);
                foreach (var name in components)
                    Check(IsActive(f, name), $"M12S2 state 0x{state:X} activates {name}");
            }

            Expect(0x101, "Replication1SecondBait", "WingedScourge", "WingedScourgeSecond", "MightyMagicTopTierSlamFirstBait", "SnakingKick");
            Expect(0x10001, "Replication2Staging");
            Expect(0x20002, "ManaSphere");
            Expect(0x30001, "IdyllicDreamStaging", "IdyllicDreamArena");
            Expect(0x30231, "IdyllicDreamSharedState", "IdyllicDreamLindwurmsDarkII", "IdyllicDreamWindTower", "IdyllicDreamHotBlooded", "IdyllicDreamDoom", "LindwurmsStoneIII");
        });

        RunGroup("M12S2 Replication 1 clone baits", () =>
        {
            using var f = LindwurmFixture();
            var bait = (GenericStackSpread)f.Activate(M12S2 + "MightyMagicTopTierSlamFirstBait");
            var fire = Helper(f, 0x500, new(90, 100), (uint)S2.OID.Lindschrat);
            var dark = Helper(f, 0x501, new(110, 100), (uint)S2.OID.Lindschrat);
            Place(f, [new(91, 100), new(109, 100), new(110, 101.5f), new(100, 112), new(100, 115), new(96, 88), new(104, 88), new(100, 85)]);
            f.StartCast(fire, (uint)S2.AID.TopTierSlamCast, 3);
            f.StartCast(dark, (uint)S2.AID.MightyMagicCast, 3);
            bait.Update();
            CheckSlots([.. bait.Stacks.Select(s => SlotOf(f, s.Target))], [0], "M12S2 fire clone stacks on the closest player");
            CheckSlots([.. bait.Spreads.Select(s => SlotOf(f, s.Target)).Order()], [1, 2], "M12S2 dark clone hits the two closest players");
            CheckSeconds(f, bait.Stacks[0].Activation, 4.3, "M12S2 first clone bait resolves 1s after the cast");
            f.EventCast(fire, (uint)S2.AID.TopTierSlamStack);
            bait.Update();
            Check(bait.Spreads.Count == 2 && bait.Stacks.Count == 0, "M12S2 the fire hit clears only the fire stack");
            f.EventCast(dark, (uint)S2.AID.MightyMagicSpread);
            bait.Update();
            Check(bait.Spreads.Count == 0, "M12S2 the dark hit clears the dark baits");
        });

        RunGroup("M12S2 Replication 1 element swap and second baits", () =>
        {
            using var f = LindwurmFixture();
            var first = f.Activate(M12S2 + "Replication1SecondBait");
            var fire = Helper(f, 0x500, new(90, 100), (uint)S2.OID.Lindschrat);
            var dark = Helper(f, 0x501, new(110, 100), (uint)S2.OID.Lindschrat);
            f.StartCast(fire, (uint)S2.AID.TopTierSlamCast, 3);
            f.StartCast(dark, (uint)S2.AID.MightyMagicCast, 3);
            foreach (var slot in new[] { 2, 3, 4, 5 })
                GiveStatus(f, Player(f, slot), (uint)S2.SID.DarkResistanceDownII, 60);
            f.EventCast(fire, (uint)S2.AID.TopTierSlamStack);
            f.EventCast(dark, (uint)S2.AID.MightyMagicSpread);
            f.EventCast(dark, (uint)S2.AID.MightyMagicSpread);
            var assignments = Read<Array>(first, "_assignments");
            foreach (var slot in Everyone)
            {
                var expected = slot is >= 2 and <= 5 ? "Fire" : "Dark";
                Check(assignments.GetValue(slot)!.ToString() == expected, $"M12S2 {SlotNames[slot]} takes {expected} second (got {assignments.GetValue(slot)})");
            }

            GiveStatus(f, Player(f, 0), (uint)S2.SID.FireResistanceDownII, 60, 1);
            var second = (GenericStackSpread)f.Activate(M12S2 + "MightyMagicTopTierSlamSecondBait");
            Place(f, [new(100, 86), new(101, 86.5f), new(100, 114), new(101, 114), new(90, 100), new(110, 100), new(95, 100), new(105, 100)]);
            EventAt(f, fire, (uint)S2.AID.Dash, new(100, 85));
            EventAt(f, dark, (uint)S2.AID.Dash, new(100, 115));
            second.Update();
            Check(second.Stacks.Count == 1, "M12S2 second fire clone makes one stack");
            CheckSlots([SlotOf(f, second.Stacks[0].Target)], [0], "M12S2 second fire stack follows the clone's new position");
            Check(second.Stacks[0].ForbiddenPlayers[0] && !second.Stacks[0].ForbiddenPlayers[1], "M12S2 a fire-vulnerable player is told to avoid the stack");
            CheckSlots([.. second.Spreads.Select(s => SlotOf(f, s.Target)).Order()], [2, 3], "M12S2 second dark clone hits the two closest players");
            CheckSeconds(f, second.Stacks[0].Activation, 6.4, "M12S2 second fire stack timing");
            CheckSeconds(f, second.Spreads[0].Activation, 7.5, "M12S2 second dark spread timing");
        });

        RunGroup("M12S2 Replication 1 cones", () =>
        {
            using var f = LindwurmFixture();
            var scourge = (GenericAOEs)f.Activate(M12S2 + "WingedScourge");
            var kick = (GenericAOEs)f.Activate(M12S2 + "SnakingKick");
            var caster = Helper(f, 0x500, new(100, 100), (uint)S2.OID.Lindschrat);
            Place(f, [new(100, 110), new(100, 90), new(104, 110), new(102, 110), new(110, 101), new(90, 99), new(110, 99), new(90, 101)]);
            f.StartCast(caster, (uint)S2.AID.WingedScourge, 3);
            CheckSlots(HitBy(f, AOEs(f, scourge)[0]), [0, 3], "M12S2 Winged Scourge is a narrow cone in front of the caster");
            f.FinishCast(caster);
            f.StartCast(f.Boss, (uint)S2.AID.SnakingKick, 3);
            CheckSlots(HitBy(f, AOEs(f, kick)[0]), [0, 2, 3, 4, 7], "M12S2 Snaking Kick cleaves the half in front");
        });

        foreach (var vertical in new[] { true, false })
        {
            RunGroup($"M12S2 Replication 1 returning clone ({(vertical ? "north-south" : "east-west")})", () =>
            {
                using var f = LindwurmFixture();
                var second = (GenericAOEs)f.Activate(M12S2 + "WingedScourgeSecond");
                var clone = Helper(f, 0x500, new(90, 90), (uint)S2.OID.Lindschrat);
                var child = Helper(f, 0x501, new(90, 90), (uint)S2.OID.Lindschrat);
                Place(f, [new(100, 90), new(100, 110), new(90, 100), new(110, 100), new(93, 93), new(107, 107), new(93, 107), new(107, 93)]);
                f.StartCast(clone, (uint)(vertical ? S2.AID.WingedScourgeCastVertical : S2.AID.WingedScourgeCastHorizontal), 3);
                f.World.Execute(new ActorState.OpPlayActionTimelineSync(clone.InstanceID, [(child.InstanceID, 0x11D3)]));
                Check(AOEs(f, second).Length == 0, "M12S2 returning clone shows nothing before it moves");
                EventAt(f, child, (uint)S2.AID.Dash, new(100, 100));
                var aoes = AOEs(f, second);
                Check(aoes.Length == 2, $"M12S2 returning clone cleaves two ways (got {aoes.Length})");
                CheckSlots([.. Everyone.Where(s => aoes.Any(a => a.Check(Player(f, s).Position)))], vertical ? [0, 1] : [2, 3], "M12S2 returning clone repeats its stored direction from the new spot");
                CheckSeconds(f, aoes[0].Activation, 7.2, "M12S2 returning clone timing");
            });
        }

        RunGroup("M12S2 tankbusters", () =>
        {
            using var f = LindwurmFixture();
            var sobat = f.Activate(M12S2 + "DoubleSobatBuster");
            Place(f, [new(100, 110), new(100, 90), new(110, 101), new(90, 101), new(110, 99), new(90, 99), new(104, 92), new(96, 92)]);
            Icon(f, Player(f, 0), (uint)S2.IconID.DoubleSobat);
            Check(Read<Actor>(sobat, "Target") == Player(f, 0), "M12S2 Double Sobat targets the marked tank");
            CheckSeconds(f, Read<DateTime>(sobat, "Activation"), 5.5, "M12S2 Double Sobat timing");
            var cone = ((GenericSharedTankbuster)sobat).Shape;
            CheckSlots(HitBy(f, cone, f.Boss.Position, (Player(f, 0).Position - f.Boss.Position).ToAngle()), [0, 2, 3], "M12S2 Double Sobat cleaves the half facing its target");
            f.EventCast(f.Boss, (uint)S2.AID.DoubleSobatBuster1);
            Check(!((GenericSharedTankbuster)sobat).Active, "M12S2 Double Sobat clears on the hit");

            var finisher = (GenericBaitAway)f.Activate(M12S2 + "EsotericFinisher");
            CheckSlots([.. finisher.CurrentBaits.Select(b => SlotOf(f, b.Target)).Order()], [0, 1], "M12S2 Esoteric Finisher hits both tanks");
            Check(finisher.CenterAtTarget && finisher.CurrentBaits.All(b => b.Shape is AOEShapeCircle { Radius: 10 }), "M12S2 Esoteric Finisher is a 10y circle on each tank");
            CheckSeconds(f, finisher.CurrentBaits[0].Activation, 7.1, "M12S2 Esoteric Finisher timing");
            f.EventCast(f.Boss, (uint)S2.AID.EsotericFinisher);
            Check(finisher.CurrentBaits.Count == 0, "M12S2 Esoteric Finisher clears on the hit");
        });

        RunGroup("M12S2 platforms and Arcadian Arcanum", () =>
        {
            using var f = LindwurmFixture();
            var arena = (GenericAOEs)f.Activate(M12S2 + "IdyllicDreamArena");
            arena.GetType().GetMethod("Predict")!.Invoke(arena, [7.8]);
            var warning = AOEs(f, arena).Single();
            Check(warning.Check(new(100, 100)) && !warning.Check(new(86, 100)) && !warning.Check(new(114, 100)), "M12S2 platform warning covers everything but the two platforms");
            CheckSeconds(f, warning.Activation, 7.8, "M12S2 platform warning timing");
            f.World.Execute(new WorldState.OpMapEffect(0x21, 0x00800040));
            Check(Read<int>(arena, "State") == 1 && f.Module.Arena.InBounds(new(86, 100)) && !f.Module.Arena.InBounds(new(100, 100)), "M12S2 split arena keeps only the platforms");
            f.World.Execute(new WorldState.OpMapEffect(0x21, 0x01000001));
            Check(Read<int>(arena, "State") == 0 && f.Module.Arena.InBounds(new(100, 100)), "M12S2 arena is restored");

            var arcanum = (GenericStackSpread)f.Activate(M12S2 + "ArcadianArcanum");
            f.StartCast(f.Boss, (uint)S2.AID.ArcadianArcanumCast, 3);
            CheckSlots([.. arcanum.Spreads.Select(s => SlotOf(f, s.Target)).Order()], Everyone, "M12S2 Arcadian Arcanum marks everyone");
            Check(arcanum.Spreads.All(s => s.Radius == 6), "M12S2 Arcadian Arcanum spread is 6y");
            CheckSeconds(f, arcanum.Spreads[0].Activation, 4.7, "M12S2 Arcadian Arcanum timing");
            f.EventCast(f.Boss, (uint)S2.AID.ArcadianArcanum);
            Check(arcanum.Spreads.Count == 0, "M12S2 Arcadian Arcanum clears on the hit");
        });

        RunGroup("M12S2 elemental towers and what they leave behind", () =>
        {
            using var f = LindwurmFixture();
            var meteors = (GenericTowers)f.Activate(M12S2 + "IdyllicDreamElementalMeteor");
            // West platform is centred on (86, 100), east on (114, 100); "close" means nearer the middle of the arena.
            (S2.OID element, WPos at)[] layout =
            [
                (S2.OID.MeteorDark, new(91, 95)), (S2.OID.MeteorFire, new(91, 105)), (S2.OID.MeteorWind, new(81, 95)), (S2.OID.MeteorEarth, new(81, 105)),
                (S2.OID.MeteorEarth, new(109, 95)), (S2.OID.MeteorWind, new(109, 105)), (S2.OID.MeteorDark, new(119, 95)), (S2.OID.MeteorFire, new(119, 105)),
            ];
            int[] vulnerable = [0, 3, 1, 6];
            foreach (var slot in vulnerable)
                GiveStatus(f, Player(f, slot), (uint)S2.SID.LightResistanceDownII, 120);
            for (var i = 0; i < layout.Length; ++i)
            {
                var meteor = Helper(f, 0x500u + (ulong)i, layout[i].at, (uint)layout[i].element);
                f.World.Execute(new ActorState.OpEventObjectAnimation(meteor.InstanceID, 1, 2));
            }
            meteors.GetType().GetMethod("CreateTowers")!.Invoke(meteors, []);
            Check(meteors.Towers.Count == 8, $"M12S2 eight meteor towers (got {meteors.Towers.Count})");
            CheckSeconds(f, meteors.Towers[0].Activation, 8.4, "M12S2 tower timing");
            for (var i = 0; i < meteors.Towers.Count; ++i)
            {
                var windOrDark = layout[i].element is S2.OID.MeteorWind or S2.OID.MeteorDark;
                CheckSlots([.. Everyone.Where(s => meteors.Towers[i].ForbiddenSoakers[s])],
                    [.. Everyone.Where(s => vulnerable.Contains(s) == windOrDark)],
                    $"M12S2 who may not soak the {layout[i].element} tower at {layout[i].at}");
            }

            // Today's assignment: MT H1 M1 R1 go west, the others east, and a player who cannot soak swaps with their partner.
            WPos[] assigned = [new(91, 105), new(109, 95), new(81, 95), new(119, 105), new(91, 95), new(109, 105), new(81, 105), new(119, 95)];
            foreach (var slot in Everyone)
            {
                var tower = (int)meteors.GetType().GetMethod("GetAssignedTower")!.Invoke(meteors, [slot])!;
                CheckAt(tower >= 0 ? meteors.Towers[tower].Position : default, assigned[slot], $"M12S2 {SlotNames[slot]} tower");
                Check(tower >= 0 && !meteors.Towers[tower].ForbiddenSoakers[slot], $"M12S2 {SlotNames[slot]} is never sent to a tower they cannot soak");
                var shown = meteors.ActiveTowers(slot, Player(f, slot)).ToArray();
                Check(shown.Count(t => !t.ForbiddenSoakers[slot]) == 1 && !shown[tower].ForbiddenSoakers[slot], $"M12S2 {SlotNames[slot]} is shown only their own tower");
            }

            var wind = (GenericKnockback)f.Activate(M12S2 + "IdyllicDreamWindTower");
            wind.Update();
            var knockbacks = wind.ActiveKnockbacks(0, Player(f, 0)).ToArray();
            Check(knockbacks.Length == 2 && knockbacks.All(k => k.Distance == 23.5f), "M12S2 each wind tower knocks back 23.5y");
            CheckAt(knockbacks[0].Origin, new(81, 95), "M12S2 west wind knockback origin");
            CheckAt(knockbacks[1].Origin, new(109, 105), "M12S2 east wind knockback origin");

            var darkness = (GenericBaitAway)f.Activate(M12S2 + "IdyllicDreamLindwurmsDarkII");
            Place(f, [new(91, 105), new(110, 95), new(81, 95), new(119, 105), new(92, 95), new(109, 105), new(81, 105), new(118, 95)]);
            darkness.Update();
            CheckSlots([.. darkness.CurrentBaits.Select(b => SlotOf(f, b.Target))], [4, 7], "M12S2 each dark tower's line follows the player in it");
            CheckSlots(HitBy(f, darkness.CurrentBaits[0]), [1, 4, 7], "M12S2 a dark line fired east crosses the other platform");
            CheckSlots(HitBy(f, darkness.CurrentBaits[1]), [1, 2, 4, 7], "M12S2 a dark line fired west crosses the other platform");

            var hot = (StayMove)f.Activate(M12S2 + "IdyllicDreamHotBlooded");
            hot.Update();
            CheckSlots([.. Everyone.Where(s => hot.PlayerStates[s].Requirement == StayMove.Requirement.Stay2)], [0, 3], "M12S2 players in fire towers are told to stop");
            GiveStatus(f, Player(f, 5), (uint)S2.SID.HotBlooded, 10, 1);
            hot.Update();
            CheckSlots([.. Everyone.Where(s => hot.PlayerStates[s].Requirement == StayMove.Requirement.Stay2)], [5], "M12S2 only the Hot-blooded player stays still once the debuff is out");
            f.Status(Player(f, 5), 1, default);
            Check(hot.PlayerStates[5].Requirement == StayMove.Requirement.None, "M12S2 Hot-blooded releases the player when it falls off");
        });

        RunGroup("M12S2 Doom and Portent", () =>
        {
            using var f = LindwurmFixture();
            var doom = f.Activate(M12S2 + "IdyllicDreamDoom");
            GiveStatus(f, Player(f, 4), (uint)S2.SID.Doom, 20);
            CheckSlots([.. Everyone.Where(s => f.Hints(doom, 2).ShouldCleanse[s])], [4], "M12S2 Doom is marked for cleansing");
            f.Status(Player(f, 4), 0, default);
            Check(f.Hints(doom, 2).ShouldCleanse.None(), "M12S2 a cleansed Doom is no longer marked");

            var portent = (GenericBaitAway)f.Activate(M12S2 + "LindwurmsPortent");
            Place(f, [new(86, 100), new(109, 94), new(109, 97), new(100, 100), new(96, 100), new(104, 100), new(92, 112), new(119, 105)]);
            GiveStatus(f, Player(f, 0), (uint)S2.SID.FarawayPortent, 10);
            GiveStatus(f, Player(f, 1), (uint)S2.SID.NearbyPortent, 10);
            portent.Update();
            Check(portent.CurrentBaits.Count == 2, $"M12S2 two portent cones (got {portent.CurrentBaits.Count})");
            Check(portent.CurrentBaits[0].Source == Player(f, 0) && portent.CurrentBaits[0].Target == Player(f, 7), "M12S2 faraway portent hits the farthest player");
            Check(portent.CurrentBaits[1].Source == Player(f, 1) && portent.CurrentBaits[1].Target == Player(f, 2), "M12S2 nearby portent hits the nearest player");
            CheckSeconds(f, portent.CurrentBaits[0].Activation, 10, "M12S2 portent resolves when the debuff expires");
            Check(f.Hints(portent, 3).ForbiddenZones.Count == 0, "M12S2 portent cones are not avoided 10s early");
            f.Tick(5);
            portent.Update();
            Check(f.Hints(portent, 3).ForbiddenZones.Count == 2, "M12S2 bystanders avoid both portent cones shortly before they fire");
            Check(f.Hints(portent, 0).ForbiddenZones.Count == 1, "M12S2 a portent holder avoids only the other cone");
            f.EventCast(f.Boss, (uint)S2.AID.LindwurmsThunderII);
            portent.Update();
            Check(portent.CurrentBaits.Count == 0, "M12S2 portent clears on the hit");
        });
    }
}
