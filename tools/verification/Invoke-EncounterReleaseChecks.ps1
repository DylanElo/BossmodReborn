[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BuildDirectory,
    [Parameter(Mandatory)][string]$DalamudArchive,
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][ValidateSet('no-game-data','actual-game-data')][string]$DataProfile,
    [string]$Sqpack
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"
$root=(Resolve-Path "$PSScriptRoot/../..").Path
$dir=(Resolve-Path -LiteralPath $BuildDirectory).Path
$dll=Join-Path $dir 'BossModReborn.dll'
$dalamudDir=Join-Path $env:APPDATA 'XIVLauncher/addon/Hooks/dev'
$required=@('EncounterDecisionCheck','test-copy-hash','data-profile','VersionedJsonSchemaCheck',
    'PlanEditRecoveryCheck','PlanEditCallerWiring','PlanRecoveryAdmissionCheck','PlanRecoveryCallerWiring',
    'PlanMembershipTransactionCheck','PlanMembershipCallerWiring','PlanCombinedRecoveryCheck','PlanCombinedCallerWiring',
    'PlanRecoveryInspectorCheck','PlanCombinedRecoveryInspectorCheck','PlanRecoveryAuthorityTimelineWiring','PlanRecoveryAuthorityCheck',
    'WorldEventDispatchCheck','WorldEventSourceSlices','WorldEventWiring')
$mandatory=@('BossModReborn.dll','BossModReborn.json','BossModReborn.pdb','RebornMaterial.dll')
# Preserve existing release payload allowlist; fail if a required file is absent.
$names=@(Get-ChildItem -LiteralPath $dir -File |
    Where-Object { $_.Name -like 'BossModReborn.*' -or $_.Name -in 'RebornMaterial.dll','PInvoke.User32.dll' } |
    Select-Object -ExpandProperty Name)
