[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RepoRoot,
    [Parameter(Mandatory)][string]$EvidenceDirectory
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"
$root=(Resolve-Path -LiteralPath $RepoRoot).Path
$evidence=(Resolve-Path -LiteralPath $EvidenceDirectory).Path
$project='tests/PlanOccurrenceObservationCheck'
$wire="$project/wire-v1"
$inventory=Join-Path $root "$project/ExpectedCases.txt"
$expected=@(Get-Content -LiteralPath $inventory)
if($expected.Count -ne 71 -or @($expected|Select-Object -Unique).Count -ne $expected.Count -or @($expected|Where-Object {$_ -notlike 'OCCURRENCE_CASE *'}).Count){
    throw 'PlanOccurrenceObservationCheck expected case inventory is not exact (71 unique source/wire cases)'
}
$log=Join-Path $evidence 'PlanOccurrenceObservationCheck.log'
Push-Location $root
try {
    & dotnet run --project $project -c Release -- --check-wire $wire 2>&1 |
        Tee-Object -FilePath $log | Out-Host
    $code=$LASTEXITCODE
    if($code -ne 0){throw "PlanOccurrenceObservationCheck failed (exit $code)"}
    $lines=@(Get-Content -LiteralPath $log)
    $actual=@($lines|Where-Object {$_ -like 'OCCURRENCE_CASE *'})
    if(($actual -join "`n") -cne ($expected -join "`n") -or
       @($lines|Where-Object {$_ -ceq "PASS $($expected.Count) plan occurrence source and exact wire assertions"}).Count -ne 1 -or
       @($lines|Where-Object {$_ -like 'SKIP:*'}).Count){
        throw 'PlanOccurrenceObservationCheck missing complete exact source/wire case evidence'
    }
    [ordered]@{name='PlanOccurrenceObservationCheck';exitCode=0;assertions=$actual.Count;log=(Get-ReleaseFileRecord $log)}
}finally{Pop-Location}
