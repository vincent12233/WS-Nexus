[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'Programs\WSNexus'),
    [string]$ShortcutDirectory = [Environment]::GetFolderPath('Programs')
)
$ErrorActionPreference = 'Stop'
$payload = Join-Path $PSScriptRoot 'app'
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'manifest.json') -Raw | ConvertFrom-Json
if($manifest.build -cnotmatch '^win-x64-[0-9A-F]{12}$'){throw 'Invalid package build identity'}
function Confirm-FileSet([string]$Directory){
    $actual=@(Get-ChildItem $Directory -Recurse -File -Force|ForEach-Object {[IO.Path]::GetRelativePath($Directory,$_.FullName)}|Sort-Object)
    $declared=@($manifest.files.path | Sort-Object)
    if(!$actual.Count -or (Compare-Object $actual $declared)){throw 'Manifest and payload files differ'}
}
Confirm-FileSet $payload
$exe = Join-Path $payload 'WSNexus.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Extract the entire ZIP before installing.' }
foreach ($item in $manifest.files) {
    $inputPath = Join-Path $payload $item.path
    if ((Get-FileHash -LiteralPath $inputPath -Algorithm SHA256).Hash -ne $item.sha256) { throw "Package verification failed for $($item.path)" }
}
$root = [IO.Directory]::CreateDirectory($InstallRoot).FullName
$version = Join-Path $root $manifest.build
if (!(Test-Path -LiteralPath $version)) {
    $stage = [IO.Directory]::CreateDirectory((Join-Path $root ('stage-' + [Guid]::NewGuid().ToString('N')))).FullName
    foreach ($entry in Get-ChildItem -LiteralPath $payload -Force) { Copy-Item -LiteralPath $entry.FullName -Destination $stage -Recurse }
    [IO.Directory]::Move($stage,$version)
}
Confirm-FileSet $version
foreach ($item in $manifest.files) {
    if ((Get-FileHash -LiteralPath (Join-Path $version $item.path) -Algorithm SHA256).Hash -ne $item.sha256) { throw "Installed file verification failed for $($item.path)" }
}
$links = [IO.Directory]::CreateDirectory($ShortcutDirectory).FullName
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut((Join-Path $links 'WS Nexus.lnk'))
$link.TargetPath = Join-Path $version 'WSNexus.exe'
$link.WorkingDirectory = $version
$link.Save()
Write-Output $link.TargetPath