foreach($name in $mandatory){
    if($name -cnotin $names){throw "Required BossMod release artifact missing: $name"}
}
if ((Test-Path -LiteralPath $EvidenceDirectory) -and @(Get-ChildItem -LiteralPath $EvidenceDirectory -Force).Count) {
    throw 'Evidence directory must be empty'
}
$evidence=(New-Item -ItemType Directory -Force -Path $EvidenceDirectory).FullName
$gateReceipt=Join-Path $evidence 'gate-receipt.json'
$results=[System.Collections.Generic.List[object]]::new()
$oldSqpack=$env:BMR_SQPACK
$oldDependencies=$env:BMR_DEPENDENCIES
try{
    if($DataProfile -eq 'actual-game-data'){
        if(!$Sqpack -or !(Test-Path -LiteralPath (Join-Path $Sqpack 'ffxiv/000000.win32.index') -PathType Leaf)){
            throw 'Actual game-data profile requires explicit sqpack directory containing ffxiv/000000.win32.index'
        }
        $env:BMR_SQPACK=(Resolve-Path -LiteralPath $Sqpack).Path
    }else{
        if($Sqpack){throw 'Do not supply Sqpack in no-game-data profile'}
        $env:BMR_SQPACK=Join-Path $evidence '__deliberately_missing_sqpack__'
        if(Test-Path -LiteralPath $env:BMR_SQPACK){throw 'No-game-data sentinel unexpectedly exists'}
    }
    $env:BMR_DEPENDENCIES=(Resolve-Path -LiteralPath $dalamudDir).Path
    Push-Location $root
    try{
        $snapshot=New-ReleaseSnapshot $root $dir $names 'BossModReborn.dll' $DalamudArchive $DataProfile
        Write-ReleaseJson (Join-Path $evidence 'build-snapshot.json') $snapshot
        $log=Join-Path $evidence 'EncounterDecisionCheck.log'
        & dotnet run --project tests/EncounterDecisionCheck -c Release "-p:BmrDll=$dll" "-p:DalamudDir=$dalamudDir" 2>&1 |
            Tee-Object -FilePath $log
        $code=$LASTEXITCODE
        $results.Add([ordered]@{name='EncounterDecisionCheck';exitCode=$code;log=(Get-ReleaseFileRecord $log)})
        if($code -ne 0){throw "EncounterDecisionCheck failed (exit $code)"}
        $lines=@(Get-Content -LiteralPath $log)
        $reported=@($lines | Where-Object {$_ -match '^SHA256 [0-9A-Fa-f]{64}$'})
        $assertionLines=@($lines|Where-Object {$_ -match '^PASS [1-9][0-9]* assertions against production encounter code; assembly '})
        $copy=Join-Path $root 'tests/EncounterDecisionCheck/bin/Release/net10.0-windows10.0.26100.0/BossModReborn.dll'
        $testCopy=Get-ReleaseFileRecord $copy
        if($assertionLines.Count -ne 1 -or $reported.Count -ne 1 -or ($reported[0] -split ' ')[1].ToUpperInvariant() -cne $snapshot.testedDllSha256 -or
            $testCopy.sha256 -cne $snapshot.testedDllSha256 -or @($lines | Where-Object {$_ -ceq 'FAILED GROUPS 0'}).Count -ne 1){
            throw 'The test loaded a different DLL, stale test copy, or did not complete all groups'
        }
        $results.Add([ordered]@{name='test-copy-hash';exitCode=0;testedSha256=$testCopy.sha256;assertions=[int](($assertionLines[0] -split ' ')[1])})
        $noData=[bool](@($lines | Where-Object { $_ -like 'NOTE running without game data*' }).Count)
        if(($DataProfile -eq 'no-game-data') -ne $noData){throw "Encounter data profile mismatched: expected $DataProfile"}
        $results.Add([ordered]@{name='data-profile';exitCode=0;profile=$DataProfile})
        # Schema persistence must exercise the actual Windows sharing boundaries;
        # a synthetic or skipped profile cannot certify a safe replacement.
        $schemaLog=Join-Path $evidence 'VersionedJsonSchemaCheck.log'
        $null=New-Item -ItemType File -Path $schemaLog
        & dotnet run --project tests/VersionedJsonSchemaCheck -c Release 2>&1 | Tee-Object -FilePath $schemaLog
        $schemaCode=$LASTEXITCODE
        $results.Add([ordered]@{name='VersionedJsonSchemaCheck';exitCode=$schemaCode;log=(Get-ReleaseFileRecord $schemaLog)})
        if($schemaCode -ne 0){throw "VersionedJsonSchemaCheck failed (exit $schemaCode)"}
        $schemaLines=@(Get-Content -LiteralPath $schemaLog)
        if(@($schemaLines|Where-Object {$_ -match '^([1-9][0-9]*)/\1 assertions passed$'}).Count -ne 1 -or
           @($schemaLines|Where-Object {$_ -ceq 'Checked existing file locked against replacement'}).Count -ne 1 -or
           @($schemaLines|Where-Object {$_ -ceq 'Checked legacy file locked after backup publication'}).Count -ne 1 -or
           @($schemaLines|Where-Object {$_ -like 'SKIP:*'}).Count -ne 0){
            throw 'VersionedJsonSchemaCheck missing complete Windows file-sharing evidence'
        }
        & "$PSScriptRoot/Invoke-PlanStorageReleaseChecks.ps1" -EvidenceDirectory $evidence -Results $results
        $sourceLog=Join-Path $evidence 'WorldEventSourceSlices.log'
        $null=New-Item -ItemType File -Path $sourceLog
        & python 'tests/WorldEventDispatchCheck/extract.py' --check 2>&1 | Tee-Object -FilePath $sourceLog
        $sourceCode=$LASTEXITCODE
        $results.Add([ordered]@{name='WorldEventSourceSlices';exitCode=$sourceCode;log=(Get-ReleaseFileRecord $sourceLog)})
        if($sourceCode -ne 0){throw "WorldEventSourceSlices failed (exit $sourceCode)"}
        $sourceLog=Join-Path $evidence 'WorldEventWiring.log'
        $null=New-Item -ItemType File -Path $sourceLog
        & python 'tests/WorldEventDispatchCheck/verify_wiring.py'  2>&1 | Tee-Object -FilePath $sourceLog
        $sourceCode=$LASTEXITCODE
        $results.Add([ordered]@{name='WorldEventWiring';exitCode=$sourceCode;log=(Get-ReleaseFileRecord $sourceLog)})
        if($sourceCode -ne 0){throw "WorldEventWiring failed (exit $sourceCode)"}
        $sourceLog=Join-Path $evidence 'WorldEventDispatchCheck.log'
        $null=New-Item -ItemType File -Path $sourceLog
        & dotnet run --project tests/WorldEventDispatchCheck -c Release 2>&1 | Tee-Object -FilePath $sourceLog
        $sourceCode=$LASTEXITCODE
        $results.Add([ordered]@{name='WorldEventDispatchCheck';exitCode=$sourceCode;log=(Get-ReleaseFileRecord $sourceLog)})
        if($sourceCode -ne 0 -or @(Get-Content -LiteralPath $sourceLog | Where-Object {$_ -ceq 'RESULT 74 passing assertions; production dispatcher/Event linked, WorldState/Sync/Frame/IPC slices exact; native hooks not executed'}).Count -ne 1){throw "WorldEventDispatchCheck failed or missing complete source-linked result (exit $sourceCode)"}
        $gate=New-ReleaseGateResult $snapshot $required ($results.ToArray())
        Write-ReleaseJson $gateReceipt $gate
        Assert-ReleaseFileSnapshot $dir @($snapshot.files)
        # Package exactly the files already tested; outside the build directory, never include the ZIP itself.
        $package=Join-Path $evidence 'latest.zip'
        $paths=@($snapshot.files | ForEach-Object {Join-Path $dir $_.name})
        Compress-Archive -LiteralPath $paths -DestinationPath $package
        $manifest=Complete-ReleaseEvidence $root $dir $package $snapshot $gate $required $gateReceipt
        if($DataProfile -eq 'actual-game-data'){
            $manifest['gameDataIndex']=(Get-ReleaseFileRecord (Join-Path $env:BMR_SQPACK 'ffxiv/000000.win32.index'))
        }
        Write-ReleaseJson (Join-Path $evidence 'release-manifest.json') $manifest
        Write-Host "Validated $DataProfile package SHA256 $($manifest.package.sha256)"
    }finally{Pop-Location}
}catch{
    Write-ReleaseJson (Join-Path $evidence 'failure.json') ([ordered]@{error=$_.Exception.Message;gates=$results.ToArray()})
    throw
}finally{
    $env:BMR_SQPACK=$oldSqpack
    $env:BMR_DEPENDENCIES=$oldDependencies
}
