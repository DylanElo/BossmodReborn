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
            $requiredNames=@('EncounterDecisionCheck','test-copy-hash','data-profile','VersionedJsonSchemaCheck','EncounterProfileSourceCheck','PlanOccurrenceObservationCheck')
            $actualNames=@($m.gates|ForEach-Object {$_.name})
            Assert-Smoke "BMR explicit $Profile and exact six-gate inventory" ($m.profile -ceq $Profile -and $actualNames.Count -eq 6 -and (($actualNames -join '|') -ceq ($requiredNames -join '|')))
            Assert-Smoke 'BMR exact plan occurrence source fixture receipt' (@($m.gates|Where-Object {$_.name -ceq 'PlanOccurrenceObservationCheck' -and $_.assertions -eq 71}).Count -eq 1)
            $p=@($m.gates|Where-Object {$_.name -ceq 'EncounterProfileSourceCheck'})
            Assert-Smoke 'BMR exact profile source fixture receipt' ($p.Count -eq 1 -and $p[0].profile -ceq 'offline-source-fixture' -and $p[0].assertions -eq 15 -and $p[0].generatedBindingSha256 -match '^[A-F0-9]{64}$')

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
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-EncounterProfileSourceGate.ps1" -Destination $tools
        Copy-Item -LiteralPath "$PSScriptRoot/Invoke-PlanOccurrenceSourceGate.ps1" -Destination $tools
        $null=New-Item -ItemType Directory -Force -Path "$repo/tests/PlanOccurrenceObservationCheck"
        Copy-Item -LiteralPath "$PSScriptRoot/../../tests/PlanOccurrenceObservationCheck/ExpectedCases.txt" -Destination "$repo/tests/PlanOccurrenceObservationCheck"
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
