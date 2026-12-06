#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PublishDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [Parameter(Mandatory)][string]$CertificateThumbprint,
    [Parameter(Mandatory)][string]$MakeNsis,
    [ValidatePattern('^[0-9A-Za-z.-]+$')][string]$Release='1.0.3-P16.1',
    [version]$FileVersion='1.0.3.1',
    [string]$NodeExecutable=(Join-Path $env:ProgramFiles 'nodejs/node.exe'),
    [string]$NodeLicense
)
$ErrorActionPreference='Stop'
$payload=(Resolve-Path -LiteralPath $PublishDirectory).Path
$output=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
if($output -eq $payload -or $output.StartsWith($payload+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){
    throw 'The output directory must be outside the publish directory.'
}
$cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
if(!$cert.HasPrivateKey -or $cert.NotAfter -le [datetime]::Now){throw 'A current code-signing private key is required.'}
function Sign-File([string]$Path){
    $null=Set-AuthenticodeSignature -LiteralPath $Path -Certificate $cert -HashAlgorithm SHA256
    $signature=Get-AuthenticodeSignature -LiteralPath $Path
    if($signature.SignerCertificate.Thumbprint -ne $cert.Thumbprint -or $signature.Status -in 'HashMismatch','NotSigned','NotSupportedFileFormat'){
        throw "Signing failed for $Path"
    }
}
foreach($required in 'WSNexus.exe','WSNexus.pri','AppShell.xbf','Themes/Workspace.xbf','coreclr.dll','Microsoft.UI.Xaml.dll','WsLogin/login.mjs','Assets/WSNexus.ico'){
    if(!(Test-Path -LiteralPath (Join-Path $payload $required) -PathType Leaf)){throw "Missing published file $required"}
}
if((Get-AuthenticodeSignature -LiteralPath $NodeExecutable).Status -ne 'Valid'){throw 'Node.js publisher verification failed.'}
Copy-Item -LiteralPath $NodeExecutable -Destination (Join-Path $payload 'WsLogin/node.exe') -Force
$licenseDest=Join-Path $payload 'WsLogin/NODE-LICENSE.txt'
if($NodeLicense){Copy-Item -LiteralPath $NodeLicense -Destination $licenseDest -Force}
else{
    $version=& $NodeExecutable --version
    if($version -notmatch '^v\d+\.\d+\.\d+$'){throw 'Unknown Node.js version.'}
    Invoke-WebRequest "https://raw.githubusercontent.com/nodejs/node/$version/LICENSE" -OutFile $licenseDest
}
if(!(Select-String -LiteralPath $licenseDest -SimpleMatch 'Permission is hereby granted' -Quiet)){throw 'Invalid Node.js license.'}
Sign-File (Join-Path $payload 'WSNexus.exe')
$setup=Join-Path $output "WS-Nexus-$Release-win-x64-Setup.exe"
$temp=[IO.Path]::GetTempFileName()
try{
    $files=@(Get-ChildItem -LiteralPath $payload -File -Recurse -Force)
    $bad=$files|Where-Object { $_.Name -match '(?i)^(workspace\.key.*|device\.sealed|\.env(\..*)?)$|\.(db(-wal|-shm)?|wsbackup|pfx|p12|dmp)$' }
    if($bad){throw 'Private workspace or signing files detected in the publish directory.'}
    $lines=foreach($f in $files){
        'Delete "$INSTDIR\'+[IO.Path]::GetRelativePath($payload,$f.FullName).Replace('$','$$')+'"'
    }
    $lines+=foreach($d in (Get-ChildItem -LiteralPath $payload -Directory -Recurse -Force|Sort-Object {$_.FullName.Length} -Descending)){
        'RMDir "$INSTDIR\'+[IO.Path]::GetRelativePath($payload,$d.FullName).Replace('$','$$')+'"'
    }
    $lines|Set-Content -LiteralPath $temp -Encoding utf8BOM
    & $MakeNsis /V2 "/DPAYLOAD=$payload" "/DOUTPUT=$setup" "/DRELEASE=$Release" "/DFILEVERSION=$FileVersion" "/DDELETE_LIST=$temp" (Join-Path $PSScriptRoot 'DesktopSetup.nsi')
    if($LASTEXITCODE -ne 0){throw 'EXE installer compilation failed.'}
    Sign-File $setup
    $digest=(Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash
    "$digest  $([IO.Path]::GetFileName($setup))"|Set-Content -LiteralPath "$setup.sha256" -Encoding ascii
    Export-Certificate -Cert $cert -FilePath (Join-Path $output 'WS-Nexus-Publisher.cer') -Force|Out-Null
    $setup
}finally{Remove-Item -LiteralPath $temp -Force}
