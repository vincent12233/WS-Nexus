[CmdletBinding()]
param([switch]$CheckPackage)

$ErrorActionPreference = 'Stop'
$project = Split-Path $PSScriptRoot -Parent
$run = Join-Path $project ('bin/engineering-run-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $run 'app'
$ui = Join-Path $run 'ui'
$previousTelemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
Push-Location $project
try {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $null = New-Item -ItemType Directory -Path $app,(Join-Path $ui 'docs/design')
    dotnet build WS-Nexus.csproj --no-restore -c Release -p:EnableNETAnalyzers=true -o $app
    if ($LASTEXITCODE) { throw 'Release build failed' }
    $dataArgs=(& "$PSScriptRoot/New-QaWorkspace.ps1").Arguments
    $log = @(dotnet run --project checks/WorkflowChecks.csproj --no-restore -c Release -- @dataArgs)
    $workflowExit = $LASTEXITCODE
    $log | Set-Content -LiteralPath (Join-Path $run 'workflow.txt')
    $count = @($log -match '^PASS \d+ ').Count
    if ($workflowExit -or !$count -or $log[-1] -ne "$count checks passed") { throw "Workflow assertions incomplete: $run" }

    $info=[Diagnostics.ProcessStartInfo]::new((Join-Path $app 'WSNexus.exe'))
    $info.WorkingDirectory=$ui
    $info.UseShellExecute=$false
    $info.WindowStyle='Hidden'
    $info.Environment['WSNEXUS_QA_ONLY']='1'
    $info.ArgumentList.Add('--ui-check')
    foreach($arg in (& "$PSScriptRoot/New-QaWorkspace.ps1").Arguments){$info.ArgumentList.Add($arg)}
    $process=[Diagnostics.Process]::Start($info)
    try {
        if (!$process.WaitForExit(90000)) { $process.Kill(); throw "Native UI timed out: $ui" }
        $nativeExit=$process.ExitCode
        if ($nativeExit -ne 0 -or (Test-Path (Join-Path $ui 'docs/design/preview-error.txt'))) { throw "Native UI failed: $ui" }
    } finally { $process.Dispose() }
    $native=(& "$project/packaging/Read-NativeResult.ps1" -ResultsDirectory "$ui/docs" -ProcessExitCode $nativeExit).summary.passed
    $result = [ordered]@{commit=(git rev-parse HEAD);sdk=(dotnet --version);workflow=$count;native=$native;productSha256=(Get-FileHash (Join-Path $app 'WSNexus.dll')).Hash}
    if ($CheckPackage) {
        $relativeApp = [IO.Path]::GetRelativePath($project,$app)
        $bundle = & ./packaging/New-Package.ps1 -BuildFolder $relativeApp
        $null = New-Item -Type Directory -Path (Join-Path $run 'packaging'),(Join-Path $run 'docs')
        [void](New-Item "$run/tools" -ItemType Directory)
        Copy-Item ./packaging/*.ps1 "$run/packaging"
        Copy-Item ./tools/New-QaWorkspace.ps1 "$run/tools"
        & (Join-Path $run 'packaging/Test-Package.ps1') -Package $bundle | Out-Host
        $result.package = Get-Content -Raw (Join-Path $run 'docs/package-check.json') | ConvertFrom-Json
    }
    $result | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $run 'results.json')
    Write-Output $run
} finally {
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $previousTelemetry
    Pop-Location
}
