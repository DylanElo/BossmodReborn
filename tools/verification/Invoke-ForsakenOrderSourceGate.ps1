# D05 observed ordering, exact historical subset + synthetic source fixture, not native replay.
param([Parameter(Mandatory)][string]$RepoRoot,[Parameter(Mandatory)][string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"
$root=(Resolve-Path -LiteralPath $RepoRoot).Path
$log=Join-Path $EvidenceDirectory 'ForsakenOrderSourceCheck.log'
$null=New-Item -ItemType File -Path $log
$paths=@('BossMod/Modules/Dawntrail/Ultimate/DMU/Phase2.cs','BossMod/Modules/Dawntrail/Ultimate/DMU/DMUEnums.cs',
    'BossMod/Util/BitMask.cs','BossMod/Util/WPosDir.cs','BossMod/Util/Angle.cs',
    'tests/EncounterDecisionCheck/HistoricalForsaken.cs','tests/EncounterDecisionCheck/historical-forsaken-v1.json',
    'tests/ForsakenOrderSourceCheck/Generated/SourceBindings.cs')
$cases=@('partial-icons','initial-complete-out-of-order','duplicate-same-map-frame','map-arrival-order-side',
    'next-towers-overlap-previous','one-resolution-holds-wave','duplicate-nonzero-receipt-holds','unique-second-resolve-rollover',
    'reused-caster-fresh-sequence','fresh-next-wave-completes','late-known-duplicate-not-next-wave',
    'distinct-effects-without-map-legacy','fresh-module-reuses-receipts')
Push-Location $root
try{
    $binding=Join-Path $root $paths[-1]
    if(Test-Path -LiteralPath $binding){Remove-Item -LiteralPath $binding}
    & python tests/ForsakenOrderSourceCheck/generate.py 2>&1 | Tee-Object -FilePath $log | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "ForsakenOrderSourceCheck generation failed (exit $code)"}
    $generation=@(Get-Content -LiteralPath $log)
    $sourceLines=@($generation|Where-Object {$_ -clike 'ORDER_SOURCE_SHA256 *'})
    if($sourceLines.Count -ne $paths.Count -or
       @($generation|Where-Object {$_ -ceq 'ORDER_SOURCE_GENERATION 7 source/fixture files; 1 generated binding'}).Count -ne 1){
        throw 'ForsakenOrderSourceCheck missing complete binding evidence'
    }
    $records=[System.Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach($line in $sourceLines){
        if($line -cnotmatch '^ORDER_SOURCE_SHA256 ([0-9a-f]{64}) (.+)$'){throw 'ForsakenOrderSourceCheck invalid source hash'}
        $hash=$Matches[1].ToUpperInvariant();$relative=$Matches[2]
        if($relative -cnotin $paths -or !$records.TryAdd($relative,$hash)){throw 'ForsakenOrderSourceCheck unexpected/duplicate source hash'}
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $hash){throw 'ForsakenOrderSourceCheck source binding digest mismatch'}
    }
    & dotnet run --project tests/ForsakenOrderSourceCheck -c Release 2>&1 | Tee-Object -FilePath $log -Append | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "ForsakenOrderSourceCheck failed (exit $code)"}
    $lines=@(Get-Content -LiteralPath $log | Select-Object -Skip $generation.Count)
    $passes=@($lines|Where-Object {$_ -clike 'ORDER_PASS *'})
    $compiled='ORDER_RUNTIME_BINDING '+(($paths[0..6]|ForEach-Object {$records[$_].ToLowerInvariant()}) -join ' ')
    $corpus='ORDER_CORPUS_SHA256 '+$records[$paths[6]].ToLowerInvariant()
    if($passes.Count -ne 99 -or @($passes|Sort-Object -Unique).Count -ne 99 -or
       @($lines|Where-Object {$_ -clike 'ORDER_SOURCE_CONTROLS *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq 'ORDER_SOURCE_CONTROLS 99/99 passed; 0 failed; source-fixture only'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -clike 'ORDER_RUNTIME_BINDING *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq $compiled}).Count -ne 1 -or
       @($lines|Where-Object {$_ -clike 'ORDER_CORPUS_SHA256 *'}).Count -ne 1 -or
       @($lines|Where-Object {$_ -ceq $corpus}).Count -ne 1 -or
       @($lines|Where-Object {$_ -match '^(FAIL|ORDER_FAIL|SKIP|EXPECTED-RED|CHANGED-DIAGNOSTIC|ORDER_UNRESOLVED)'}).Count -ne 0){
        throw 'ForsakenOrderSourceCheck missing complete exact 99-case evidence'
    }
    $labels=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    $counts=@(7,7,11,14,12,11,10)
    for($i=0;$i -lt $counts.Count;$i++){foreach($j in 1..$counts[$i]){
        $null=$labels.Add(('ORDER_PASS history-forsaken-{0:00}-{1}' -f ($i+1),$j))
    }}
    $null=$labels.Add('ORDER_PASS historical_inventory')
    foreach($preset in 'priority','south'){foreach($case in $cases){$null=$labels.Add("ORDER_PASS $preset-$case")}}
    if($labels.Count -ne 99){throw 'ForsakenOrderSourceCheck wrong mandatory inventory'}
    foreach($pass in $passes){if(!$labels.Remove($pass)){throw 'ForsakenOrderSourceCheck unexpected named case'}}
    if($labels.Count -ne 0){throw 'ForsakenOrderSourceCheck missing named cases'}
    # Additional held-out observed boundary supplement. Do not silently
    # promote the original 72 partial frames into a full later-wave replay.
    $lateSource=Join-Path $root 'tests/ForsakenOrderSourceCheck/held-out-late-v1.json'
    $lateHash=(Get-ReleaseFileRecord $lateSource).sha256
    $previousLines=@(Get-Content -LiteralPath $log).Count
    & dotnet run --project tests/ForsakenOrderSourceCheck -c Release --no-build -- --held-out-late-observed 2>&1 | Tee-Object -FilePath $log -Append | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "ForsakenOrderSourceCheck late observed-boundary check failed (exit $code)"}
    $lateLines=@(Get-Content -LiteralPath $log | Select-Object -Skip $previousLines)
    $latePass=@($lateLines|Where-Object {$_ -clike 'LATE_PASS *'})
    $lateCompiled=$compiled.Replace('ORDER_RUNTIME_BINDING','LATE_RUNTIME_BINDING')
    $lateDigest='LATE_FIXTURE_SHA256 '+$lateHash.ToLowerInvariant()
    if($latePass.Count -ne 80 -or @($latePass|Sort-Object -Unique).Count -ne 80 -or
       @($lateLines|Where-Object {$_ -clike 'LATE_SOURCE_CONTROLS *'}).Count -ne 1 -or
       @($lateLines|Where-Object {$_ -ceq 'LATE_SOURCE_CONTROLS 80/80 passed; 0 failed; observed-boundary fixture only'}).Count -ne 1 -or
       @($lateLines|Where-Object {$_ -clike 'LATE_RUNTIME_BINDING *'}).Count -ne 1 -or
       @($lateLines|Where-Object {$_ -ceq $lateCompiled}).Count -ne 1 -or
       @($lateLines|Where-Object {$_ -clike 'LATE_FIXTURE_SHA256 *'}).Count -ne 1 -or
       @($lateLines|Where-Object {$_ -ceq $lateDigest}).Count -ne 1 -or
       @($lateLines|Where-Object {$_ -match '^(FAIL|LATE_FAIL|SKIP|EXPECTED-RED|CHANGED-DIAGNOSTIC|ORDER_UNRESOLVED)'}).Count -ne 0){
        throw 'ForsakenOrderSourceCheck missing exact 80-case observed-boundary evidence'
    }
    $lateLabels=[System.Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    foreach($label in 'observed-w4-boundary','observed-marker-membership','w6-observed-partial-shapes','observed-w8-complete-boundary'){
        $null=$lateLabels.Add("LATE_PASS $label")
    }
    foreach($wave in 5..8){
        foreach($label in 'observed-boundary','observed-tower-orientation','actual-membership','actual-tower-left','actual-tower-right','all-observed-alive','actual-position-left','actual-position-right','ordered-effect-1','ordered-effect-2','observed-target-snapshot'){
            $null=$lateLabels.Add("LATE_PASS w$wave-$label")
        }
        foreach($role in 'MT','OT','H1','H2','M1','M2','R1','R2'){$null=$lateLabels.Add("LATE_PASS w$wave-actual-guide-$role")}
    }
    if($lateLabels.Count -ne 80){throw 'ForsakenOrderSourceCheck wrong observed-boundary inventory'}
    foreach($pass in $latePass){if(!$lateLabels.Remove($pass)){throw 'ForsakenOrderSourceCheck unexpected named observed-boundary case'}}
    if($lateLabels.Count -ne 0 -or (Get-ReleaseFileRecord $lateSource).sha256 -cne $lateHash){throw 'ForsakenOrderSourceCheck changed or incomplete observed-boundary fixture'}
    foreach($relative in $paths){
        if((Get-ReleaseFileRecord (Join-Path $root $relative)).sha256 -cne $records[$relative]){
            throw 'ForsakenOrderSourceCheck source binding changed during test'
        }
    }
    [ordered]@{name='ForsakenOrderSourceCheck';exitCode=0;log=(Get-ReleaseFileRecord $log);assertions=99;historicalFrames=72;lateBoundaryAssertions=80;lateObservedWaves=4;lateFixtureSha256=$lateHash;profile='offline-source-fixture';generatedBindingSha256=$records[$paths[-1]];corpusSha256=$records[$paths[6]]}
}finally{Pop-Location}
