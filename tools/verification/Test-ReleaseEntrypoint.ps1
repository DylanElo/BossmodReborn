# Smoke the actual release-check entry point using fake external CLI commands and synthetic files.
# This tests orchestration/fail-closed behavior, not the native DLL or game.
param([Parameter(Mandatory)][ValidateSet('RSR','BMR')][string]$Plugin)
$ErrorActionPreference='Stop'
. "$PSScriptRoot/ReleaseEvidence.ps1"
$testRoot=[IO.Directory]::CreateTempSubdirectory('ffxiv-release-entry-').FullName
$oldGithub=$env:GITHUB_SHA; $oldPin=$env:DALAMUD_ARCHIVE_SHA256; $oldRefType=$env:GITHUB_REF_TYPE; $oldRefName=$env:GITHUB_REF_NAME
$oldAppData=$env:APPDATA
$env:GITHUB_SHA=''; $env:DALAMUD_ARCHIVE_SHA256=''; $env:GITHUB_REF_TYPE='tag'; $env:GITHUB_REF_NAME='1.2.3.4'
$env:APPDATA=(New-Item -ItemType Directory -Path (Join-Path $testRoot 'appdata')).FullName
$null=New-Item -ItemType Directory -Force -Path (Join-Path $env:APPDATA 'XIVLauncher/addon/Hooks/dev')
$repo=(New-Item -ItemType Directory -Path (Join-Path $testRoot 'repo')).FullName
$archive=Join-Path $testRoot 'fake-dalamud.zip'
[IO.File]::WriteAllText($archive,'synthetic toolchain archive')
$script:failureMode=''
$script:toolCalls=[System.Collections.Generic.List[string]]::new()
$global:__ReleaseIntegritySmoke=[pscustomobject]@{plugin=$Plugin;repo=$repo;failureMode='';toolCalls=$script:toolCalls}
$script:completed=0

