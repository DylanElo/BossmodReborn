using System.Numerics;

namespace BossMod.Dawntrail.Ultimate.DMU;

// A manual reference to the observed support cluster, not a safe-zone or a routing command.
// Separate from HeadTailWind: the underlying knockback/movement policy remains unchanged.
sealed class YarnWindReturnGuide(BossModule module) : BossComponent(module)
{
    private readonly DMUConfig config = Service.Config.Get<DMUConfig>();
    private readonly PartyRolesConfig roles = Service.Config.Get<PartyRolesConfig>();
    private readonly Crystals? crystals = module.FindComponent<Crystals>();
    private bool umbraStarted, umbraResolved, vacuumResolved;
    private Vector2? expectedUmbraBait;
    private Actor? vacuumSource;
    private WPos vacuumOrigin;
    private DateTime vacuumDeadline;

    private bool Active => config.YarnPirenStrategy && umbraStarted && !vacuumResolved
        && (vacuumSource == null || WorldState.CurrentTime <= vacuumDeadline);

    public override void OnCastStarted(Actor caster, ActorCastInfo spell)
    {
        if (!config.YarnPirenStrategy || vacuumResolved)
            return;
        if (caster.OID == (uint)OID.Chaos && spell.Action.ID == (uint)AID.UmbraSmash && !umbraStarted)
        {
            umbraStarted = true;
            // ActivateComponent hydrates ongoing cast info, including an already received effect.
            umbraResolved = spell.EventHappened;
            if (!umbraResolved)
                expectedUmbraBait = ObserveExpectedBait(caster);
        }
        else if (caster.OID == (uint)OID.Exdeath && spell.Action.ID == (uint)AID.VacuumWave && vacuumSource == null)
        {
            vacuumResolved = spell.EventHappened;
            if (vacuumResolved)
                return;
            vacuumSource = caster;
            vacuumOrigin = caster.Position;
            vacuumDeadline = Module.CastFinishAt(spell);
        }
    }

    public override void OnEventCast(Actor caster, ActorCastEvent spell)
    {
        if (caster.OID == (uint)OID.Chaos && spell.Action.ID == (uint)AID.UmbraSmash)
        {
            umbraStarted = true;
            umbraResolved = true;
        }
        else if (caster.OID == (uint)OID.Exdeath && spell.Action.ID == (uint)AID.VacuumWave)
        {
            vacuumResolved = true;
        }
    }

    // The server's precise ground snapshot is not assumed. Before the hit, require
    // an unambiguous R1 farthest-player observation opposite the stored wind crystal.
    // If the observation is unavailable (including late activation), the display
    // gives the return text but no reference circle until Umbra resolves.
    private Vector2? ObserveExpectedBait(Actor chaos)
    {
        var slots = roles.SlotsPerAssignment(Raid);
        if (slots.Length == 0 || crystals == null || crystals.crystals.Count != 1
            || crystals.StoredCrystal((uint)OID.WindP3).actor is not { IsDeadOrDestroyed: false } wind)
            return null;
        if (Raid[slots[(int)PartyRolesConfig.Assignment.R1]] is not { IsDeadOrDestroyed: false } ranged)
            return null;
        var center = Vec(Module.Center);
        var fromCenter = Vec(ranged.Position) - center;
        var toWind = Vec(wind.Position) - center;
        if (!YarnWindReturnGeometry.ExpectedBaitOppositeWind(fromCenter, toWind, Arena.Bounds.Radius))
            return null;
        var range = (ranged.Position - chaos.Position).Length();
        if (!float.IsFinite(range))
            return null;
        for (var i = 0; i < PartyState.MaxPartySize; ++i)
        {
            if (Raid[i] is not { IsDeadOrDestroyed: false } other)
                return null;
            var otherRange = (other.Position - chaos.Position).Length();
            if (!float.IsFinite(otherRange) || (other.InstanceID != ranged.InstanceID && otherRange + 0.5f >= range))
                return null;
        }
        return Vec(ranged.Position);
    }

    // Observation only: no green spot and no AddAIHints override. A missing
    // source, party role, alive support, cluster, or clearance leaves text only.
    public bool TryStackReference(out WPos position)
    {
        position = default;
        if (!Active || vacuumSource is not { IsDeadOrDestroyed: false } source
            || source.CastInfo?.Action.ID != (uint)AID.VacuumWave
            || WorldState.CurrentTime > vacuumDeadline
            || (source.Position - vacuumOrigin).LengthSq() > 0.75f * 0.75f
            || (!umbraResolved && expectedUmbraBait == null))
            return false;
        var slots = roles.SlotsPerAssignment(Raid);
        if (slots.Length == 0)
            return false;
        Span<Vector2> supports = stackalloc Vector2[4];
        for (var i = 0; i < supports.Length; ++i)
        {
            if (Raid[slots[i]] is not { IsDeadOrDestroyed: false } support)
                return false;
            supports[i] = Vec(support.Position);
        }
        if (!YarnWindReturnGeometry.TryReference(Vec(Module.Center), Arena.Bounds.Radius, Vec(vacuumOrigin), supports,
                umbraResolved ? null : expectedUmbraBait, out var reference))
            return false;
        position = new(reference.X, reference.Y);
        return true;
    }

