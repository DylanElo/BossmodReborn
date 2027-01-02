using System.Text.Json;
namespace BossMod.Autorotation {
public enum StrategyTarget
{
    Automatic, // default 'smart' targeting, for hostile actions usually defaults to current primary target
    Self,
    PartyByAssignment, // parameter is assignment; won't work if assignments aren't set up properly for a party
    PartyWithLowestHP, // parameter is StrategyPartyFiltering, which filters subset of party members
    PartyByFilter, // parameter is StrategyPartyFiltering, but multiple targets can be matched
    EnemyWithHighestPriority, // parameter is StrategyEnemySelection, which determines selecton criteria if there are multiple matching enemies
    EnemyByOID, // parameter is oid; not really useful outside planner; selects closest if there are multiple
    PointAbsolute, // absolute x/y coordinates
    PointCenter, // offset from arena center
    PointWaymark, // offset from waymark; parameter is waymark id

    Count
}

// parameter for party member filtering
public enum StrategyPartyFiltering : int
{
    None = 0,
    IncludeSelf = 1 << 0,
    ExcludeTanks = 1 << 1,
    ExcludeHealers = 1 << 2,
    ExcludeMelee = 1 << 3,
    ExcludeRanged = 1 << 4,
    ExcludeNoPredictedDamage = 1 << 5,
}

// parameter for prioritizing enemies
public enum StrategyEnemySelection : int
{
    Closest = 0,
    LowestCurHP = 1,
    HighestCurHP = 2,
    LowestMaxHP = 3,
    HighestMaxHP = 4,
}

public enum StrategyCondition : int
{
    None = 0,
    AssignedRole = 1
}

public abstract record class StrategyConfig(
    string InternalName, // unique name of the config; it is used for serialization, so it can't really be changed without losing user data (or writing config converter)
    string DisplayName, // if non-empty, this name is used for all UI instead of internal name
    float UIPriority // tracks are sorted by UI priority for display; negative are hidden by default
)
{
    public abstract StrategyValue CreateEmpty();

    public abstract void SerializeValue(Utf8JsonWriter writer, StrategyValue val);

    public string UIName => DisplayName.Length > 0 ? DisplayName : InternalName;
}

// the tuning knobs of the rotation module are represented by strategy config rather than usual global config classes, since we they need to be changed dynamically by planner or manual input
public record class StrategyConfigTrack(
    Type OptionEnum, // type of the enum used for options
    string InternalName,
    string DisplayName,
    float UIPriority
) : StrategyConfig(InternalName, DisplayName, UIPriority)
{
    public readonly List<StrategyOption> Options = [];
    public readonly List<ActionID> AssociatedActions = []; // these actions will be shown on the track in the planner ui

    public override StrategyValueTrack CreateEmpty() => new();

    public override void SerializeValue(Utf8JsonWriter writer, StrategyValue val)
    {
        writer.WriteString(nameof(StrategyValueTrack.Option), Options[((StrategyValueTrack)val).Option].InternalName);
    }
}

public record class StrategyConfigFloat(
    string InternalName,
    string DisplayName,
    float MinValue,
    float MaxValue,
    float UIPriority
) : StrategyConfig(InternalName, DisplayName, UIPriority)
{
    public override StrategyValueFloat CreateEmpty() => new() { Value = MinValue };

    public override void SerializeValue(Utf8JsonWriter writer, StrategyValue val)
    {
        writer.WriteNumber(nameof(StrategyValueFloat.Value), ((StrategyValueFloat)val).Value);
    }
}

public record class StrategyConfigInt(
    string InternalName,
    string DisplayName,
    long MinValue,
    long MaxValue,
    float UIPriority
) : StrategyConfig(InternalName, DisplayName, UIPriority)
{
    public override StrategyValueInt CreateEmpty() => new() { Value = MinValue };

    public override void SerializeValue(Utf8JsonWriter writer, StrategyValue val)
    {
        writer.WriteNumber(nameof(StrategyValueInt.Value), ((StrategyValueInt)val).Value);
    }
}

// each strategy config has a unique set of allowed options; each option has a set of properties describing how it is rendered in planner and what further configuration parameters it supports
// note: first option (with index 0) should correspond to the default automatic behaviour; second option (with index 1) should correspond to most often used override (it's selected by default when adding override)
public record class StrategyOption(string InternalName, string DisplayName)
{
    public string InternalName = InternalName; // unique name of the option; it is used for serialization, so it can't really be changed without losing user data (or writing config converter)
    public string DisplayName = DisplayName; // if non-empty, this name is used for all UI instead of internal name
    public float Cooldown; // if > 0, this time after window end is shaded to notify user about associated action cooldown
    public float Effect; // if > 0, this time after window start is shaded to notify user about associated effect duration
    public ActionTargets SupportedTargets; // valid targets for relevant action; used to filter target options for values
    public int MinLevel = 1; // min character level for this option to be available
    public int MaxLevel = int.MaxValue; // max character level for this option to be available
    public float DefaultPriority = ActionQueue.Priority.Medium; // default priority that is used if no override is defined
    public uint Color; // used in CD planner timeline instead of default planner colors, if set

