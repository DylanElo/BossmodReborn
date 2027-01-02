# E04 test-harness profile isolation, not a runtime game test.
param([Parameter(Mandatory)][string]$RepoRoot,[Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"
$root=(Resolve-Path -LiteralPath $RepoRoot).Path
$log=Join-Path $EvidenceDirectory 'EncounterProfileSourceCheck.log'
$null=New-Item -ItemType File -Path $log
$paths=@('BossMod/Modules/Dawntrail/Ultimate/DMU/DMUConfig.cs',
    'BossMod/Config/PartyRolesConfig.cs','tests/EncounterDecisionCheck/EncounterChecks.cs',
    'tests/EncounterDecisionCheck/DMUNavigationChecks.cs','tests/EncounterDecisionCheck/EncounterProfileScope.cs',
    'tests/EncounterProfileSourceCheck/Generated/SourceBindings.cs')
$labels=@('native_declared_defaults','actual_tele_checks_complete','actual_tele_group_restores_default',
    'actual_party_setup_no_leak','role_map_identity_retained','actual_tele_checks_independent_of_prior_profile',
    'actual_tele_group_restores_prior_profile','nested_normal_restores_profile','nested_normal_restores_roles',
    'failure_is_still_counted','nested_exception_restores_profile','nested_exception_restores_roles_and_map_identity',
    'outer_group_restores_default_profile','outer_group_restores_preexisting_roles','shared_node_identity_preserved')
Push-Location $root
try{
    $binding=Join-Path $root $paths[-1]
    if(Test-Path -LiteralPath $binding){Remove-Item -LiteralPath $binding}
    & python tests/EncounterProfileSourceCheck/generate.py 2>&1 | Tee-Object -FilePath $log | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "EncounterProfileSourceCheck generation failed (exit $code)"}
    $generation=@(Get-Content -LiteralPath $log)
    $sourceLines=@($generation|Where-Object {$_ -clike 'PROFILE_SOURCE_SHA256 *'})
    if($sourceLines.Count -ne $paths.Count -or
       @($generation|Where-Object {$_ -ceq 'PROFILE_SOURCE_GENERATION 5 source files; 1 generated binding'}).Count -ne 1){
        throw 'EncounterProfileSourceCheck missing complete binding evidence'
    }
    $records=[System.Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($line in $sourceLines){
        if($line -cnotmatch '^PROFILE_SOURCE_SHA256 ([0-9a-f]{64}) (.+)$'){throw 'EncounterProfileSourceCheck malformed source hash'}
        $hash=$Matches[1].ToUpperInvariant(); $relative=$Matches[2]
        if($relative -cnotin $paths -or !$records.TryAdd($relative,$hash)){throw 'EncounterProfileSourceCheck unexpected/duplicate source hash'}
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $hash){throw 'EncounterProfileSourceCheck source binding digest mismatch'}
    }
    & dotnet run --project tests/EncounterProfileSourceCheck -c Release 2>&1 | Tee-Object -FilePath $log -Append | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "EncounterProfileSourceCheck failed (exit $code)"}
    $lines=@(Get-Content -LiteralPath $log | Select-Object -Skip $generation.Count)
    $passes=@($lines|Where-Object {$_ -clike 'PROFILE_PASS *'})
    $compiled='PROFILE_RUNTIME_BINDING '+(($paths[0..4]|ForEach-Object {$records[$_].ToLowerInvariant()}) -join ' ')
    if($passes.Count -ne 15 -or @($passes|Sort-Object -Unique).Count -ne 15 -or
       @($lines|Where-Object {$_ -clike 'PROFILE_SOURCE_CONTROLS *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq 'PROFILE_SOURCE_CONTROLS 15/15 passed; 0 failed; source-fixture only'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -clike 'PROFILE_RUNTIME_BINDING *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq $compiled}).Count -ne 1 -or
       @($lines|Where-Object {$_ -match '^(FAIL|PROFILE_FAIL|GROUP FAILURE|SKIP|EXPECTED-RED)'}).Count -ne 0){
        throw 'EncounterProfileSourceCheck missing complete exact 15-case evidence'
    }
    foreach($label in $labels){if(@($passes|Where-Object {$_ -ceq "PROFILE_PASS $label"}).Count -ne 1){throw 'EncounterProfileSourceCheck unexpected named case'}}
    foreach($relative in $paths){
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $records[$relative]){
            throw 'EncounterProfileSourceCheck source binding changed during test'
        }
    }
    [ordered]@{name='EncounterProfileSourceCheck';exitCode=0;log=(Get-ReleaseFileRecord $log);assertions=15;profile='offline-source-fixture';generatedBindingSha256=$records[$paths[-1]]}
}finally{Pop-Location}
