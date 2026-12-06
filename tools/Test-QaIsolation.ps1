param([Parameter(Mandatory)][string]$Executable,[Parameter(Mandatory)][string]$Evidence)
$ErrorActionPreference='Stop'
$binary=(Resolve-Path $Executable).Path
[void][IO.Directory]::CreateDirectory($Evidence)
$results=@()
function Reject($name,[string[]]$inputArgs){
 $wd=Join-Path $Evidence $name
 [void][IO.Directory]::CreateDirectory($wd)
 $psi=[Diagnostics.ProcessStartInfo]::new($binary)
 $psi.UseShellExecute=$false
 $psi.WorkingDirectory=$wd
 $psi.WindowStyle='Hidden'
 $psi.Environment['WSNEXUS_QA_ONLY']='1'
 foreach($arg in $inputArgs){$psi.ArgumentList.Add($arg)}
 $p=[Diagnostics.Process]::Start($psi)
 if(!$p.WaitForExit(25000)){throw "timeout $name"}
 $count=@(Get-ChildItem -LiteralPath $wd -Force).Count
 if($p.ExitCode -ne 64 -or $count -ne 0){throw "$name exit $($p.ExitCode) files $count"}
 [pscustomobject]@{test=$name;exit=$p.ExitCode;files=$count}
}
$q=& "$PSScriptRoot/New-QaWorkspace.ps1"
$results+=Reject 'missing' @('--ui-check')
$results+=Reject 'empty' @()
$results+=Reject 'fragment' @('-','-','u','i')
$results+=Reject 'relative' @('--ui-check','--qa-workspace','data','--qa-id',$q.Id)
$results+=Reject 'mismatch' @('--ui-check','--qa-workspace',$q.Root,'--qa-id',[Guid]::NewGuid().ToString('N'))
$results+=Reject 'duplicate' (@('--ui-check','--ui-check')+$q.Arguments)
[IO.File]::WriteAllText((Join-Path $q.Root 'qa.identity'),'other')
$results+=Reject 'marker' (@('--ui-check')+$q.Arguments)
$j=& "$PSScriptRoot/New-QaWorkspace.ps1"
$fixture=Join-Path $j.Root 'synthetic-junction-target'
[void][IO.Directory]::CreateDirectory($fixture)
New-Item -ItemType Junction -Path (Join-Path $j.Root 'data') -Target $fixture|Out-Null
$results+=Reject 'redirected-data' (@('--ui-check')+$j.Arguments)
$foreign=& "$PSScriptRoot/New-QaWorkspace.ps1"
$dbRoot=[IO.Directory]::CreateDirectory((Join-Path $foreign.Root 'data')).FullName
[IO.File]::WriteAllText((Join-Path $dbRoot 'workspace.key'),'isolated key fixture')
[IO.File]::WriteAllText((Join-Path $dbRoot 'qa.store'),'foreign binding')
$results+=Reject 'foreign-database' (@('--ui-check')+$foreign.Arguments)
if(Test-Path (Join-Path $dbRoot 'workspace.db')){throw '身份拒绝时生成了数据库'}
$hard=& "$PSScriptRoot/New-QaWorkspace.ps1"
$hd=[IO.Directory]::CreateDirectory((Join-Path $hard.Root 'data')).FullName
$sample=Join-Path $hard.Root 'harmless-test-file'
[IO.File]::WriteAllText($sample,'synthetic only')
New-Item -ItemType HardLink -Path (Join-Path $hd 'workspace.db') -Target $sample|Out-Null
$results+=Reject 'multiple-links' (@('--ui-check')+$hard.Arguments)
$results|ConvertTo-Json|Set-Content -Encoding utf8 (Join-Path $Evidence 'results.json')
$results
