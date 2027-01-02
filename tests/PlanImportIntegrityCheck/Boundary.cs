using System.Text.Json;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;
using BossMod.Autorotation;
namespace BossMod {
    [AttributeUsage(AttributeTargets.Field)]
    public sealed class PropertyDisplayAttribute(string _) : Attribute {}
    public class Actor { public Class Class; }
    public readonly record struct ActionID(int ID);
    public enum ActionTargets { None }
    public static class ActionQueue { public static class Priority { public const float Medium=100; } }
    public static class Service { public static void Log(string _) {} }
    public static class Ext { public static Span<T> AsSpan<T>(this List<T> list) => CollectionsMarshal.AsSpan(list); }
    public static class Serialization { public static JsonSerializerOptions BuildSerializationOptions()=>new(); }
    public static class BossModuleRegistry {
        public record Info(Type ModuleType);
        public static Info? FindByTypeName(string name)=>name==typeof(Encounter).FullName?new(typeof(Encounter)):null;
    }
    public class Encounter {}
    internal static partial class GeneratedEnumMetadata {
        private static partial void Register(Dictionary<Type, Lazy<EnumMetadata>> metadata) {
            Add<Class>(metadata, raw=>(Class)(byte)raw);
            Add<StrategyTarget>(metadata, raw=>(StrategyTarget)(int)raw);
            Add<StrategyCondition>(metadata, raw=>(StrategyCondition)(int)raw);
        }
        private static void Add<T>(Dictionary<Type,Lazy<EnumMetadata>> m, Func<ulong,T> factory) where T:struct,Enum {
            m.Add(typeof(T),new(()=>new(Enum.GetNames<T>(),Enum.GetValues<T>().Select(v=>Convert.ToUInt64(v)).ToArray(),Enum.GetValues<T>(),null,null,
                v=>Convert.ToUInt64(v),raw=>(Enum)(object)factory(raw))));
        }
    }
}
namespace BossMod.Autorotation {
    using BossMod;
    public interface IRotationModuleHost {}
    public class StrategyModule {}
    public interface IRotationModuleData {}
    public class RotationModuleDefinition {
        public int Order;
        public List<StrategyConfig> Configs = [];
    }
    public class ModuleFixture {}
    public static class RotationModuleRegistry {
        public record Info(RotationModuleDefinition Definition,Func<IRotationModuleHost,Actor,StrategyModule> Builder);
        public static Dictionary<Type,Info> Modules = new() { [typeof(ModuleFixture)] = new(new RotationModuleDefinition {
            Configs = [
                new StrategyConfigTrack(typeof(DayOfWeek),"Track","Track",0) { Options = { new StrategyOption("Automatic",""),new StrategyOption("Force","") } },
                new StrategyConfigFloat("Float","Float",-100,100,0), new StrategyConfigInt("Int","Int",-100,100,0)
            ]
        }, (_,_)=>new()) };
        public static Type? FindType(string name)=>name==typeof(ModuleFixture).FullName?typeof(ModuleFixture):null;
    }
    public static class PlanConverter {
        public sealed class TestSchema { public int CurrentVersion=0, MinSupportedVersion=0; public List<Func<JsonNode?,int,FileInfo,JsonNode?>> Converters=[]; }
        public static TestSchema Schema=new();
    }
}