    public string UIName => DisplayName.Length > 0 ? DisplayName : InternalName;
}

public abstract record class StrategyValue
{
    public string Comment = "";
    public float ExpireIn = float.MaxValue;

    public virtual bool IsDefault() => false;

    public abstract void DeserializeFields(JsonElement js);
    public abstract void SerializeFields(Utf8JsonWriter writer);
}

// value represents the concrete option of a config that is selected at a given time; it can be either put on the planner timeline, or configured as part of manual overrides
public record class StrategyValueTrack : StrategyValue
{
    public int Option; // index of the selected option among the Options list of the corresponding config
    public float PriorityOverride = float.NaN; // priority override for the action controlled by the config; not all configs support it, if not set the default priority is used
    public StrategyTarget Target; // target selection strategy
    public int TargetParam; // strategy-specific parameter
    public float Offset1; // x or r coordinate
    public float Offset2; // y or phi coordinate

    public override bool IsDefault() => Option == 0;

    public override void DeserializeFields(JsonElement js)
    {
        if (js.TryGetProperty(nameof(PriorityOverride), out var jprio))
        {
            PriorityOverride = jprio.GetSingle();
        }

        if (js.TryGetProperty(nameof(Target), out var jtarget))
        {
            Target = GeneratedEnumMetadata.Parse<StrategyTarget>(jtarget.GetString() ?? "");
        }

        if (js.TryGetProperty(nameof(TargetParam), out var jtp))
        {
            TargetParam = jtp.GetInt32();
        }

        if (js.TryGetProperty(nameof(Offset1), out var joff1))
        {
            Offset1 = joff1.GetSingle();
        }

        if (js.TryGetProperty(nameof(Offset2), out var joff2))
        {
            Offset2 = joff2.GetSingle();
        }

        if (js.TryGetProperty(nameof(Comment), out var jcomment))
        {
            Comment = jcomment.GetString() ?? "";
        }
    }

    public override void SerializeFields(Utf8JsonWriter writer)
    {
        if (!float.IsNaN(PriorityOverride))
        {
            writer.WriteNumber(nameof(PriorityOverride), PriorityOverride);
        }

        if (Target != StrategyTarget.Automatic)
        {
            writer.WriteString(nameof(Target), Target.ToString());
        }

        if (TargetParam != 0)
        {
            writer.WriteNumber(nameof(TargetParam), TargetParam);
        }

        if (Offset1 != 0)
        {
            writer.WriteNumber(nameof(Offset1), Offset1);
        }

        if (Offset2 != 0)
        {
            writer.WriteNumber(nameof(Offset2), Offset2);
        }

        if (Comment.Length > 0)
        {
            writer.WriteString(nameof(Comment), Comment);
        }
    }
}

public record class StrategyValueFloat : StrategyValue
{
    public float Value;

    public override void DeserializeFields(JsonElement js)
    {
        if (js.TryGetProperty(nameof(Value), out var v))
        {
            Value = v.GetSingle();
        }
    }

    public override void SerializeFields(Utf8JsonWriter writer)
    {
        writer.WriteNumber(nameof(Value), Value);
    }
}

public record class StrategyValueInt : StrategyValue
{
    public long Value;

    public override void DeserializeFields(JsonElement js)
    {
        if (js.TryGetProperty(nameof(Value), out var v))
        {
            Value = v.GetInt64();
        }
    }

    public override void SerializeFields(Utf8JsonWriter writer)
    {
        writer.WriteNumber(nameof(Value), Value);
    }
}

}
namespace BossMod {
public class PartyRolesConfig {
    public enum Assignment { MT, OT, H1, H2, M1, M2, R1, R2, Unassigned }}
public enum Waymark : byte
{
    A, B, C, D, N1, N2, N3, N4, Count
}

}
