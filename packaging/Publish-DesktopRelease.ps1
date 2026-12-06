#requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][ValidatePattern('^[a-fA-F0-9]{40}$')][string]$SourceCommit,
    [Parameter(Mandatory)][string]$Notes
)
$ErrorActionPreference='Stop'
$root='https://api.github.com/repos/vincent12233/WS-Nexus'
if(!$env:GH_TOKEN){throw 'Set GH_TOKEN in the publisher process with Contents write access to WS-Nexus.'}
$headers=@{Authorization=('Bearer '+$env:GH_TOKEN);'User-Agent'='WS-Nexus-Publisher';Accept='application/vnd.github+json'}
if(!(Invoke-RestMethod $root -Headers $headers).private){throw 'Expected the private WS-Nexus repository.'}
$folder=(Resolve-Path $PackageDirectory).Path
$manifest=Get-Content (Join-Path $folder 'update.json') -Raw|ConvertFrom-Json
$version=$manifest.version
if($version -notmatch '^\d+\.\d+\.\d+$' -or (Split-Path $folder -Leaf) -ne $version){throw 'Use a release folder named for the signed version.'}
$tag='v'+$version
$files=@('WS Nexus.exe','WS Nexus.exe.sha256','WS-Nexus-Publisher.cer','update.json')
$setup=Get-Item (Join-Path $folder $files[0])
if($setup.Length -ne $manifest.size -or (Get-FileHash $setup.FullName).Hash -ne $manifest.sha256){throw 'Local installer differs from signed manifest.'}
$cert=[Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadCertificateFromFile((Join-Path $PSScriptRoot '../Assets/ReleaseSigner.cer'))
$key=[Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
try{
    $body=[Text.Encoding]::ASCII.GetBytes(("WSNexus/update/v1","win-x64",$version,[string]$manifest.size,$manifest.sha256,"") -join [char]10)
    if(!$key.VerifyData($body,[Convert]::FromBase64String($manifest.signature),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pss)){throw 'Invalid release signature.'}
}finally{$key.Dispose()}
if((Get-AuthenticodeSignature $setup.FullName).SignerCertificate.Thumbprint -ne $cert.Thumbprint){throw 'Unexpected installer signer.'}
# GitHub replaces spaces in asset filenames. This optional download preserves the exact Windows name.
$zip=Join-Path $folder 'WS-Nexus-Windows.zip'
if(!(Test-Path -LiteralPath $zip)){
    $tempZip=Join-Path $folder ([guid]::NewGuid().ToString('N')+'.tmp')
    try{
        $archive=[IO.Compression.ZipFile]::Open($tempZip,'Create')
        try{$null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,$setup.FullName,'WS Nexus.exe','NoCompression')}finally{$archive.Dispose()}
        [IO.File]::Move($tempZip,$zip)
    }finally{if(Test-Path -LiteralPath $tempZip){Remove-Item -LiteralPath $tempZip}}
}
$archive=[IO.Compression.ZipFile]::OpenRead($zip)
try{
    if($archive.Entries.Count -ne 1 -or $archive.Entries[0].FullName -cne 'WS Nexus.exe'){throw 'Unexpected installer archive.'}
    $stream=$archive.Entries[0].Open()
    try{if([Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) -ne $manifest.sha256){throw 'Archived installer differs from signed release.'}}finally{$stream.Dispose()}
}finally{$archive.Dispose()}
$files+='WS-Nexus-Windows.zip'
$commit=Invoke-RestMethod "$root/commits/$SourceCommit" -Headers $headers
if($commit.sha -ne $SourceCommit){throw 'Source commit not found.'}
$existing=@(Invoke-RestMethod "$root/releases?per_page=100" -Headers $headers)
$r=@($existing|ForEach-Object {$_}|Where-Object tag_name -eq $tag)|Select-Object -First 1
if(!$r){
    $r=Invoke-RestMethod "$root/releases" -Headers $headers -Method Post -ContentType 'application/json; charset=utf-8' -Body (@{
        tag_name=$tag;target_commitish=$SourceCommit;draft=$true;name="WS Nexus $version";body=$Notes
    }|ConvertTo-Json)
}
if($r.target_commitish -ne $SourceCommit){throw 'Existing release belongs to another commit.'}
foreach($name in $files){
    $f=Get-Item -LiteralPath (Join-Path $folder $name)
    $digest='sha256:'+(Get-FileHash -LiteralPath $f.FullName).Hash.ToLowerInvariant()
    $asset=$r.assets|Where-Object {$_.name -in $name,$name.Replace(' ','.') -or $_.label -eq $name}|Select-Object -First 1
    if(!$asset){
        if(!$r.draft -and $name -ne 'WS-Nexus-Windows.zip'){throw 'Published release is incomplete.'}
        $encoded=[uri]::EscapeDataString($name)
        $url="https://uploads.github.com/repos/vincent12233/WS-Nexus/releases/$($r.id)/assets?name=$encoded&label=$encoded"
        $asset=Invoke-RestMethod $url -Headers $headers -Method Post -InFile $f.FullName -ContentType 'application/octet-stream' -TimeoutSec 900
    }
    if($asset.state -ne 'uploaded' -or $asset.digest -ne $digest -or $asset.size -ne $f.Length){throw "Asset verification failed: $name"}
    Write-Output "$($asset.name) verified"
}
if($r.draft){
    $null=Invoke-RestMethod "$root/releases/$($r.id)" -Headers $headers -Method Patch -ContentType 'application/json' -Body (@{tag_name=$tag;target_commitish=$SourceCommit;draft=$false;make_latest='true'}|ConvertTo-Json)
}
$latest=Invoke-RestMethod "$root/releases/latest" -Headers $headers
if($latest.tag_name -ne $tag -or $latest.draft){throw 'Release did not become the current stable version.'}
$mirror=Split-Path $folder
$pending=Join-Path $mirror ('stable-'+[guid]::NewGuid()+'.tmp')
try{
    Copy-Item -LiteralPath (Join-Path $folder 'update.json') -Destination $pending
    [IO.File]::Move($pending,(Join-Path $mirror 'stable.json'),$true)
}finally{if(Test-Path -LiteralPath $pending){Remove-Item -LiteralPath $pending}}
$latest.html_url
