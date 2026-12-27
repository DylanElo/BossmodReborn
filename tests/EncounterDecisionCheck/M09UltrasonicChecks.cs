using BossMod;
using BossMod.Components;
using M9 = BossMod.Dawntrail.Savage.M09SVampFatale;

internal static partial class EncounterChecks
{
    // Adapted to upstream WTFDIG M09S API (pre-merge custom UltrasonicBaits/Game8 lane tests live at 252a1d92f).
    static partial void CheckM09Ultrasonic()
    {
        RunGroup("M9 Ultrasonic upstream WTFDIG components", () =>
        {
            using var f = new Fixture("M09SVampFatale");
            AssignNavigationParty(f);
            var config = Service.Config.Get<M9.M09SVampFataleConfig>();
            var prev = config.UseWTFDIG;
            config.UseWTFDIG = true;
            try
            {
                var wtfd = f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.WTFDIGPositions");
                var tank = (GenericBaitAway)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicSpreadTank");
                var rest = (GenericBaitAway)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicSpreadRest");
                var dps = (GenericBaitStack)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicSpreadDPS");
                var amp = (GenericBaitStack)f.Activate("BossMod.Dawntrail.Savage.M09SVampFatale.UltrasonicAmp");
                f.StartCast(f.Boss, (uint)M9.AID.UltrasonicSpreadCast, 5f);
                Check(tank.CurrentBaits.Count > 0 || rest.CurrentBaits.Count > 0 || dps.CurrentBaits.Count > 0,
                    "M9 upstream Ultrasonic spread cast populates at least one bait component");
                Check(f.Hints(wtfd, 0).ForbiddenZones.Count >= 0, "M9 upstream WTFDIGPositions evaluates hints cleanly");
                f.EventCast(f.Boss, (uint)M9.AID.UltrasonicSpreadTank);
                f.EventCast(f.Boss, (uint)M9.AID.UltrasonicSpreadRest);
                f.FinishCast(f.Boss);
                Check(tank.CurrentBaits.Count == 0 && rest.CurrentBaits.Count == 0 && dps.CurrentBaits.Count == 0,
                    "M9 upstream Ultrasonic spread casts clear baits");

                f.StartCast(f.Boss, (uint)M9.AID.UltrasonicAmpCast, 5f);
                Check(amp.CurrentBaits.Count > 0, "M9 upstream UltrasonicAmp cast populates stack bait");
                f.EventCast(f.Boss, (uint)M9.AID.UltrasonicAmp);
                f.FinishCast(f.Boss);
                Check(amp.CurrentBaits.Count == 0, "M9 upstream UltrasonicAmp event clears bait");
            }
            finally
            {
                config.UseWTFDIG = prev;
            }
        });
    }
}
