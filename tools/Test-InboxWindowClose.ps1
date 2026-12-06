param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
$executable=(Resolve-Path -LiteralPath $Exe).Path
$qa=& "$PSScriptRoot/New-QaWorkspace.ps1"

function Wait-Title($process,$page) {
    $deadline=[DateTime]::UtcNow.AddSeconds(30)
    do {
        $process.Refresh()
        if ($process.HasExited) { throw "打开 $page 时进程退出，退出码 $($process.ExitCode)" }
        if ($process.MainWindowTitle -eq "WS Nexus · $page") { return }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "等待页面标题超时 · $page"
}

foreach ($page in @('多账号收件箱','客服群聊','VIP 群聊')) {
    $process=Start-Process -FilePath $executable -WorkingDirectory $qa.Root -PassThru -ArgumentList @(
        '--ws-private','--qa-workspace',('"' + $qa.Root + '"'),'--qa-id',$qa.Id)
    try {
        Wait-Title $process '多账号收件箱'
        if ($page -ne '多账号收件箱') {
            $window=[Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            $name=[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$page)
            $tab=$window.FindFirst([Windows.Automation.TreeScope]::Descendants,$name)
            if (!$tab) { throw "找不到 $page 页签" }
            $tab.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Wait-Title $process $page
        }
        if (!$process.CloseMainWindow() -or !$process.WaitForExit(15000)) { throw "窗口未正常关闭 · $page" }
        if ($process.ExitCode -ne 0) { throw "$page 退出异常，退出码 $($process.ExitCode)" }
        [pscustomobject]@{Page=$page;ExitCode=$process.ExitCode}
    } finally {
        if (!$process.HasExited) {
            [void]$process.CloseMainWindow()
            if (!$process.WaitForExit(5000)) { $process.Kill() }
        }
        $process.Dispose()
    }
}
