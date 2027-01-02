using System.Text.Json;
using BossMod.Autorotation;

namespace BossMod
{
    // The generated runtime metadata and parser are linked in full. The single
    // registration reproduces EnumMetadataGenerator's (Enum)(object)(enum)(int)raw.
    internal static partial class GeneratedEnumMetadata
    {
        private static partial void Register(Dictionary<Type, Lazy<EnumMetadata>> metadata)
        {
            metadata.Add(typeof(StrategyCondition), new Lazy<EnumMetadata>(() => new(
                new[] { "None", "AssignedRole" }, new ulong[] { 0, 1 }, null, null, null,
                static value => unchecked((ulong)(int)(StrategyCondition)(object)value),
                static raw => (Enum)(object)(StrategyCondition)(int)raw)));
        }
    }
    public readonly record struct Member(ulong ContentId);
    public sealed class PartyState { public Member[] Members = [new Member(1), new Member(0)]; }
    public sealed class WorldState { public PartyState Party = new(); }
    public static class BoundaryExtensions
    {
        public static T BoundSafeAt<T>(this T[] values, int index) => (uint)index < (uint)values.Length ? values[index] : default!;
    }
}
namespace BossMod.Autorotation
{
    // Unused value deserialization; the test exercises real ConditionType and ConditionParam.
    public record class StrategyValue
    {
        public void DeserializeFields(JsonElement _) { }
    }
}
