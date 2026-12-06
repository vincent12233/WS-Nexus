[CmdletBinding()]
param([Parameter(Mandatory)][string]$Package,[string]$EvidenceDirectory)
$ErrorActionPreference='Stop'
$bundle=(Resolve-Path -LiteralPath $Package).Path
$project=Split-Path $PSScriptRoot -Parent
if(!$EvidenceDirectory){$EvidenceDirectory=Join-Path $project 'docs'}
[void][IO.Directory]::CreateDirectory($EvidenceDirectory)
$qaRoot=[IO.Directory]::CreateDirectory((Join-Path $project ('bin\InstallCheck-'+[guid]::NewGuid().ToString('N')))).FullName
$extract=Join-Path $qaRoot 'extracted'
[IO.Compression.ZipFile]::ExtractToDirectory($bundle,$extract)
$installed=& (Join-Path $extract 'Install-WSNexus.ps1') -InstallRoot (Join-Path $qaRoot 'Programs') -ShortcutDirectory (Join-Path $qaRoot 'Start Menu')
$link=(New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $qaRoot 'Start Menu\WS Nexus.lnk'))
if($link.TargetPath -ne $installed){throw 'Shortcut target mismatch'}
function Start-NativeCheck([string]$Work,[string[]]$Modes){
    $info=[Diagnostics.ProcessStartInfo]::new($link.TargetPath)
    $info.WorkingDirectory=$Work
    $info.UseShellExecute=$false
    $info.WindowStyle=[Diagnostics.ProcessWindowStyle]::Hidden
    $info.Environment['WSNEXUS_QA_ONLY']='1'
    $info.ArgumentList.Add('--ui-check')
    foreach($mode in $Modes){$info.ArgumentList.Add($mode)}
    $workspace=& (Join-Path $project 'tools/New-QaWorkspace.ps1')
    foreach($arg in $workspace.Arguments){$info.ArgumentList.Add($arg)}
    [Diagnostics.Process]::Start($info)
}
$session=Start-NativeCheck -Work $qaRoot -Modes @()
if(!$session.WaitForExit(180000)){ $session.Kill(); $session.WaitForExit(); throw 'Installed app timed out' }
$docs=Join-Path $qaRoot 'docs'
$result=& (Join-Path $PSScriptRoot 'Read-NativeResult.ps1') -ResultsDirectory $docs -ProcessExitCode $session.ExitCode
Copy-Item -LiteralPath (Join-Path $docs 'native-ui-results.md'),(Join-Path $docs 'native-result.json') -Destination $EvidenceDirectory -Force
$centers=[IO.Directory]::CreateDirectory((Join-Path $qaRoot 'centers')).FullName
$centerRun=Start-NativeCheck -Work $centers -Modes @('--check-centers')
if(!$centerRun.WaitForExit(360000)){ $centerRun.Kill(); $centerRun.WaitForExit(); throw 'Installed centers timed out' }
$centerEvidence=& (Join-Path $PSScriptRoot 'Read-CenterResult.ps1') -Directory "$centers/docs" -ExitCode $centerRun.ExitCode
$centerEvidence|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $EvidenceDirectory 'center-verification.json') -Encoding utf8
[ordered]@{Package=[IO.Path]::GetFileName($bundle);SHA256=(Get-FileHash $bundle).Hash;ShortcutVerified=$true;GuiExit=$session.ExitCode;NativePasses=$result.summary.passed;CenterPasses=$centerEvidence.Tests;Centers="$centers/docs";Evidence=$docs;Installed=$installed} |
    ConvertTo-Json | Tee-Object -FilePath (Join-Path $EvidenceDirectory 'package-check.json')

