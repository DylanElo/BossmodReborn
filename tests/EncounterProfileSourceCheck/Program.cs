using BossMod;
using BossMod.Dawntrail.Ultimate.DMU;

// Compare exact extracted RunGroup and named test against fixed expected
// profile/role state. All fixture inputs and configuration instances are synthetic.
var cfg=Service.Config.Get<DMUConfig>();
var roles=Service.Config.Get<PartyRolesConfig>();
var originalMap=roles.Assignments;
var controls=0; var failures=0;
void Verify(bool ok,string name) { controls++; if(!ok) failures++; Console.WriteLine($"{(ok?"PROFILE_PASS":"PROFILE_FAIL")} {name}"); }
string Profile()=> $"{cfg.UseNAUR}|{cfg.YarnPirenStrategy}|{cfg.YarnPirenSouthAdjust}|{cfg.NAURArrowsStrategy}|{cfg.NAURForsakenStrategy}|{cfg.P1TeleTrouncing}|{cfg.P2Forsaken}|{cfg.P2Trine}";
var initial=Profile();
void Reset() {
    var fresh=new DMUConfig();
    (cfg.UseNAUR,cfg.YarnPirenStrategy,cfg.YarnPirenSouthAdjust,cfg.NAURArrowsStrategy,cfg.NAURForsakenStrategy,cfg.P1TeleTrouncing,cfg.P2Forsaken,cfg.P2Trine)=
        (fresh.UseNAUR,fresh.YarnPirenStrategy,fresh.YarnPirenSouthAdjust,fresh.NAURArrowsStrategy,fresh.NAURForsakenStrategy,fresh.P1TeleTrouncing,fresh.P2Forsaken,fresh.P2Trine);
    roles.Assignments=originalMap; originalMap.Clear();
}
void Alter() {
    cfg.UseNAUR=true;cfg.YarnPirenStrategy=true;cfg.YarnPirenSouthAdjust=true;
    cfg.NAURArrowsStrategy=DMUConfig.NAURArrows.Filipino;
    cfg.NAURForsakenStrategy=DMUConfig.NAURForsaken.SouthAdjust;
    cfg.P1TeleTrouncing=DMUConfig.P1TeleTrouncingStrategy.Static_Freaky;
    cfg.P2Forsaken=DMUConfig.P2ForsakenStrategy.South_Adjust;
    cfg.P2Trine=DMUConfig.P2TrineStrategy.OldTrines;
}
Verify(cfg.P1TeleTrouncing==DMUConfig.P1TeleTrouncingStrategy.Freaky_Arrow&&cfg.P2Forsaken==DMUConfig.P2ForsakenStrategy.Meow_Markerless&&roles.Assignments.Count==0,"native_declared_defaults");
var before=EncounterChecks.FailedGroups;
EncounterChecks.RunProbe("actual teleport strategy default",EncounterChecks.TeleProbe);
Verify(EncounterChecks.FailedGroups==before,"actual_tele_checks_complete");
Verify(Profile()==initial,"actual_tele_group_restores_default");
Reset();
EncounterChecks.RunProbe("actual party setup",EncounterChecks.PartyProbe);
Verify(roles.Assignments.Count==0,"actual_party_setup_no_leak");
Verify(ReferenceEquals(roles.Assignments,originalMap),"role_map_identity_retained");
Reset();
Alter();
var altered=Profile();
before=EncounterChecks.FailedGroups;
EncounterChecks.RunProbe("actual teleport strategy after alternate profile",EncounterChecks.TeleProbe);
Verify(EncounterChecks.FailedGroups==before,"actual_tele_checks_independent_of_prior_profile");
Verify(Profile()==altered,"actual_tele_group_restores_prior_profile");
Reset();
originalMap[9]=PartyRolesConfig.Assignment.R1;
EncounterChecks.RunProbe("outer group",()=>{
    Alter();
    var outer=Profile();
    originalMap.Clear();originalMap[1]=PartyRolesConfig.Assignment.H2;
    EncounterChecks.RunProbe("nested normal",()=>{
        cfg.UseNAUR=false;cfg.YarnPirenStrategy=false;cfg.P2Forsaken=DMUConfig.P2ForsakenStrategy.ForsakenNone;
        EncounterChecks.PartyProbe();
    });
    Verify(Profile()==outer,"nested_normal_restores_profile");
    Verify(originalMap.Count==1&&originalMap.GetValueOrDefault(1ul)==PartyRolesConfig.Assignment.H2,"nested_normal_restores_roles");
    var failBefore=EncounterChecks.FailedGroups;
    using var expectedError=new StringWriter();
    var old=Console.Error;
    try {
        Console.SetError(expectedError);
        EncounterChecks.RunProbe("expected scope sentinel",()=>{
            cfg.UseNAUR=false;cfg.YarnPirenStrategy=false;cfg.YarnPirenSouthAdjust=false;
            cfg.NAURArrowsStrategy=DMUConfig.NAURArrows.MerryGoRound;
            cfg.NAURForsakenStrategy=DMUConfig.NAURForsaken.KroxyRinon;
            cfg.P1TeleTrouncing=DMUConfig.P1TeleTrouncingStrategy.TeleTrouncingNone;
            cfg.P2Forsaken=DMUConfig.P2ForsakenStrategy.ForsakenNone;
            cfg.P2Trine=DMUConfig.P2TrineStrategy.TrineNone;
            roles.Assignments=new(){{3,PartyRolesConfig.Assignment.M1}};
            throw new InvalidOperationException("expected scope sentinel");
        });
    } finally{Console.SetError(old);}
    Verify(EncounterChecks.FailedGroups==failBefore+1&&expectedError.ToString().Contains("GROUP FAILURE expected scope sentinel"),"failure_is_still_counted");
    Verify(Profile()==outer,"nested_exception_restores_profile");
    Verify(ReferenceEquals(roles.Assignments,originalMap)&&originalMap.Count==1&&originalMap.GetValueOrDefault(1ul)==PartyRolesConfig.Assignment.H2,"nested_exception_restores_roles_and_map_identity");
});
Verify(Profile()==initial,"outer_group_restores_default_profile");
Verify(ReferenceEquals(roles.Assignments,originalMap)&&originalMap.Count==1&&originalMap.GetValueOrDefault(9ul)==PartyRolesConfig.Assignment.R1,"outer_group_restores_preexisting_roles");
Verify(ReferenceEquals(cfg,Service.Config.Get<DMUConfig>())&&ReferenceEquals(roles,Service.Config.Get<PartyRolesConfig>()),"shared_node_identity_preserved");
Console.WriteLine($"PROFILE_RUNTIME_BINDING {SourceReceipt.Hashes}");
Console.WriteLine($"PROFILE_SOURCE_CONTROLS {controls-failures}/{controls} passed; {failures} failed; source-fixture only");
return failures==0?0:1;