function dotnet {
    # Function intentionally shadows executable in this test scope only.
    $a=@($args); $global:__ReleaseIntegritySmoke.toolCalls.Add("dotnet $($a -join ' ')")
    $global:LASTEXITCODE=0
    if($a[0] -eq '--version'){return '10.0.404'}
    if($a[0] -eq 'run' -and $global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and 'tests/ForsakenMarkerSourceCheck' -in $a){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        if($mode -eq 'w8-failed'){$global:LASTEXITCODE=7;return}
        if($mode -eq 'w8-skipped'){Write-Output 'SKIP: W8 source fixture not run';return}
        $fake=$global:__ReleaseIntegritySmoke.repo
        $source=(Get-ReleaseFileRecord (Join-Path $fake 'BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs')).sha256.ToLowerInvariant()
        $mask=(Get-ReleaseFileRecord (Join-Path $fake 'BossMod/Util/BitMask.cs')).sha256.ToLowerInvariant()
        $n=0
        foreach($south in 0,1){foreach($support in 0,1){foreach($dps in 4,5){
            for($i=0;$i -lt 4;$i++){for($j=$i+1;$j -lt 4;$j++){
                foreach($shift in 0..7){
                    $n++
                    if($mode -eq 'w8-short' -and $n -eq 384){continue}
                    $case="W8_CASE $south-$support-$dps-$i-$j-$shift 75/75 passed; 0 failed; crossed 0/12"
                    if($mode -eq 'w8-duplicate' -and $n -eq 384){$case='W8_CASE 0-0-4-0-1-0 75/75 passed; 0 failed; crossed 0/12'}
                    Write-Output $case
                }
            }}
        }}}
        if($mode -eq 'w8-stale-binding'){$source='0'*64}
        Write-Output "W8_RUNTIME_BINDING $source $mask"
        Write-Output 'W8_PREFIX_SHA256 9d5ee3b4bbe37d3eb10d8bfd7a383cae5a6cbb9272ef43708d78f697721a74dc'
        if($mode -eq 'w8-wrong-crossed'){Write-Output 'W8_CROSSED accepted 1/4608'}else{Write-Output 'W8_CROSSED accepted 0/4608'}
        Write-Output 'W8_SOURCE_CONTROLS 28800/28800 passed; 0 failed; source-fixture only'
        return
    }
    if($a[0] -eq 'run' -and $global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and 'tests/ForsakenOrderSourceCheck' -in $a){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        if('--held-out-late-observed' -in $a){
            if($mode -eq 'late-failed'){$global:LASTEXITCODE=7;return}
            if($mode -eq 'late-skipped'){Write-Output 'SKIP: observed-boundary fixture omitted';return}
            $fake=$global:__ReleaseIntegritySmoke.repo
            $paths=@('BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs','BossMod/Modules/Dawntrail/Ultimate/DMU/DMUEnums.cs','BossMod/Util/BitMask.cs','BossMod/Util/WPosDir.cs','BossMod/Util/Angle.cs','tests/EncounterDecisionCheck/HistoricalForsaken.cs','tests/EncounterDecisionCheck/historical-forsaken-v1.json')
            $hashes=@($paths|ForEach-Object {(Get-ReleaseFileRecord (Join-Path $fake $_)).sha256.ToLowerInvariant()})
            $lateHash=(Get-ReleaseFileRecord (Join-Path $fake 'tests/ForsakenOrderSourceCheck/held-out-late-v1.json')).sha256.ToLowerInvariant()
            if($mode -eq 'late-stale-binding'){$hashes[0]='0'*64}
            if($mode -eq 'late-copy-mismatch'){$lateHash='0'*64}
            foreach($label in 'observed-w4-boundary','observed-marker-membership','w6-observed-partial-shapes','observed-w8-complete-boundary'){
                if($mode -eq 'late-short' -and $label -eq 'observed-w8-complete-boundary'){continue}
                if($mode -eq 'late-duplicate' -and $label -eq 'observed-w8-complete-boundary'){Write-Output 'LATE_PASS observed-w4-boundary';continue}
                Write-Output "LATE_PASS $label"
            }
            foreach($wave in 5..8){
                foreach($label in 'observed-boundary','observed-tower-orientation','actual-membership','actual-tower-left','actual-tower-right','all-observed-alive','actual-position-left','actual-position-right','ordered-effect-1','ordered-effect-2','observed-target-snapshot'){
                    Write-Output "LATE_PASS w$wave-$label"
                }
                foreach($role in 'MT','OT','H1','H2','M1','M2','R1','R2'){Write-Output "LATE_PASS w$wave-actual-guide-$role"}
            }
            Write-Output "LATE_RUNTIME_BINDING $($hashes -join ' ')"
            Write-Output "LATE_FIXTURE_SHA256 $lateHash"
            if($mode -eq 'late-diagnostic-bleed'){Write-Output 'EXPECTED-RED observed-boundary diagnostic'}
            Write-Output 'LATE_SOURCE_CONTROLS 80/80 passed; 0 failed; observed-boundary fixture only'
            return
        }
        if($mode -eq 'order-failed'){$global:LASTEXITCODE=7;return}
        if($mode -eq 'order-skipped'){Write-Output 'SKIP: order source fixture';return}
        $fake=$global:__ReleaseIntegritySmoke.repo
        $counts=@(7,7,11,14,12,11,10)
        for($i=0;$i -lt $counts.Count;$i++){foreach($j in 1..$counts[$i]){
            Write-Output ('ORDER_PASS history-forsaken-{0:00}-{1}' -f ($i+1),$j)
        }}
        Write-Output 'ORDER_PASS historical_inventory'
        $cases=@('partial-icons','initial-complete-out-of-order','duplicate-same-map-frame','map-arrival-order-side','next-towers-overlap-previous','one-resolution-holds-wave','duplicate-nonzero-receipt-holds','unique-second-resolve-rollover','reused-caster-fresh-sequence','fresh-next-wave-completes','late-known-duplicate-not-next-wave','distinct-effects-without-map-legacy','fresh-module-reuses-receipts')
        foreach($preset in 'priority','south'){foreach($case in $cases){
            if($preset -eq 'south' -and $case -eq $cases[-1]){
                if($mode -eq 'order-short'){continue}
                if($mode -eq 'order-duplicate'){Write-Output "ORDER_PASS priority-$case";continue}
            }
            Write-Output "ORDER_PASS $preset-$case"
        }}
        $paths=@('BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs','BossMod/Modules/Dawntrail/Ultimate/DMU/DMUEnums.cs','BossMod/Util/BitMask.cs','BossMod/Util/WPosDir.cs','BossMod/Util/Angle.cs','tests/EncounterDecisionCheck/HistoricalForsaken.cs','tests/EncounterDecisionCheck/historical-forsaken-v1.json')
        $hashes=@($paths|ForEach-Object {(Get-ReleaseFileRecord (Join-Path $fake $_)).sha256.ToLowerInvariant()})
        $corpus=$hashes[-1]
        if($mode -eq 'order-stale'){$hashes[0]='0'*64}
        if($mode -eq 'order-corpus-mismatch'){$corpus='0'*64}
        Write-Output "ORDER_RUNTIME_BINDING $($hashes -join ' ')"
        Write-Output "ORDER_CORPUS_SHA256 $corpus"
        if($mode -eq 'order-diagnostic-bleed'){Write-Output 'EXPECTED-RED unresolved test'}
        Write-Output 'ORDER_SOURCE_CONTROLS 99/99 passed; 0 failed; source-fixture only'
        return
    }
    if($a[0] -eq 'run' -and $global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and 'tests/EncounterProfileSourceCheck' -in $a){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        if($mode -eq 'profile-source-failed'){$global:LASTEXITCODE=7;return}
        if($mode -eq 'profile-source-skipped'){Write-Output 'SKIP: profile source checks';return}
        $fake=$global:__ReleaseIntegritySmoke.repo
        $labels=@('native_declared_defaults','actual_tele_checks_complete','actual_tele_group_restores_default','actual_party_setup_no_leak','role_map_identity_retained','actual_tele_checks_independent_of_prior_profile','actual_tele_group_restores_prior_profile','nested_normal_restores_profile','nested_normal_restores_roles','failure_is_still_counted','nested_exception_restores_profile','nested_exception_restores_roles_and_map_identity','outer_group_restores_default_profile','outer_group_restores_preexisting_roles','shared_node_identity_preserved')
        $i=0
        foreach($label in $labels){
            $i++
            if($mode -eq 'profile-source-short' -and $i -eq 15){continue}
            if($mode -eq 'profile-source-duplicate' -and $i -eq 15){Write-Output "PROFILE_PASS $($labels[0])"}
            else{Write-Output "PROFILE_PASS $label"}
        }
        $paths=@('BossMod/Modules/Dawntrail/Ultimate/DMU/DMUConfig.cs','BossMod/Config/PartyRolesConfig.cs','tests/EncounterDecisionCheck/EncounterChecks.cs','tests/EncounterDecisionCheck/DMUNavigationChecks.cs','tests/EncounterDecisionCheck/EncounterProfileScope.cs')
        $hashes=@($paths|ForEach-Object {(Get-ReleaseFileRecord (Join-Path $fake $_)).sha256.ToLowerInvariant()})
        if($mode -eq 'profile-source-stale'){$hashes[0]='0'*64}
        Write-Output "PROFILE_RUNTIME_BINDING $($hashes -join ' ')"
        Write-Output 'PROFILE_SOURCE_CONTROLS 15/15 passed; 0 failed; source-fixture only'
        return
    }
    if($a[0] -eq 'run' -and $global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and 'tests/PlanOccurrenceObservationCheck' -in $a){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        if($mode -eq 'occurrence-failed'){$global:LASTEXITCODE=7;return}
        if($mode -eq 'occurrence-skipped'){Write-Output 'SKIP: fixture omitted';return}
        if('--check-wire' -notin $a -or 'tests/PlanOccurrenceObservationCheck/wire-v1' -notin $a){throw 'Missing frozen wire verification argument'}
        $cases=@(Get-Content -LiteralPath "$($global:__ReleaseIntegritySmoke.repo)/tests/PlanOccurrenceObservationCheck/ExpectedCases.txt")
        if($mode -eq 'occurrence-short'){$cases=$cases[0..69]}
        if($mode -eq 'occurrence-duplicate'){$cases[-1]=$cases[0]}
        foreach($case in $cases){Write-Output $case}
        Write-Output 'PASS 71 plan occurrence source and exact wire assertions'
        return
    }
    if($a[0] -eq 'run' -and 'tests/RsrPositionalRecoveryCheck' -in $a){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        $cases=@(Get-Content -LiteralPath "$($global:__ReleaseIntegritySmoke.repo)/tests/RsrPositionalRecoveryCheck/ExpectedCases.txt")
        if($mode -eq 'positional-failed'){$global:LASTEXITCODE=7;return}
        if($mode -eq 'positional-short'){$cases=$cases[0..13]}
        if($mode -eq 'positional-duplicate'){$cases[-1]=$cases[0]}
        foreach($case in $cases){Write-Output $case}
        Write-Output 'RESULT 15 passed / 0 failed'
        return
    }
    if($a[0] -eq 'run' -and 'tests/PlanImportIntegrityCheck' -in $a){
        $count=96
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'import-short'){$count=90}
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'import-summary-only'){Write-Output 'RESULT 96 passed / 0 failed';return}
        foreach($i in (1..$count)){Write-Output "PASS synthetic $i"}
        Write-Output "RESULT $count passed / 0 failed"
        return
    }
    if($a[0] -eq 'run' -and $global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and 'tests/VersionedJsonSchemaCheck' -in $a){
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'schema-failed'){$global:LASTEXITCODE=7;return}
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'schema-skipped'){Write-Output 'SKIP: two Windows mandatory file-sharing publication checks';Write-Output '119/119 assertions passed';return}
        Write-Output 'Checked existing file locked against replacement'
        Write-Output 'Checked legacy file locked after backup publication'
        Write-Output '131/131 assertions passed'
        return
    }
    if($a[0] -eq 'run' -and $global:__ReleaseIntegritySmoke.plugin -eq 'BMR'){
        $bmrArg=@($a | Where-Object {$_ -like '-p:BmrDll=*'})
        if($bmrArg.Count -ne 1){throw 'Expected concrete tested BMR DLL arg'}
        $real=($bmrArg[0] -split '=',2)[1]
        $copy=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/EncounterDecisionCheck/bin/Release/net10.0-windows10.0.26100.0/BossModReborn.dll'
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $copy)
        Copy-Item -LiteralPath $real -Destination $copy -Force
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'stale-copy'){[IO.File]::WriteAllText($copy,'stale copied DLL')}
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'profile-mismatch' -or !(Test-Path -LiteralPath $env:BMR_SQPACK)){Write-Output 'NOTE running without game data (synthetic profile)'}
        Write-Output "SHA256 $((Get-ReleaseFileRecord $real).sha256)"
        Write-Output 'PASS 1 assertions against production encounter code; assembly synthetic'
        Write-Output 'FAILED GROUPS 0'
        return
    }
    if($a[0] -eq 'build'){
        if($a[1] -like '*FightSim*'){$out=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/FightSim/bin/Release/net10.0/FightSim.dll'}
        else{$out=Join-Path $global:__ReleaseIntegritySmoke.repo 'tests/VPRLogReplay/bin/Release/net10.0/VPRLogReplay.dll'}
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $out)
        [IO.File]::WriteAllText($out,'synthetic compiled replay runner')
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'changed-dll' -and $a[0] -eq 'run'){
        [IO.File]::WriteAllText((Join-Path $global:__ReleaseIntegritySmoke.repo 'bin/Release/RotationSolver.dll'),'mutated after checks began')
    }
    if($global:__ReleaseIntegritySmoke.failureMode -eq 'failed-test' -and $a[0] -eq 'run'){$global:LASTEXITCODE=7}
    Write-Output 'synthetic native CLI response'
}
function python {
    $a=@($args); $global:__ReleaseIntegritySmoke.toolCalls.Add("python $($a -join ' ')")
    $global:LASTEXITCODE=0
    if($global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and $a[0] -eq 'tests/ForsakenMarkerSourceCheck/generate.py'){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        if($mode -eq 'w8-generator-skipped'){return}
        $fake=$global:__ReleaseIntegritySmoke.repo
        $relative=@('BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs','BossMod/Util/BitMask.cs','tests/ForsakenMarkerSourceCheck/Generated/ForsakenShapes.cs')
        $generated=Join-Path $fake $relative[-1]
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $generated)
        [IO.File]::WriteAllText($generated,'synthetic current generated binding')
        foreach($path in $relative){
            $digest=(Get-ReleaseFileRecord (Join-Path $fake $path)).sha256.ToLowerInvariant()
            if($mode -eq 'w8-wrong-hash' -and $path -ceq $relative[0]){$digest='0'*64}
            Write-Output "W8_SOURCE_SHA256 $digest $path"
        }
        Write-Output 'W8_SOURCE_GENERATION 2 production files; 1 generated binding'
        return
    }
    if($global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and $a[0] -eq 'tests/ForsakenOrderSourceCheck/generate.py'){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        if($mode -eq 'order-generator-skipped'){return}
        $fake=$global:__ReleaseIntegritySmoke.repo
        $paths=@('BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs','BossMod/Modules/Dawntrail/Ultimate/DMU/DMUEnums.cs','BossMod/Util/BitMask.cs','BossMod/Util/WPosDir.cs','BossMod/Util/Angle.cs','tests/EncounterDecisionCheck/HistoricalForsaken.cs','tests/EncounterDecisionCheck/historical-forsaken-v1.json','tests/ForsakenOrderSourceCheck/Generated/SourceBindings.cs')
        $generated=Join-Path $fake $paths[-1]
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $generated)
        [IO.File]::WriteAllText($generated,'synthetic order generated binding')
        foreach($path in $paths){
            $digest=(Get-ReleaseFileRecord (Join-Path $fake $path)).sha256.ToLowerInvariant()
            if($mode -eq 'order-wrong-hash' -and $path -ceq $paths[0]){$digest='0'*64}
            Write-Output "ORDER_SOURCE_SHA256 $digest $path"
        }
        Write-Output 'ORDER_SOURCE_GENERATION 7 source/fixture files; 1 generated binding'
        return
    }
    if($global:__ReleaseIntegritySmoke.plugin -eq 'BMR' -and $a[0] -eq 'tests/EncounterProfileSourceCheck/generate.py'){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        if($mode -eq 'profile-generator-skipped'){return}
        $fake=$global:__ReleaseIntegritySmoke.repo
        $paths=@('BossMod/Modules/Dawntrail/Ultimate/DMU/DMUConfig.cs','BossMod/Config/PartyRolesConfig.cs','tests/EncounterDecisionCheck/EncounterChecks.cs','tests/EncounterDecisionCheck/DMUNavigationChecks.cs','tests/EncounterDecisionCheck/EncounterProfileScope.cs','tests/EncounterProfileSourceCheck/Generated/SourceBindings.cs')
        $generated=Join-Path $fake $paths[-1]
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $generated)
        [IO.File]::WriteAllText($generated,'synthetic profile generated binding')
        foreach($path in $paths){
            $digest=(Get-ReleaseFileRecord (Join-Path $fake $path)).sha256.ToLowerInvariant()
            if($mode -eq 'profile-wrong-hash' -and $path -ceq $paths[0]){$digest='0'*64}
            Write-Output "PROFILE_SOURCE_SHA256 $digest $path"
        }
        Write-Output 'PROFILE_SOURCE_GENERATION 5 source files; 1 generated binding'
        return
    }
    if('tests/RsrPositionalRecoveryCheck/extract.py' -in $a){
        $mode=$global:__ReleaseIntegritySmoke.failureMode
        $fake=$global:__ReleaseIntegritySmoke.repo
        foreach($path in 'BossMod/Encounters/AIHintsBuilder.cs','BossMod/Integrations/RSR.cs'){
            $digest=(Get-ReleaseFileRecord (Join-Path $fake $path)).sha256.ToLowerInvariant()
            if($mode -eq 'positional-stale-binding'){$digest='0'*64}
            Write-Output "POSITIONAL_SOURCE $digest $path"
        }
        Write-Output 'PASS exact positional consumer and linked RSR source'
        Write-Output 'RESULT 1 passed / 0 failed'
        return
    }
    if('tests/PlanImportIntegrityCheck/extract.py' -in $a){
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'import-wiring-skipped'){Write-Output 'SKIP stale extraction';return}
        Write-Output 'PASS exact production enum and strategy value slices'
        Write-Output 'RESULT 1 passed / 0 failed'
        return
    }
    $ri=[Array]::IndexOf($a,'--report');$si=[Array]::IndexOf($a,'--source-commit')
    if($ri -ge 0 -and $si -ge 0){
        $sha=$a[$si+1]
        if($global:__ReleaseIntegritySmoke.failureMode -eq 'wrong-source'){$sha='0'*40}
        Write-ReleaseJson $a[$ri+1] ([ordered]@{sourceCommit=$sha;differences=@()})
    }
    Write-Output 'synthetic model CLI response'
}
function Assert-Smoke([string]$Name,[bool]$Value){
    if(!$Value){throw "FAIL $Name"}
    $script:completed++;Write-Host "PASS $Name"
}
function Run-Entrypoint {
    param([string]$Case,[bool]$ShouldPass,[string]$Profile='no-game-data',[string]$Sqpack)
    $script:failureMode=$Case;$global:__ReleaseIntegritySmoke.failureMode=$Case
    $ev=Join-Path $testRoot "evidence-$Case-$Profile"
    $script:toolCalls.Clear()
    $failed=$false;$observedError=""
    try{
        if($Plugin -eq 'RSR'){
            & "$repo/tools/verification/Invoke-RotationReleaseChecks.ps1" -DalamudArchive $archive -EvidenceDirectory $ev 6>&1 | Out-Null
        }else{
            & "$repo/tools/verification/Invoke-EncounterReleaseChecks.ps1" -BuildDirectory "$repo/BossMod/bin/Release" -DalamudArchive $archive -EvidenceDirectory $ev -DataProfile $Profile -Sqpack $Sqpack 6>&1 | Out-Null
        }
    }catch{
        $failed=$true;$observedError=$_.Exception.Message;Write-Host "Observed rejection: $observedError"
    }
    Assert-Smoke "$Plugin $Case $Profile expected success=$ShouldPass" ($failed -ne $ShouldPass)
    $expectedErrors=@{
       'wrong-source'='Model report missing or not a green exact-source result'
       'failed-test'='Gate failed: ActionExecutionTimingCheck'
       'changed-dll'='Tested artifact changed: RotationSolver.dll'
       'missing-inventory'='Rotation check inventory changed'
       'stale-copy'='The test loaded a different DLL'
       'missing-data'='Actual game-data profile requires explicit sqpack'
       'profile-mismatch'='Encounter data profile mismatched'
       'schema-failed'='VersionedJsonSchemaCheck failed'
       'schema-skipped'='VersionedJsonSchemaCheck missing complete Windows file-sharing evidence'
       'order-failed'='ForsakenOrderSourceCheck failed'
       'order-skipped'='ForsakenOrderSourceCheck missing complete exact 99-case evidence'
       'order-short'='ForsakenOrderSourceCheck missing complete exact 99-case evidence'
       'order-duplicate'='ForsakenOrderSourceCheck missing complete exact 99-case evidence'
       'order-stale'='ForsakenOrderSourceCheck missing complete exact 99-case evidence'
       'order-corpus-mismatch'='ForsakenOrderSourceCheck missing complete exact 99-case evidence'
       'order-diagnostic-bleed'='ForsakenOrderSourceCheck missing complete exact 99-case evidence'
       'order-generator-skipped'='ForsakenOrderSourceCheck missing complete binding evidence'
       'order-wrong-hash'='ForsakenOrderSourceCheck source binding digest mismatch'
       'late-failed'='ForsakenOrderSourceCheck late observed-boundary check failed'
       'late-skipped'='ForsakenOrderSourceCheck missing exact 80-case observed-boundary evidence'
       'late-short'='ForsakenOrderSourceCheck missing exact 80-case observed-boundary evidence'
       'late-duplicate'='ForsakenOrderSourceCheck missing exact 80-case observed-boundary evidence'
       'late-stale-binding'='ForsakenOrderSourceCheck missing exact 80-case observed-boundary evidence'
       'late-copy-mismatch'='ForsakenOrderSourceCheck missing exact 80-case observed-boundary evidence'
       'late-diagnostic-bleed'='ForsakenOrderSourceCheck missing exact 80-case observed-boundary evidence'


       'w8-failed'='ForsakenMarkerSourceCheck failed'
       'w8-skipped'='ForsakenMarkerSourceCheck missing complete exact 28800-case evidence'
       'w8-short'='ForsakenMarkerSourceCheck incomplete 384-case inventory'
       'w8-duplicate'='ForsakenMarkerSourceCheck unexpected, duplicate, or failed source case'
       'w8-wrong-crossed'='ForsakenMarkerSourceCheck missing complete exact 28800-case evidence'
       'w8-stale-binding'='ForsakenMarkerSourceCheck missing complete exact 28800-case evidence'
       'w8-generator-skipped'='ForsakenMarkerSourceCheck missing complete binding evidence'
       'w8-wrong-hash'='ForsakenMarkerSourceCheck source binding digest mismatch'
       'occurrence-failed'='PlanOccurrenceObservationCheck failed'
       'occurrence-skipped'='PlanOccurrenceObservationCheck missing complete exact source/wire case evidence'
       'occurrence-short'='PlanOccurrenceObservationCheck missing complete exact source/wire case evidence'
       'occurrence-duplicate'='PlanOccurrenceObservationCheck missing complete exact source/wire case evidence'
       'profile-source-failed'='EncounterProfileSourceCheck failed'
       'profile-source-skipped'='EncounterProfileSourceCheck missing complete exact 15-case evidence'
       'profile-source-short'='EncounterProfileSourceCheck missing complete exact 15-case evidence'
       'profile-source-duplicate'='EncounterProfileSourceCheck missing complete exact 15-case evidence'
       'profile-source-stale'='EncounterProfileSourceCheck missing complete exact 15-case evidence'
       'profile-generator-skipped'='EncounterProfileSourceCheck missing complete binding evidence'
       'profile-wrong-hash'='EncounterProfileSourceCheck source binding digest mismatch'

       'positional-failed'='Gate RsrPositionalRecoveryCheck missing complete exact source evidence'
       'positional-short'='Gate RsrPositionalRecoveryCheck missing complete exact source evidence'
       'positional-duplicate'='Gate RsrPositionalRecoveryCheck missing complete exact source evidence'
       'positional-stale-binding'='Gate RsrPositionalBinding missing complete exact source evidence'
       'import-short'='Gate PlanImportIntegrityCheck missing complete exact source evidence'
       'import-summary-only'='Gate PlanImportIntegrityCheck missing complete exact source evidence'
       'import-wiring-skipped'='Gate PlanImportIntegrityWiring missing complete exact source evidence'
    }
    if(!$ShouldPass){Assert-Smoke "$Plugin $Case exact rejection reason" ($observedError.Contains($expectedErrors[$Case]))}
    $manifest=Join-Path $ev 'release-manifest.json'
    Assert-Smoke "$Plugin $Case manifest success only" ((Test-Path -LiteralPath $manifest) -eq $ShouldPass)
    if($ShouldPass){
        $m=Get-Content -LiteralPath $manifest -Raw|ConvertFrom-Json
        Assert-Smoke "$Plugin $Case staged package matches manifest" ((Get-ReleaseFileRecord (Join-Path $ev 'latest.zip')).sha256 -ceq $m.package.sha256)
        $source=Get-ReleaseSource $repo
        Assert-Smoke "$Plugin $Case exact source identity" ($source.commit -ceq $m.source.commit -and $source.tree -ceq $m.source.tree)
        if($Profile -eq 'no-game-data'){
            $expectedProfile=if($Plugin -eq 'RSR'){'offline-native-policy-and-replay-model'}else{'no-game-data'}
            & "$repo/tools/verification/Assert-ReleasePromotion.ps1" -EvidenceDirectory $ev -ExpectedProfile $expectedProfile
            Assert-Smoke "$Plugin final local promotion check (no upload)" $true
            $zipPath=Join-Path $ev 'latest.zip'
            $saved=[IO.File]::ReadAllBytes($zipPath);[IO.File]::WriteAllText($zipPath,'tampered after passing tests')
            $rejected=$false
            try{ & "$repo/tools/verification/Assert-ReleasePromotion.ps1" -EvidenceDirectory $ev -ExpectedProfile $expectedProfile }
            catch{$rejected=$true}
            finally{[IO.File]::WriteAllBytes($zipPath,$saved)}
            Assert-Smoke "$Plugin publication rejects tampered staged ZIP" $rejected
        }
        if($Plugin -eq 'RSR'){
            Assert-Smoke 'RSR complete gate inventory' ($m.gates.Count -eq 38 -and @($script:toolCalls|Where-Object {$_ -like '*--source-commit*'}).Count -eq 3)
        }else{
            $requiredNames=@('EncounterDecisionCheck','test-copy-hash','data-profile','VersionedJsonSchemaCheck','ForsakenMarkerSourceCheck','ForsakenOrderSourceCheck','EncounterProfileSourceCheck','PlanOccurrenceObservationCheck','PlanImportIntegrityWiring','PlanImportIntegrityCheck','RsrPositionalBinding','RsrPositionalRecoveryCheck')
            $actualNames=@($m.gates|ForEach-Object {$_.name})
            Assert-Smoke "BMR explicit $Profile and exact twelve-gate inventory" ($m.profile -ceq $Profile -and $actualNames.Count -eq 12 -and (($actualNames -join '|') -ceq ($requiredNames -join '|')))
            $o=@($m.gates|Where-Object {$_.name -ceq 'ForsakenOrderSourceCheck'})
            Assert-Smoke 'BMR exact Forsaken order source fixture receipt' ($o.Count -eq 1 -and $o[0].profile -ceq 'offline-source-fixture' -and $o[0].assertions -eq 99 -and $o[0].historicalFrames -eq 72 -and $o[0].corpusSha256 -match '^[A-F0-9]{64}$')
            Assert-Smoke 'BMR exact held-out observed-boundary receipt' ($o.Count -eq 1 -and $o[0].lateBoundaryAssertions -eq 80 -and $o[0].lateObservedWaves -eq 4 -and $o[0].lateFixtureSha256 -match '^[A-F0-9]{64}$')
            $w8=@($m.gates|Where-Object {$_.name -ceq 'ForsakenMarkerSourceCheck'})
            Assert-Smoke 'BMR mandatory exact W8 source fixture receipt' ($w8.Count -eq 1 -and $w8[0].profile -ceq 'offline-source-fixture' -and $w8[0].assertions -eq 28800 -and $w8[0].crossedRejected -eq 4608 -and $w8[0].generatedBindingSha256 -match '^[A-F0-9]{64}$')
            Assert-Smoke 'BMR exact plan occurrence source fixture receipt' (@($m.gates|Where-Object {$_.name -ceq 'PlanOccurrenceObservationCheck' -and $_.assertions -eq 71}).Count -eq 1)
            $p=@($m.gates|Where-Object {$_.name -ceq 'EncounterProfileSourceCheck'})
            Assert-Smoke 'BMR exact profile source fixture receipt' ($p.Count -eq 1 -and $p[0].profile -ceq 'offline-source-fixture' -and $p[0].assertions -eq 15 -and $p[0].generatedBindingSha256 -match '^[A-F0-9]{64}$')

            Assert-Smoke 'BMR exact clipboard import source fixture receipts' (@($m.gates|Where-Object {$_.name -ceq 'PlanImportIntegrityCheck' -and $_.expectedChecks -eq 96}).Count -eq 1 -and @($m.gates|Where-Object {$_.name -ceq 'PlanImportIntegrityWiring' -and $_.expectedChecks -eq 1}).Count -eq 1)
        }
    }
}
try{
    $tools=(New-Item -ItemType Directory -Force -Path "$repo/tools/verification").FullName
    Copy-Item -LiteralPath "$PSScriptRoot/ReleaseEvidence.ps1" -Destination $tools
    Copy-Item -LiteralPath "$PSScriptRoot/Assert-ReleasePromotion.ps1" -Destination $tools
    if($Plugin -eq 'RSR'){
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-RotationReleaseChecks.ps1" -Destination $tools
        # Independent inventory intentionally matches pending repository test folders.
        $suiteDirs=@('ActionExecutionTimingCheck','BLMSyncPlusPolicyCheck','BmrTimelineObservationCheck','CommandHandlerCheck',
          'ConfigIpcThreadCheck','CountdownEndCheck','FinalKillCheck','MCHPlanFallbackCheck','MCHSyncPlusPolicyCheck','MCHSyncPolicyCheck',
          'MchWildfireCausalBoundaryCheck','NativeBoundaryCheck','NoCastingStatusWindowCheck','OwnedCommandQueueCheck',
          'PartyBuffListCheck','PlannedMchUtilityWeaveCheck','RangedActionSelectionCheck','RotationConfigLifecycleCheck',
          'SAMActionSelectionCheck','SAMCycleCheck','SAMSyncPlusPolicyCheck','StatusEffectObservationCheck','SyncTrackingCheck',
          'TargetingDecisionCheck','VPRActionSelectionCheck','VPRSyncPlusPolicyCheck','WeaveBudgetCheck','FightSim','VPRLogReplay')
        foreach($d in $suiteDirs){$null=New-Item -ItemType Directory -Force -Path "$repo/tests/$d"}
        $bin=(New-Item -ItemType Directory -Force -Path "$repo/bin/Release").FullName
        $names=@('ECommons.dll','RebornMaterial.dll','RotationSolver.deps.json','RotationSolver.dll','RotationSolver.json')
    } else {
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-EncounterReleaseChecks.ps1" -Destination $tools
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-ForsakenMarkerSourceGate.ps1" -Destination $tools
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-ForsakenOrderSourceGate.ps1" -Destination $tools
        $late=Join-Path $repo 'tests/ForsakenOrderSourceCheck/held-out-late-v1.json'
        $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $late)
        [IO.File]::WriteAllText($late,'synthetic held-out fixture; actual helper tested separately')

        foreach($sourcePath in @('BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs','BossMod/Modules/Dawntrail/Ultimate/DMU/DMUEnums.cs','BossMod/Util/BitMask.cs','BossMod/Util/WPosDir.cs','BossMod/Util/Angle.cs','tests/EncounterDecisionCheck/HistoricalForsaken.cs','tests/EncounterDecisionCheck/historical-forsaken-v1.json')){
            $source=Join-Path $repo $sourcePath
            $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $source)
            [IO.File]::WriteAllText($source,"synthetic $sourcePath")
        }
        foreach($sourcePath in @('BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs','BossMod/Util/BitMask.cs')){
            $source=Join-Path $repo $sourcePath
            $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $source)
            [IO.File]::WriteAllText($source,"synthetic $sourcePath")
        }
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-EncounterProfileSourceGate.ps1" -Destination $tools
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-PlanOccurrenceSourceGate.ps1" -Destination $tools
        $null=New-Item -ItemType Directory -Force -Path "$repo/tests/PlanOccurrenceObservationCheck"
        Copy-Item -LiteralPath "$PSScriptRoot/../../tests/PlanOccurrenceObservationCheck/ExpectedCases.txt" -Destination "$repo/tests/PlanOccurrenceObservationCheck"
        $null=New-Item -ItemType Directory -Force -Path "$repo/tests/RsrPositionalRecoveryCheck"
        Copy-Item -LiteralPath "$PSScriptRoot/../../tests/RsrPositionalRecoveryCheck/ExpectedCases.txt" -Destination "$repo/tests/RsrPositionalRecoveryCheck"
        foreach($sourcePath in 'BossMod/Encounters/AIHintsBuilder.cs','BossMod/Integrations/RSR.cs'){
            $source=Join-Path $repo $sourcePath
            $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $source)
            [IO.File]::WriteAllText($source,"synthetic $sourcePath")
        }
        foreach($sourcePath in @('BossMod/Modules/Dawntrail/Ultimate/DMU/DMUConfig.cs','BossMod/Config/PartyRolesConfig.cs','tests/EncounterDecisionCheck/EncounterChecks.cs','tests/EncounterDecisionCheck/DMUNavigationChecks.cs','tests/EncounterDecisionCheck/EncounterProfileScope.cs')){
            $source=Join-Path $repo $sourcePath
            $null=New-Item -ItemType Directory -Force -Path (Split-Path -Parent $source)
            [IO.File]::WriteAllText($source,"synthetic $sourcePath")
        }

        $bin=(New-Item -ItemType Directory -Force -Path "$repo/BossMod/bin/Release").FullName
        $names=@('BossModReborn.dll','BossModReborn.json','BossModReborn.pdb','RebornMaterial.dll')
    }
    $null=& git -C $repo init -q
    if($LASTEXITCODE -ne 0){throw 'Synthetic git init failed'}
    $null=& git -C $repo add tools
    if($Plugin -eq "BMR"){$null=& git -C $repo add tests}
    if($LASTEXITCODE -ne 0){throw 'Synthetic git add failed'}
    $null=& git -C $repo -c user.name=fixture -c user.email=fixture@example.invalid commit -qm fixture
    if($LASTEXITCODE -ne 0){throw 'Synthetic git commit failed'}
    foreach($name in $names){[IO.File]::WriteAllText((Join-Path $bin $name),"synthetic $name")}
    if($Plugin -eq 'RSR'){
        $zdir=(New-Item -ItemType Directory -Force -Path "$bin/RotationSolver").FullName
        Compress-Archive -LiteralPath @($names|ForEach-Object {Join-Path $bin $_}) -DestinationPath "$zdir/latest.zip"
        Run-Entrypoint 'intact' $true
        Run-Entrypoint 'wrong-source' $false
        Run-Entrypoint 'failed-test' $false
        # Last case mutates input bytes; no further success run on changed files.
        Run-Entrypoint 'changed-dll' $false
        Remove-Item -LiteralPath "$repo/tests/ActionExecutionTimingCheck"
        Run-Entrypoint 'missing-inventory' $false
    }else{
        Run-Entrypoint 'intact' $true
        Run-Entrypoint 'stale-copy' $false
        Run-Entrypoint 'schema-failed' $false
        Run-Entrypoint 'schema-skipped' $false
        Run-Entrypoint 'w8-generator-skipped' $false
        Run-Entrypoint 'w8-wrong-hash' $false
        Run-Entrypoint 'w8-failed' $false
        Run-Entrypoint 'w8-skipped' $false
        Run-Entrypoint 'w8-short' $false
        Run-Entrypoint 'w8-duplicate' $false
        Run-Entrypoint 'w8-wrong-crossed' $false
        Run-Entrypoint 'w8-stale-binding' $false

        Run-Entrypoint 'order-generator-skipped' $false
        Run-Entrypoint 'order-wrong-hash' $false
        Run-Entrypoint 'order-failed' $false
        Run-Entrypoint 'order-skipped' $false
        Run-Entrypoint 'order-short' $false
        Run-Entrypoint 'order-duplicate' $false
        Run-Entrypoint 'order-stale' $false
        Run-Entrypoint 'order-corpus-mismatch' $false
        Run-Entrypoint 'order-diagnostic-bleed' $false
        Run-Entrypoint 'late-failed' $false
        Run-Entrypoint 'late-skipped' $false
        Run-Entrypoint 'late-short' $false
        Run-Entrypoint 'late-duplicate' $false
        Run-Entrypoint 'late-stale-binding' $false
        Run-Entrypoint 'late-copy-mismatch' $false
        Run-Entrypoint 'late-diagnostic-bleed' $false


        Run-Entrypoint 'profile-generator-skipped' $false
        Run-Entrypoint 'profile-wrong-hash' $false
        Run-Entrypoint 'profile-source-failed' $false
        Run-Entrypoint 'profile-source-skipped' $false
        Run-Entrypoint 'profile-source-short' $false
        Run-Entrypoint 'profile-source-duplicate' $false
        Run-Entrypoint 'profile-source-stale' $false

        Run-Entrypoint 'occurrence-failed' $false
        Run-Entrypoint 'occurrence-skipped' $false
        Run-Entrypoint 'occurrence-short' $false
        Run-Entrypoint 'occurrence-duplicate' $false
        Run-Entrypoint 'positional-failed' $false
        Run-Entrypoint 'positional-short' $false
        Run-Entrypoint 'positional-duplicate' $false
        Run-Entrypoint 'positional-stale-binding' $false
        Run-Entrypoint 'import-short' $false
        Run-Entrypoint 'import-summary-only' $false
        Run-Entrypoint 'import-wiring-skipped' $false
        Run-Entrypoint 'missing-data' $false 'actual-game-data'
        $sq=(New-Item -ItemType Directory -Force -Path "$testRoot/fake-sqpack").FullName
        $null=New-Item -ItemType Directory -Force -Path "$sq/ffxiv"
        [IO.File]::WriteAllText("$sq/ffxiv/000000.win32.index",'synthetic index')
        Run-Entrypoint 'intact' $true 'actual-game-data' $sq
        Run-Entrypoint 'profile-mismatch' $false 'actual-game-data' $sq
    }
    Write-Host "RESULT $script:completed entry point checks passed (synthetic tool commands, not native game verification)"
}finally{
    $env:GITHUB_SHA=$oldGithub; $env:DALAMUD_ARCHIVE_SHA256=$oldPin; $env:APPDATA=$oldAppData; $env:GITHUB_REF_TYPE=$oldRefType; $env:GITHUB_REF_NAME=$oldRefName
    Remove-Variable -Name __ReleaseIntegritySmoke -Scope Global -ErrorAction SilentlyContinue
    $resolved=[IO.Path]::GetFullPath($testRoot)
    $parent=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
    if($resolved.StartsWith($parent,[StringComparison]::OrdinalIgnoreCase) -and
       [IO.Path]::GetFileName($resolved).StartsWith('ffxiv-release-entry-',[StringComparison]::Ordinal)){
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }else{throw 'Unsafe temp cleanup target'}
}
