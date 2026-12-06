[CmdletBinding()]
param([string]$BuildFolder='bin\LocalRelease')
$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$release = Join-Path $project $BuildFolder
if (!(Test-Path (Join-Path $release 'WSNexus.exe'))) { throw 'Build the Release app in the selected folder before packaging.' }
$dest = [IO.Directory]::CreateDirectory((Join-Path $project 'bin\packages')).FullName
$stage = [IO.Directory]::CreateDirectory((Join-Path $dest ('build-' + [Guid]::NewGuid().ToString('N')))).FullName
$app = [IO.Directory]::CreateDirectory((Join-Path $stage 'app')).FullName
foreach ($item in Get-ChildItem -LiteralPath $release -Force) {
    if ($item.Extension -eq '.pdb' -or $item.Name -in 'docs','界面预览') { continue }
    Copy-Item -LiteralPath $item.FullName -Destination $app -Recurse
}
$files = @(Get-ChildItem -LiteralPath $app -Recurse -File | Sort-Object FullName | ForEach-Object {
    [ordered]@{path=[IO.Path]::GetRelativePath($app,$_.FullName);sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash}
})
$sha = [Security.Cryptography.SHA256]::Create()
$id = [Convert]::ToHexString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($files | ConvertTo-Json -Compress)))).Substring(0,12)
$sha.Dispose()
[ordered]@{build=('win-x64-'+$id);files=$files} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $stage 'manifest.json') -Encoding utf8
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Install-WSNexus.ps1') -Destination $stage
$zip = Join-Path $dest ('WS-Nexus-win-x64-'+$id+'.zip')
if (!(Test-Path -LiteralPath $zip)){ [IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip) }
Write-Output $zip

