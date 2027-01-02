# D01 phase transition source-linked fixture. This is not native DLL or replay evidence.
param([Parameter(Mandatory)][string]$RepoRoot,[Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"
$root=(Resolve-Path -LiteralPath $RepoRoot).Path
$log=Join-Path $EvidenceDirectory 'PhaseSourceCheck.log'
$null=New-Item -ItemType File -Path $log
$paths=@(
    'BossMod/Encounters/BossModule.cs',
    'BossMod/Encounters/StateMachineBuilder.cs',
    'BossMod/Encounters/StateMachine.cs',
    'BossMod/Integrations/TimelineObservationV1.cs',
    'BossMod/Modules/Dawntrail/Ultimate/FRU/FRU.cs',
    'BossMod/Modules/Dawntrail/Ultimate/FRU/FRUStates.cs',
    'BossMod/Modules/Dawntrail/Ultimate/DMU/DMU.cs',
    'BossMod/Modules/Dawntrail/Ultimate/DMU/DMUEnums.cs',
    'tests/PhaseTransitionEvidenceCheck/Generated/SourceBindings.cs'
)
Push-Location $root
try{
    & python tests/PhaseTransitionEvidenceCheck/generate.py 2>&1 | Tee-Object -FilePath $log | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "PhaseSourceCheck generation failed (exit $code)"}
    $generation=@(Get-Content -LiteralPath $log)
    $sourceLines=@($generation | Where-Object {$_ -clike 'SOURCE-SHA256 *'})
    if($sourceLines.Count -ne $paths.Count -or
       @($generation|Where-Object {$_ -ceq 'PHASE_SOURCE_GENERATION 8 source files; 1 generated binding'}).Count -ne 1){
        throw 'PhaseSourceCheck missing complete source binding generation evidence'
    }
    $records=[System.Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($line in $sourceLines){
        if($line -cnotmatch '^SOURCE-SHA256 ([0-9a-f]{64}) (.+)$'){
            throw 'PhaseSourceCheck invalid source binding digest'
        }
        $hash=$Matches[1].ToUpperInvariant()
        $relative=$Matches[2]
        if($relative -cnotin $paths -or !$records.TryAdd($relative,$hash)){
            throw 'PhaseSourceCheck unexpected or duplicate source binding digest'
        }
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $hash){
            throw 'PhaseSourceCheck source binding digest mismatch'
        }
    }
    & dotnet run --project tests/PhaseTransitionEvidenceCheck -c Release 2>&1 | Tee-Object -FilePath $log -Append | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "PhaseSourceCheck failed (exit $code)"}
    $lines=@(Get-Content -LiteralPath $log | Select-Object -Skip $generation.Count)
    $passes=@($lines|Where-Object {$_ -clike 'PASS *'})
    if($passes.Count -ne 15 -or @($passes|Sort-Object -Unique).Count -ne 15 -or
        @($lines|Where-Object {$_ -ceq 'PHASE_SOURCE_CONTROLS 15/15 passed; 0 failed; source-fixture only'}).Count -ne 1 -or
        @($lines|Where-Object {$_ -match '^(FAIL|SKIP|EXPECTED-RED|CHANGED-DIAGNOSTIC|UNRESOLVED_DIAGNOSTICS)'}).Count -ne 0){
        throw 'PhaseSourceCheck missing complete 15/15 source-fixture evidence'
    }
    foreach($relative in $paths){
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $records[$relative]){
            throw 'PhaseSourceCheck source binding changed during test'
        }
    }
    [ordered]@{name='PhaseSourceCheck';exitCode=0;log=(Get-ReleaseFileRecord $log);assertions=15;profile='offline-source-fixture';generatedBindingSha256=$records[$paths[-1]]}
}finally{Pop-Location}