    public override void AddHints(int slot, Actor actor, TextHints hints)
    {
        if (!Active || actor.IsDeadOrDestroyed)
            return;
        hints.Add(umbraResolved ? "Stack with supports for Vacuum Wave" : "Umbra locked: return to support stack NOW (do not wait for the hit)", !umbraResolved);
        hints.Add(TryStackReference(out _) ? "Circle shows observed support stack (reference only; not a green safe spot)"
            : "No confirmed return reference: stack manually on the center side of Exdeath", false);
        var head = actor.FindStatus((uint)SID.Headwind) is { } h && h.ExpireAt > WorldState.CurrentTime;
        var tail = actor.FindStatus((uint)SID.Tailwind) is { } t && t.ExpireAt > WorldState.CurrentTime;
        hints.Add(head == tail ? "Check your wind debuff before knockback"
            : head ? "Headwind: face AWAY from Exdeath" : "Tailwind: face TOWARD Exdeath", head == tail);
    }

    public override void DrawArenaForeground(int pcSlot, Actor pc)
    {
        if (!pc.IsDeadOrDestroyed && TryStackReference(out var position))
            Arena.ZoneCircleOutline(position, YarnWindReturnGeometry.MarkerRadius, Colors.PlayerInteresting, 2f);
    }

    private static Vector2 Vec(WPos p) => new(p.X, p.Z);
}

// Pure geometry shared by the production visual and the independent source fixtures.
internal static class YarnWindReturnGeometry
{
    internal const float MarkerRadius = 0.5f;
    private const float KnockbackDistance = 10f;
    private const float UmbraModelRadius = 15f;

    internal static bool ExpectedBaitOppositeWind(Vector2 baitFromCenter, Vector2 windFromCenter, float arenaRadius)
    {
        if (!Finite(baitFromCenter) || !Finite(windFromCenter) || !float.IsFinite(arenaRadius) || arenaRadius <= 3f)
            return false;
        var b = baitFromCenter.Length();
        return b >= arenaRadius - 3f && b <= arenaRadius && windFromCenter.LengthSquared() > 1f
            && Vector2.Dot(baitFromCenter / b, Vector2.Normalize(windFromCenter)) <= -0.9f;
    }

    internal static bool TryReference(Vector2 center, float arenaRadius, Vector2 source, ReadOnlySpan<Vector2> supports,
        Vector2? expectedUmbraBait, out Vector2 reference)
    {
        reference = default;
        if (!Finite(center) || !Finite(source) || !float.IsFinite(arenaRadius) || arenaRadius <= 0f || supports.Length != 4)
            return false;
        var sourceRadial = center - source;
        if (sourceRadial.LengthSquared() < 0.25f || sourceRadial.Length() >= arenaRadius)
            return false;
        Vector2 sum = default;
        foreach (var support in supports)
        {
            if (!Finite(support) || (support - center).Length() >= arenaRadius - 1f)
                return false;
            sum += support;
        }
        var point = sum / supports.Length;
        foreach (var support in supports)
            if ((support - point).LengthSquared() > 2.5f * 2.5f)
                return false;

        var fromSource = point - source;
        var distance = fromSource.Length();
        if (distance < 2f || distance > 6f || (point - center).Length() + MarkerRadius >= arenaRadius - 1f)
            return false;
        // Only show a close, center-side cluster. A boss-relative stack on an
        // opposite flank can knock the party toward the arena edge.
        var direction = fromSource / distance;
        if (Vector2.Dot(direction, Vector2.Normalize(sourceRadial)) < 0.7071067f)
            return false;
        // Bound the landing displacement for every point in the reference
        // circle assuming the correct wind facing (10y). This is necessary
        // clearance, not proof of correct facing or party mitigation.
        var idealLanding = point + direction * KnockbackDistance;
        var landingUncertainty = MarkerRadius + 2f * KnockbackDistance * MarkerRadius / (distance - MarkerRadius);
        if ((idealLanding - center).Length() + landingUncertainty >= arenaRadius - 1f)
            return false;
        // Umbra is proximity damage; the existing module models a 15y circle.
        // Require extra separation from the observed likely bait. This is not
        // a claim that the precise damage falloff or ground lock is known.
        if (expectedUmbraBait is { } bait && (!Finite(bait) || (bait - point).Length() <= UmbraModelRadius + MarkerRadius + 1f))
            return false;
        reference = point;
        return true;
    }

    private static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);
}
