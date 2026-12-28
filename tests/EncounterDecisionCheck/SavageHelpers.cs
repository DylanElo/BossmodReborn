using System.Numerics;
using System.Reflection;
using BossMod;
using BossMod.Components;

// Shared setup and geometry questions for the Savage mechanic checks.
// Party slots are always MT, OT, H1, H2, M1, M2, R1, R2 (see AssignNavigationParty).
internal static partial class EncounterChecks
{
    private static readonly string[] SlotNames = ["MT", "OT", "H1", "H2", "M1", "M2", "R1", "R2"];
    private static readonly int[] Everyone = [0, 1, 2, 3, 4, 5, 6, 7];
    private static readonly int[] TankSlots = [0, 1];
    private static readonly int[] NonTankSlots = [2, 3, 4, 5, 6, 7];

    private static Fixture SavageFixture(string moduleName)
    {
        var f = new Fixture(moduleName);
        AssignNavigationParty(f);
        return f;
    }

    private static Actor Player(Fixture f, int slot) => f.World.Party[slot]!;

    private static Actor Helper(Fixture f, ulong id, WPos position, uint oid = 0x233C)
        => f.AddActor(id, oid, ActorType.Enemy, Class.None, position);

    private static void Move(Fixture f, Actor actor, WPos position, float degrees = 0)
        => f.World.Execute(new ActorState.OpMove(actor.InstanceID, new Vector4(position.X, 0, position.Z, degrees.Degrees().Rad)));

    private static void Place(Fixture f, WPos[] spots)
    {
        for (var slot = 0; slot < spots.Length; ++slot)
            Move(f, Player(f, slot), spots[slot]);
    }

    private static void Icon(Fixture f, Actor actor, uint icon, Actor? target = null)
        => f.World.Execute(new ActorState.OpIcon(actor.InstanceID, icon, (target ?? actor).InstanceID));

    private static void Timeline(Fixture f, Actor actor, ushort id)
        => f.World.Execute(new ActorState.OpPlayActionTimelineEvent(actor.InstanceID, id));

    private static void BossTargets(Fixture f, Actor target)
        => f.World.Execute(new ActorState.OpTarget(f.Boss.InstanceID, target.InstanceID));

    private static bool IsActive(Fixture f, string componentName) => f.Module.Components.Any(c => c.GetType().Name == componentName);

    private static int[] SlotsWhere(Fixture f, Func<WPos, bool> inside)
        => [.. Everyone.Where(slot => inside(Player(f, slot).Position))];

    private static void GiveStatus(Fixture f, Actor actor, uint status, double seconds, int index = 0, ushort extra = 0)
        => f.Status(actor, index, new(status, extra, f.Now.AddSeconds(seconds), 0));

    private static void Tether(Fixture f, Actor source, uint tether, Actor target)
        => f.World.Execute(new ActorState.OpTether(source.InstanceID, new(tether, target.InstanceID)));

    private static void Untether(Fixture f, Actor source)
        => f.World.Execute(new ActorState.OpTether(source.InstanceID, default));

    private static int[] Within(Fixture f, WPos center, float radius) => SlotsWhere(f, p => p.InCircle(center, radius));

    private static int SlotOf(Fixture f, Actor actor) => Everyone.Single(s => Player(f, s) == actor);

    // Every spread must hit its own player and nobody else.
    private static void CheckSpreadsAlone(Fixture f, IEnumerable<GenericStackSpread.Spread> spreads, string what)
    {
        foreach (var spread in spreads)
        {
            var target = SlotOf(f, spread.Target);
            CheckSlots(Within(f, spread.Target.Position, spread.Radius), [target], $"{what} on {SlotNames[target]} hits nobody else");
        }
    }

    // Runs a check with WTFDIG hints switched on, restoring the user-visible settings afterwards.
    private static void WithConfig(Action enable, Action restore, Action run)
    {
        enable();
        try
        {
            run();
        }
        finally
        {
            restore();
        }
    }

