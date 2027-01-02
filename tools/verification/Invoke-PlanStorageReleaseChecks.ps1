# Required D09 source-linked gates. These exercise stored-plan admission,
# recovery witnesses, receipt routing and offline inventory, not live UI/IPC.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$EvidenceDirectory,
    [Parameter(Mandatory)][System.Collections.Generic.List[object]]$Results
)
$ErrorActionPreference='Stop'
$PSNativeCommandUseErrorActionPreference=$false
. "$PSScriptRoot/ReleaseEvidence.ps1"

# Preserve all original edit cases within the expanded exact 89-control harness.
# No skipped/shortened suite or success-summary-only transcript qualifies.
$inventory=@(
    @{name='PlanEditCallerWiring';tool='python';arguments=@('tests/PlanEditRecoveryCheck/verify_callers.py');expected=9;format='wiring'},
    @{name='PlanEditRecoveryCheck';tool='dotnet';arguments=@('run','--project','tests/PlanEditRecoveryCheck','-c','Release');expected=89;format='result'},
    @{name='PlanRecoveryAdmissionCheck';tool='dotnet';arguments=@('run','--project','tests/PlanRecoveryAdmissionCheck','-c','Release');expected=29;format='result'},
    @{name='PlanRecoveryCallerWiring';tool='python';arguments=@('tests/PlanRecoveryAdmissionCheck/verify_recovery_callers.py');expected=10;format='result'},
    @{name='PlanMembershipTransactionCheck';tool='dotnet';arguments=@('run','--project','tests/PlanMembershipTransactionCheck','-c','Release');expected=137;format='result'},
    @{name='PlanMembershipCallerWiring';tool='python';arguments=@('tests/PlanMembershipTransactionCheck/verify_callers.py');expected=5;format='wiring'},
    @{name='PlanCombinedRecoveryCheck';tool='dotnet';arguments=@('run','--project','tests/PlanCombinedRecoveryCheck','-c','Release');expected=163;format='result'},
    @{name='PlanCombinedCallerWiring';tool='python';arguments=@('tests/PlanCombinedRecoveryCheck/verify_combined_callers.py');expected=10;format='result'},
    @{name='PlanRecoveryInspectorCheck';tool='python';arguments=@('tests/PlanRecoveryAdmissionCheck/test_inspector.py');expected=10;format='unittest'},
    @{name='PlanCombinedRecoveryInspectorCheck';tool='python';arguments=@('tests/PlanCombinedRecoveryCheck/test_combined_inspector.py');expected=9;format='unittest'},
    @{name='PlanRecoveryAuthorityTimelineWiring';tool='python';arguments=@('tests/PlanRecoveryAuthorityCheck/extract_timeline.py','--check');expected=1;format='result'},
    @{name='PlanRecoveryAuthorityCheck';tool='dotnet';arguments=@('run','--project','tests/PlanRecoveryAuthorityCheck','-c','Release');expected=26;format='result'}
)
foreach($gate in $inventory){
    $gateName=$gate.name
    $log=Join-Path $EvidenceDirectory "$gateName.log"
    $null=New-Item -ItemType File -Path $log
    $arguments=$gate.arguments
    if($gate.tool -ceq 'dotnet'){
        & dotnet @arguments 2>&1 | Tee-Object -FilePath $log
    }else{
        & python @arguments 2>&1 | Tee-Object -FilePath $log
    }
    $code=$LASTEXITCODE
    $lines=@(Get-Content -LiteralPath $log)
    $expected=$gate.expected
    $hasFailure=@($lines | Where-Object {$_ -match '^(FAIL|FAILED|SKIP|ERROR)( |:|\(|$)' -or $_ -match '\.\.\. (FAIL|ERROR|skipped)( |$)' }).Count -ne 0
    $complete=$false
    if($gate.format -ceq 'unittest'){
        $complete=@($lines | Where-Object {$_ -match '^test_.* \.\.\. ok$'}).Count -eq $expected -and
            @($lines | Where-Object {$_ -match "^Ran $expected tests? in [0-9.]+s$"}).Count -eq 1 -and
            @($lines | Where-Object {$_ -ceq 'OK'}).Count -eq 1
    }else{
        $complete=@($lines | Where-Object {$_ -match '^PASS .+'}).Count -eq $expected
        if($gate.format -ceq 'result'){
            $complete=$complete -and @($lines | Where-Object {$_ -match '^RESULT '}).Count -eq 1 -and
                @($lines | Where-Object {$_ -ceq "RESULT $expected passed / 0 failed"}).Count -eq 1
        }
    }
    $gatePassed=$code -eq 0 -and !$hasFailure -and $complete
    # Receipt marks transcript-integrity failure as nonzero even if the process
    # returned 0, while retaining the external process's real outcome.
    $Results.Add([ordered]@{name=$gateName;exitCode=if($gatePassed){0}elseif($code -ne 0){$code}else{1};processExitCode=$code;expectedChecks=$expected;log=(Get-ReleaseFileRecord $log)})
    if(!$gatePassed){throw "$gateName failed or missing complete source-linked result (exit $code, expected $expected checks)"}
}
