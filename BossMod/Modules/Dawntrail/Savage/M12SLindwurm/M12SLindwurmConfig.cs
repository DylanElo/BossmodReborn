namespace BossMod.Dawntrail.Savage.M12SLindwurm;

[ConfigKey("encounter.m12slindwurm", Version = 3, Former = ["encounter.m12s2lindwurm"])]
[ConfigDisplay(Order = 0x170, Parent = typeof(DawntrailConfig))]
public sealed class M12SLindwurmConfig : ConfigNode
{
    public enum WTFDIGStrat
    {
        [PropertyDisplay("Modified (NA)")]
        Modified,
        [PropertyDisplay("Caro/Zenith (EU)")]
        Caro
    }

    public enum WTFDIGMortal
    {
        [PropertyDisplay("Default for the selected strat")]
        Default,
        [PropertyDisplay("Roles (supports on the purple orb side)")]
        Roles,
        [PropertyDisplay("Toxic Friends (conga priority)")]
        Toxic
    }

    public enum WTFDIGReplication1
    {
        [PropertyDisplay("Default for the selected strat")]
        Default,
        [PropertyDisplay("DN")]
        DN,
        [PropertyDisplay("Clone Relative")]
        CloneRelative,
        [PropertyDisplay("Caro/Zenith")]
        Caro,
        [PropertyDisplay("Static")]
        Static,
        [PropertyDisplay("Banana Codex")]
        BananaCodex
    }

    public enum WTFDIGReplication2
    {
        [PropertyDisplay("Default for the selected strat")]
        Default,
        [PropertyDisplay("Clone Zone/Caro")]
        CloneZone,
        [PropertyDisplay("Banana Codex (west = north)")]
        BananaCodex,
        [PropertyDisplay("DN (no longer listed on WTFDIG)")]
        DN,

        [PropertyDisplay("Ushiko (JP, B marker/east = north)")]
        Ushiko
    }

    public enum IdyllicStrategy
    {
        [PropertyDisplay("Default for the selected strat")]
        Default,
        [PropertyDisplay("DN")]
        DN,
        [PropertyDisplay("DN Uptime")]
        DNUptime,
        [PropertyDisplay("DN + Cozy Clone")]
        Cozy,
        [PropertyDisplay("Caro")]
        Caro,
        [PropertyDisplay("Caro Uptime (Hector)")]
        CaroUptime,
        [PropertyDisplay("Emergency Meeting")]
        EmergencyMeeting
    }

    public enum Replication1Strategy
    {
        [PropertyDisplay("Clone Relative")]
        CloneRelative,
        [PropertyDisplay("DN")]
        DN,
        [PropertyDisplay("Static")]
        Static,
        [PropertyDisplay("Caro/Zenith")]
        Caro,
        [PropertyDisplay("Banana Codex")]
        BananaCodex
    }

    public readonly struct Replication1Effective(Replication1Strategy strat)
    {
        public Replication1Strategy Strategy { get; } = strat;

        public bool IsCloneRelative => Strategy == Replication1Strategy.CloneRelative;
        public bool IsDN => Strategy == Replication1Strategy.DN;
        public bool IsStatic => Strategy == Replication1Strategy.Static;
        public bool IsCaro => Strategy == Replication1Strategy.Caro;
        public bool IsBananaCodex => Strategy == Replication1Strategy.BananaCodex;
    }

    [PropertyDisplay("Use WTFDIG P1 strats", tooltip: "Opt in to phase 1 WTFDIG position hints. Needs your party role to be assigned.")]
    public bool UseWTFDIG;

    [PropertyDisplay("Use WTFDIG P2 strats", tooltip: "Opt in to phase 2 WTFDIG position hints independently of phase 1. Needs your party role to be assigned.")]
    public bool UseP2WTFDIG;

    [PropertyDisplay("WTFDIG strat")]
    public WTFDIGStrat WTFDIGStrategy = WTFDIGStrat.Modified;

    [PropertyDisplay("WTFDIG P1 Mortal Slayer", depends: nameof(UseWTFDIG))]
    public WTFDIGMortal WTFDIGMortalSlayer = WTFDIGMortal.Default;

    [PropertyDisplay("WTFDIG P2 Replication 1", depends: nameof(UseP2WTFDIG))]
    public WTFDIGReplication1 WTFDIGReplication1Strategy = WTFDIGReplication1.Default;

