param([Parameter(Mandatory)][string]$Evidence)
$ErrorActionPreference='Stop'
$dir=[IO.Directory]::CreateTempSubdirectory('WSNexus-Gate-').FullName
$gate=Join-Path $PSScriptRoot '../packaging/Read-NativeResult.ps1'
$file=Join-Path $dir 'native-result.json'
$inputText=Get-Content -LiteralPath $Evidence -Encoding utf8 -Raw
function Check([string]$Name,[bool]$ShouldPass,[int]$ProcessCode=0){
    $passed=$true
    try{$null=& $gate $dir $ProcessCode}catch{$passed=$false}
    if($passed -ne $ShouldPass){throw "Gate regression $Name"}
    "PASS $Name"
}
Check 'missing result' $false
Set-Content $file $inputText -Encoding utf8
Check 'valid report including ordinary text containing 失败' $true
Check 'nonzero process status' $false 1
foreach($mode in @('truncated cases','invalid summary','critical failure','incomplete run','missing observation')){
    $r=ConvertFrom-Json $inputText
    switch($mode){
        'truncated cases' {$r.cases=@($r.cases|Select-Object -Skip 1)}
        'invalid summary' {$r.summary.failed=1}
        'critical failure' {$r.cases[0].status='failed'}
        'incomplete run' {$r.complete=$false}
        'missing observation' {$r.cases[0].PSObject.Properties.Remove('actual')}
    }
    $r|ConvertTo-Json -Depth 8|Set-Content $file -Encoding utf8
    Check $mode $false
}
Set-Content $file $inputText -Encoding utf8
$log=New-Item -ItemType Directory (Join-Path $dir 'design')
Set-Content (Join-Path $log 'preview-error.txt') 'synthetic native failure'
Check 'exit zero with native exception evidence' $false