    private static void SetFlag(BossComponent component, string field, object value)
        => component.GetType().GetField(field)!.SetValue(component, value);

    private static void CheckSlots(int[] actual, int[] expected, string what)
        => Check(actual.SequenceEqual(expected),
            $"{what}: expected [{string.Join(' ', expected.Select(s => SlotNames[s]))}], got [{string.Join(' ', actual.Select(s => SlotNames[s]))}]");

    private static void CheckAt(WPos actual, WPos expected, string what)
        => Check(actual.AlmostEqual(expected, 0.1f), $"{what}: expected ({expected.X:f2}, {expected.Z:f2}), got ({actual.X:f2}, {actual.Z:f2})");

    private static void CheckSeconds(Fixture f, DateTime deadline, double seconds, string what)
        => Check(Math.Abs((deadline - f.Now).TotalSeconds - seconds) < 0.01, $"{what}: expected {seconds:f1}s from now, got {(deadline - f.Now).TotalSeconds:f2}s");

    private static int[] HitBy(Fixture f, GenericBaitAway.Bait bait)
        => SlotsWhere(f, p => bait.Shape.Check(p, bait.Source.Position, bait.Rotation));

    private static int[] HitBy(Fixture f, GenericAOEs.AOEInstance aoe) => SlotsWhere(f, aoe.Check);

    private static GenericAOEs.AOEInstance[] AOEs(Fixture f, GenericAOEs component, int slot = 0)
        => component.ActiveAOEs(slot, Player(f, slot)).ToArray();

    // Some components are internal, so their public helpers are reached by name.
    private static object? Call(BossComponent component, string method, params object[] args)
        => component.GetType().GetMethod(method)!.Invoke(component, args);

    // Reads the exact positions a WTFDIG component gives one player, after running its real hint path.
    private static WPos[] WtfdigSpots(Fixture f, BossComponent component, int slot)
    {
        f.Hints(component, slot);
        var type = component.GetType();
        while (type.Name != "WTFDIGSpots")
            type = type.BaseType ?? throw new InvalidOperationException(component.GetType().Name + " is not a WTFDIG component");
        return [.. (List<WPos>)type.GetField("_spots", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component)!];
    }

    private static WPos[] WtfdigPartySpots(Fixture f, BossComponent component, string what)
        => [.. Everyone.Select(slot =>
        {
            var spots = WtfdigSpots(f, component, slot);
            Check(spots.Length == 1, $"{what}: {SlotNames[slot]} is given exactly one spot (got {spots.Length})");
            return spots[0];
        })];

    // Position on one of the eight clock directions around the arena centre: 0 is north, then clockwise.
    private static WPos Clock(int direction, float radius) => new WPos(100, 100) + radius * (180 - 45 * direction).Degrees().ToDirection();

    // An action that resolves at a given spot, on a given target or facing a given way.
    private static void EventAt(Fixture f, Actor caster, uint action, WPos spot = default, ulong target = 0, float degrees = 0)
        => f.World.Execute(new ActorState.OpCastEvent(caster.InstanceID,
            new(new(ActionType.Spell, action), target, 0, 1, new Vector3(spot.X, 0, spot.Z), 0, 0, degrees.Degrees())));

    private static int[] HitBy(Fixture f, AOEShape shape, WPos origin, Angle rotation)
        => SlotsWhere(f, p => shape.Check(p, origin, rotation));

    // Reads a field of an internal component or of one of its internal nested types.
    private static T Read<T>(object target, string name)
    {
        for (var type = target.GetType(); type != null; type = type.BaseType)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            if (type.GetField(name, flags) is { } field)
                return (T)field.GetValue(target)!;
            if (type.GetProperty(name, flags) is { } property)
                return (T)property.GetValue(target)!;
        }
        throw new InvalidOperationException($"{target.GetType().Name} has no member {name}");
    }

    private static object[] Items(object target, string name) => [.. Read<System.Collections.IEnumerable>(target, name).Cast<object>()];
}
