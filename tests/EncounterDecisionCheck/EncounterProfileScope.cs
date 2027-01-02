using BossMod;
using BossMod.Dawntrail.Ultimate.DMU;

// Offline test scope only. Do not replace Service.Config or its nodes:
// encounter components hold static references to these objects.
internal sealed class EncounterProfileScope : IDisposable
{
    private readonly DMUConfig _dmu = Service.Config.Get<DMUConfig>();
    private readonly PartyRolesConfig _roles = Service.Config.Get<PartyRolesConfig>();
    private readonly (bool NAUR, bool Yarn, bool South, DMUConfig.NAURArrows Arrows,
        DMUConfig.NAURForsaken NAURForsaken, DMUConfig.P1TeleTrouncingStrategy Tele,
        DMUConfig.P2ForsakenStrategy Forsaken, DMUConfig.P2TrineStrategy Trine) _profile;
    private readonly Dictionary<ulong, PartyRolesConfig.Assignment> _roleMap;
    private readonly KeyValuePair<ulong, PartyRolesConfig.Assignment>[] _assignments;
    private bool _disposed;

    internal EncounterProfileScope()
    {
        _profile = (_dmu.UseNAUR, _dmu.YarnPirenStrategy, _dmu.YarnPirenSouthAdjust, _dmu.NAURArrowsStrategy,
            _dmu.NAURForsakenStrategy, _dmu.P1TeleTrouncing, _dmu.P2Forsaken, _dmu.P2Trine);
        _roleMap = _roles.Assignments;
        _assignments = _roleMap.ToArray();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        (_dmu.UseNAUR, _dmu.YarnPirenStrategy, _dmu.YarnPirenSouthAdjust, _dmu.NAURArrowsStrategy,
            _dmu.NAURForsakenStrategy, _dmu.P1TeleTrouncing, _dmu.P2Forsaken, _dmu.P2Trine) = _profile;
        _roles.Assignments = _roleMap;
        _roleMap.Clear();
        foreach (var (contentId, role) in _assignments)
            _roleMap.Add(contentId, role);
        if (!ReferenceEquals(_dmu, Service.Config.Get<DMUConfig>()) || !ReferenceEquals(_roles, Service.Config.Get<PartyRolesConfig>()))
            throw new InvalidOperationException("Encounter profile test replaced shared config node");
    }

    // Set explicitly for checks evaluating individual native teleport options:
    // a prior Yarn/NAUR profile changes the effective option.
    internal static void UseIndividualDmuStrategy()
    {
        var cfg = Service.Config.Get<DMUConfig>();
        cfg.UseNAUR = false;
        cfg.YarnPirenStrategy = false;
        cfg.YarnPirenSouthAdjust = false;
    }
}