    [PropertyDisplay("WTFDIG P2 Replication 2", depends: nameof(UseP2WTFDIG))]
    public WTFDIGReplication2 WTFDIGReplication2Strategy = WTFDIGReplication2.Default;

    [PropertyDisplay("WTFDIG P2 Idyllic Dream", depends: nameof(UseP2WTFDIG))]
    public IdyllicStrategy WTFDIGIdyllic = IdyllicStrategy.Default;

    [PropertyDisplay("P2 Replication 1 strategy", separator: true)]
    public Replication1Strategy Rep1Strategy = Replication1Strategy.CloneRelative;

    [PropertyDisplay("P2 Replication 2 strategy")]
    public Replication2Strategy Rep2Strategy = Replication2Strategy.DN;

    [PropertyDisplay("P2 Replication 3: clockspot → mechanic roles")]
    [GroupDetails(["N", "NE", "E", "SE", "S", "SW", "W", "NW"])]
    public Replication3Role[] Rep3Roles =
    [
        Replication3Role.Stack1,
        Replication3Role.Stack2,
        Replication3Role.Stack3,
        Replication3Role.Stack4,
        Replication3Role.Defam1,
        Replication3Role.Defam2,
        Replication3Role.Defam3,
        Replication3Role.Defam4
    ];

    [PropertyDisplay("Attempt to adjust Idyllic Dream tower logic to mistakes")]
    public bool IdyllicDreamAdjustToMistakes = true;

    [PropertyDisplay("Show Lindwurm's Portent positional hints based on towers taken")]
    public bool ShowLindwurmsPortentHints = true;

    public WTFDIGMortal Mortal => WTFDIGMortalSlayer != WTFDIGMortal.Default ? WTFDIGMortalSlayer : WTFDIGStrategy == WTFDIGStrat.Caro ? WTFDIGMortal.Toxic : WTFDIGMortal.Roles;

    public Replication1Strategy Replication1 => !UseP2WTFDIG ? Rep1Strategy : WTFDIGReplication1Strategy switch
    {
        WTFDIGReplication1.DN => Replication1Strategy.DN,
        WTFDIGReplication1.CloneRelative => Replication1Strategy.CloneRelative,
        WTFDIGReplication1.Caro => Replication1Strategy.Caro,
        WTFDIGReplication1.Static => Replication1Strategy.Static,
        WTFDIGReplication1.BananaCodex => Replication1Strategy.BananaCodex,
        _ => WTFDIGStrategy == WTFDIGStrat.Caro ? Replication1Strategy.Static : Replication1Strategy.DN
    };

    public Replication2Strategy Replication2 => !UseP2WTFDIG ? Rep2Strategy : WTFDIGReplication2Strategy switch
    {
        WTFDIGReplication2.BananaCodex => Replication2Strategy.BananaCodex,
        WTFDIGReplication2.DN => Replication2Strategy.DN,
        WTFDIGReplication2.Ushiko => Replication2Strategy.Ushiko,
        WTFDIGReplication2.CloneZone => Replication2Strategy.CloneZone,
        _ => Rep2Strategy == Replication2Strategy.Ushiko ? Replication2Strategy.Ushiko : Replication2Strategy.CloneZone
    };

    public IdyllicStrategy Idyllic => WTFDIGIdyllic != IdyllicStrategy.Default ? WTFDIGIdyllic : WTFDIGStrategy == WTFDIGStrat.Caro ? IdyllicStrategy.CaroUptime : IdyllicStrategy.DN;

    public override bool IsFieldEnabled(string fieldName) => fieldName switch
    {
        nameof(WTFDIGStrategy) => UseWTFDIG || UseP2WTFDIG,
        nameof(Rep1Strategy) or nameof(Rep2Strategy) or nameof(ShowLindwurmsPortentHints) => !UseP2WTFDIG,
        _ => true
    };

    public Replication1Effective GetReplication1() => new(Replication1);

    public Replication2Effective GetReplication2() => Replication2Effective.FromPreset(Replication2 switch
    {
        Replication2Strategy.BananaCodex => Replication2Presets.BC,
        Replication2Strategy.Ushiko => Replication2Presets.Ushiko,
        _ => Replication2Presets.DN
    });

    public Replication3Effective GetReplication3() => new(!UseP2WTFDIG ? Rep3Roles : Idyllic is IdyllicStrategy.Caro or IdyllicStrategy.CaroUptime ? Replication3Presets.Caro : Replication3Presets.DN);
}
