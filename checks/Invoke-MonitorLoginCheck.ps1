param([Parameter(Mandatory)][string]$PublishDirectory)
$ErrorActionPreference='Stop'
$id=[guid]::NewGuid().ToString('N')
$ws=Join-Path $env:TEMP "WSNexusQA-$id"
[void][IO.Directory]::CreateDirectory($ws)
[IO.File]::WriteAllText((Join-Path $ws 'qa.identity'),"WSNexusQA/1 $id")
$fixture=Join-Path $ws 'client'
$src=(Resolve-Path -LiteralPath $PublishDirectory).Path
if(!(Test-Path -LiteralPath (Join-Path $src "WSNexus.exe")) -or !(Test-Path -LiteralPath (Join-Path $src "WsLogin/login.mjs"))){throw "Expected a published WS Nexus client"}
robocopy $src $fixture /E /XD node_modules /NFL /NDL /NJH /NJS /NP | Out-Null
if($LASTEXITCODE -ge 8){throw 'Isolated app copy failed'}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixtures\monitor-login.mjs') -Destination (Join-Path $fixture 'WsLogin\login.mjs') -Force
$p=Start-Process (Join-Path $fixture 'WSNexus.exe') -WorkingDirectory $ws -ArgumentList '--ui-check','--monitor-login-check','--qa-workspace',$ws,'--qa-id',$id -WindowStyle Normal -PassThru
if(!$p.WaitForExit(60000)){throw 'Native login check timeout'}
if($p.ExitCode -ne 0){Get-Content (Join-Path $ws 'docs/design/preview-error.txt') -TotalCount 12;exit 1}
$result=Get-Content -Raw (Join-Path $ws 'docs/monitor-login.json')|ConvertFrom-Json
if(!$result.passed){throw 'Missing account switch evidence'}
$result
"Evidence $ws"
