[CmdletBinding()]
param([Parameter(Mandatory)][string]$ResultsDirectory,[Parameter(Mandatory)][int]$ProcessExitCode)
$ErrorActionPreference='Stop'
if($ProcessExitCode -ne 0){throw "Native process exited with $ProcessExitCode"}
if(Test-Path -LiteralPath (Join-Path $ResultsDirectory 'design/preview-error.txt')){throw 'Native process recorded an exception'}
$r=Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $ResultsDirectory 'native-result.json')|ConvertFrom-Json
$expected=@(Get-Content -Raw -Encoding utf8 (Join-Path $PSScriptRoot 'native-suite.json')|ConvertFrom-Json)
if($r.schema -ne 1 -or $r.complete -isnot [bool] -or !$r.complete -or $r.processExitCode -ne 0 -or $r.errorFile -ne '' -or
   $r.summary.failed -ne 0 -or $r.summary.total -ne $expected.Count -or $r.summary.passed -ne $expected.Count -or $r.cases.Count -ne $expected.Count){throw 'Incomplete native result or inconsistent totals'}
for($i=0;$i -lt $expected.Count;$i++){
    $case=$r.cases[$i]
    if($case.name -cne $expected[$i] -or $case.status -cne 'passed' -or $case.elapsedMs -isnot [long] -and $case.elapsedMs -isnot [int] -or
        $case.elapsedMs -lt 0 -or !$case.expected -or !$case.actual -or $case.exception -ne '' -or $case.reason -ne ''){throw "Invalid native case $i"}
}
$r
