# D05 W8 source fixture only; not native DLL or actual W8 evidence.
param([Parameter(Mandatory)][string]$RepoRoot,[Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"
$root=(Resolve-Path -LiteralPath $RepoRoot).Path
$log=Join-Path $EvidenceDirectory 'ForsakenMarkerSourceCheck.log'
$null=New-Item -ItemType File -Path $log
$paths=@(
    'BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs',
    'BossMod/Util/BitMask.cs',
    'tests/ForsakenMarkerSourceCheck/Generated/ForsakenShapes.cs'
)
Push-Location $root
try{
    # A skipped generator must not silently reuse existing output.
    $binding=Join-Path $root $paths[-1]
    if(Test-Path -LiteralPath $binding){Remove-Item -LiteralPath $binding}
    & python tests/ForsakenMarkerSourceCheck/generate.py 2>&1 | Tee-Object -FilePath $log | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "ForsakenMarkerSourceCheck generation failed (exit $code)"}
    $generation=@(Get-Content -LiteralPath $log)
    $sourceLines=@($generation|Where-Object {$_ -clike 'W8_SOURCE_SHA256 *'})
    if($sourceLines.Count -ne $paths.Count -or
       @($generation|Where-Object {$_ -ceq 'W8_SOURCE_GENERATION 2 production files; 1 generated binding'}).Count -ne 1){
         throw 'ForsakenMarkerSourceCheck missing complete binding evidence'
    }
    $records=[System.Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($line in $sourceLines){
        if($line -cnotmatch '^W8_SOURCE_SHA256 ([0-9a-f]{64}) (.+)$'){throw 'ForsakenMarkerSourceCheck malformed source hash'}
        $hash=$Matches[1].ToUpperInvariant()
        $relative=$Matches[2]
        if($relative -cnotin $paths -or !$records.TryAdd($relative,$hash)){
            throw 'ForsakenMarkerSourceCheck unexpected or duplicate binding hash'
        }
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $hash){
            throw 'ForsakenMarkerSourceCheck source binding digest mismatch'
        }
    }
    & dotnet run --project tests/ForsakenMarkerSourceCheck -c Release 2>&1 | Tee-Object -FilePath $log -Append | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "ForsakenMarkerSourceCheck failed (exit $code)"}
    $lines=@(Get-Content -LiteralPath $log | Select-Object -Skip $generation.Count)
    $summary='W8_SOURCE_CONTROLS 28800/28800 passed; 0 failed; source-fixture only'
    $crossed='W8_CROSSED accepted 0/4608'
    $prefix='W8_PREFIX_SHA256 9d5ee3b4bbe37d3eb10d8bfd7a383cae5a6cbb9272ef43708d78f697721a74dc'
    $compiled="W8_RUNTIME_BINDING $($records[$paths[0]].ToLowerInvariant()) $($records[$paths[1]].ToLowerInvariant())"
    if(@($lines|Where-Object {$_ -clike 'W8_SOURCE_CONTROLS *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq $summary}).Count -ne 1 -or
       @($lines|Where-Object {$_ -clike 'W8_CROSSED *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq $crossed}).Count -ne 1 -or
       @($lines|Where-Object {$_ -clike 'W8_PREFIX_SHA256 *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq $prefix}).Count -ne 1 -or
       @($lines|Where-Object {$_ -clike 'W8_RUNTIME_BINDING *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq $compiled}).Count -ne 1 -or
       @($lines|Where-Object {$_ -match '^(FAIL|SKIP|EXPECTED-RED)'}).Count -ne 0){
        throw 'ForsakenMarkerSourceCheck missing complete exact 28800-case evidence'
    }
    # Independent required case inventory; each of the 384 scenarios has 75 checks
    # and 12 crossed arrangements. A printed global count alone is insufficient.
    $expected=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($south in 0,1){foreach($support in 0,1){foreach($dps in 4,5){
        for($i=0;$i -lt 4;$i++){for($j=$i+1;$j -lt 4;$j++){
            foreach($shift in 0..7){
                $null=$expected.Add("W8_CASE $south-$support-$dps-$i-$j-$shift 75/75 passed; 0 failed; crossed 0/12")
            }
        }}
    }}}
    $cases=@($lines|Where-Object {$_ -clike 'W8_CASE *'})
    if($cases.Count -ne 384 -or $expected.Count -ne 384){throw 'ForsakenMarkerSourceCheck incomplete 384-case inventory'}
    foreach($case in $cases){
        if(!$expected.Remove($case)){throw 'ForsakenMarkerSourceCheck unexpected, duplicate, or failed source case'}
    }
    if($expected.Count -ne 0){throw 'ForsakenMarkerSourceCheck missing source cases'}
    foreach($relative in $paths){
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $records[$relative]){
            throw 'ForsakenMarkerSourceCheck source binding changed during test'
        }
    }
    [ordered]@{name='ForsakenMarkerSourceCheck';exitCode=0;log=(Get-ReleaseFileRecord $log);assertions=28800;crossedRejected=4608;profile='offline-source-fixture';generatedBindingSha256=$records[$paths[-1]]}
}finally{Pop-Location}
