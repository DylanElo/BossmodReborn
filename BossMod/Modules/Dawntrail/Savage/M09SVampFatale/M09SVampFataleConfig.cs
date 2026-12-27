namespace BossMod.Dawntrail.Savage.M09SVampFatale;

[ConfigKey("encounter.m09svampfatale")]
[ConfigDisplay(Order = 0x140, Parent = typeof(DawntrailConfig))]
public sealed class M09SVampFataleConfig : ConfigNode
{
    public enum AssignmentStrategy { Hector, Game8 }

    [PropertyDisplay("Assignment strategy (Game8: T/M/R/H towers; shared Aetherletting spots)")]
    public AssignmentStrategy Assignments = AssignmentStrategy.Hector;

    public enum WTFDIGStrat
    {
        [PropertyDisplay("Toxic Friends/Hector (NA/EU/OCE)")]
        Toxic,
        [PropertyDisplay("Game8 (JP)")]
        Game8
    }

    [PropertyDisplay("Use WTFDIG strats (wtfdig.info/74/m9s)", tooltip: "Draws your positions and shows hint text for the selected strat. Needs party roles to be assigned.")]
    public bool UseWTFDIG;

    [PropertyDisplay("WTFDIG strat", depends: nameof(UseWTFDIG))]
    public WTFDIGStrat WTFDIGStrategy = WTFDIGStrat.Toxic;

    [PropertyDisplay("Legacy Game8 Ultrasonic lane isolation (opt-in)", tooltip: "Restores pre-merge Game8 SDInvertedCone lane isolation, late cage-spawn completion, and dead-anchor reassignment when UseWTFDIG is disabled.")]
    public bool Game8LegacyUltrasonic = false;

    //[PropertyDisplay("Enable force targetting adds", tooltip: "Prioritizes Deadly Doornail; melee move to flails once puddle is too big")]
    //public bool EnableForcedTarget = false;

    [PropertyDisplay("Show static Aetherletting positions (selected strategy)", tooltip: "If party roles are configured, only show player's spot")]
    public bool ShowStaticAetherletting = false;

    [PropertyDisplay("Enable AI static Aetherletting spread positions (selected strategy)", tooltip: "Will not work unless party roles are configured")]
    public bool EnableStaticAetherlettingPuddle = false;

    [PropertyDisplay("Show Hell In A Cell tower order (North CW, selected strategy)", tooltip: "If party roles are configured, only show own tower")]
    public bool ShowTowerOrder = false;

    [PropertyDisplay("Enable AI Hell In A Cell tower order (North CW, selected strategy)", tooltip: "Will not work unless party roles are configured")]
    public bool EnableTowerOrder = false;

    //[PropertyDisplay("Show Ultrasonic Amp/Spread bait positions (NA / Hector)")]
    //public bool ShowUltrasonicBait = false;

    [PropertyDisplay("Enable AI Undead Deathmatch (LP1 N/W)", tooltip: "Will not work unless party roles are configured")]
    public bool EnableDeathmatch = false;
}
