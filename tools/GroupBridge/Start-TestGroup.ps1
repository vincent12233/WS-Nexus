param([Parameter(Mandatory)][string]$Executable,[Parameter(Mandatory)][string]$GroupTitle)
$ErrorActionPreference='Stop'
if ([string]::IsNullOrWhiteSpace($GroupTitle) -or $GroupTitle.Length -gt 180 -or $GroupTitle -match '[\r\n]') {throw 'Invalid group title'}
$app=(Get-Item -LiteralPath $Executable).FullName
$qa=& (Join-Path $PSScriptRoot '../New-QaWorkspace.ps1')
[IO.File]::WriteAllText((Join-Path $qa.Root 'web-group.txt'),$GroupTitle,[Text.UTF8Encoding]::new($false))
$info=[Diagnostics.ProcessStartInfo]::new()
$info.FileName=$app
$info.Arguments='--web-group-session --qa-workspace "'+$qa.Root+'" --qa-id '+$qa.Id
$info.WorkingDirectory=Split-Path $app
$info.UseShellExecute=$false
$p=[Diagnostics.Process]::Start($info)
[pscustomobject]@{Root=$qa.Root;Id=$qa.Id;ProcessId=$p.Id}
