param([Parameter(Mandatory=$true)][string]$Exe,[Parameter(Mandatory=$true)][string]$Evidence)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;
public static class EntryCapture {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
}
"@
[void][EntryCapture]::SetThreadDpiAwarenessContext([IntPtr](-4))
$qa=& "$PSScriptRoot/New-QaWorkspace.ps1"
$data=Join-Path $qa.Root 'data'
$db=Join-Path $data 'workspace.db'
$evidenceDir=[IO.Directory]::CreateDirectory($Evidence).FullName
$exePath=(Resolve-Path -LiteralPath $Exe).Path
$results=[Collections.Generic.List[string]]::new()
function Expect($condition,$label) {
    if(!$condition){throw $label}
    $results.Add($label)
}
function Await($query,$waitDescription) {
    $deadline=[DateTime]::UtcNow.AddSeconds(22)
    do {
        if($process.HasExited){throw "进程提前退出 $($process.ExitCode) · $waitDescription"}
        try{$v=& $query;if($v){return $v}}catch [System.Windows.Automation.ElementNotAvailableException]{}
        Start-Sleep -Milliseconds 90
    }while([DateTime]::UtcNow -lt $deadline)
    throw "等待超时 · $waitDescription"
}
function Find-Node($property,$value) {
    $condition=[Windows.Automation.PropertyCondition]::new($property,$value)
    $root.FindFirst([Windows.Automation.TreeScope]::Descendants,$condition)
}
$nameProperty=[Windows.Automation.AutomationElement]::NameProperty
$idProperty=[Windows.Automation.AutomationElement]::AutomationIdProperty
function Click($element) { $element.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() }
function Start-Entry {
    $start=[Diagnostics.ProcessStartInfo]::new($exePath)
    $start.UseShellExecute=$false
    $start.WorkingDirectory=$evidenceDir
    $start.EnvironmentVariables['WSNEXUS_QA_ONLY']='1'
    $start.Arguments='--ui-check --local-entry-check --qa-workspace "'+$qa.Root+'" --qa-id '+$qa.Id
    $script:process=[Diagnostics.Process]::Start($start)
    $handle=Await {$process.Refresh();if($process.MainWindowHandle -ne 0){$process.MainWindowHandle}} '窗口句柄'
    $script:root=[Windows.Automation.AutomationElement]::FromHandle($handle)
    $script:open=Await {Find-Node $nameProperty '打开本地工作区'} '本地入口按钮'
}
function Get-Theme {
    foreach($label in @('Fluent Aurora','Chromatic Pro','Midnight Intelligence')){
        $option=Find-Node $nameProperty $label
        if($option.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected){return $label}
    }
}
function Set-Theme($label) {
    $option=Find-Node $nameProperty $label
    $option.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
    [void](Await { (Get-Theme) -eq $label } "主题切换 $label")
}
function Save-Window($file,$themeName) {
    $expected=$null
    if($themeName){
        $themePath=Join-Path $PSScriptRoot ("../Themes/"+$themeName.Replace(' ','')+".xaml")
        $tokens=[xml](Get-Content -Raw -Encoding utf8 $themePath)
        $color=$tokens.ResourceDictionary.SolidColorBrush | Where-Object Key -eq 'NexusSelectedSurfaceBrush'
        $expected=[Drawing.ColorTranslator]::FromHtml($color.Color)
    }
    $deadline=[DateTime]::UtcNow.AddSeconds(8)
    do {
    $r=New-Object EntryCapture+Rect
    $hwnd=$process.MainWindowHandle
    [void][EntryCapture]::GetWindowRect($hwnd,[ref]$r)
    $image=[Drawing.Bitmap]::new($r.Right-$r.Left,$r.Bottom-$r.Top)
    $graphics=[Drawing.Graphics]::FromImage($image)
    $dc=$graphics.GetHdc()
    try{if(![EntryCapture]::PrintWindow($hwnd,$dc,2)){throw '窗口捕获失败'}}
    finally{$graphics.ReleaseHdc($dc);$graphics.Dispose()}
    try{
        if($expected){
            $rect=$open.Current.BoundingRectangle
            $pixel=$image.GetPixel([int]($rect.Left-$r.Left+$rect.Width*0.7),[int]($rect.Top-$r.Top+$rect.Height/2))
            if($pixel.R -ne $expected.R -or $pixel.G -ne $expected.G -or $pixel.B -ne $expected.B){
                Start-Sleep -Milliseconds 90
                continue
            }
        }
        $image.Save((Join-Path $evidenceDir $file),[Drawing.Imaging.ImageFormat]::Png)
        return
    }
    finally{$image.Dispose()}
    } while([DateTime]::UtcNow -lt $deadline)
    throw "窗口未绘制目标主题 $themeName，采样为 $pixel"
}
try{
    Start-Entry
    Expect ((Get-Theme) -eq 'Chromatic Pro') '新工作区入口默认 Chromatic Pro'
    Expect (!(Test-Path -LiteralPath $db)) '显示入口时未创建数据库'
    Expect (!(Find-Node $nameProperty '合成演示')) '入口无演示工作区选项'
    Save-Window 'Chromatic Pro.png' 'Chromatic Pro'
    foreach($style in @('Fluent Aurora','Midnight Intelligence')){
        Set-Theme $style
        Save-Window "$style.png" $style
        Expect ((Get-Theme) -eq $style) "入口主题可切换到 $style"
    }
    [void][IO.Directory]::CreateDirectory($data)
    $occupied=[IO.FileStream]::new($db,[IO.FileMode]::CreateNew,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None,4096,[IO.FileOptions]::DeleteOnClose)
    try{
        Click $open
        [void](Await {Find-Node $nameProperty '工作区打开失败'} '打开失败提示')
        Expect ($open.Current.IsEnabled -and !(Test-Path (Join-Path $data 'workspace.key'))) '失败后可重试且未生成替代密钥'
    }finally{$occupied.Dispose()}
    Click $open
    $master=Await {Find-Node $nameProperty '主档案，0 位客户，当前分类'} '打开空的普通客户主档'
    Expect ((Get-Content -Encoding utf8 -Raw (Join-Path $data 'qa.store')) -match ' 普通 ') '进入普通工作区且客户数为零'
    $hot=Find-Node $nameProperty '热聊，0 位客户'
    $vip=Find-Node $nameProperty 'VIP，0 位客户'
    $m=$master.Current.BoundingRectangle;$h=$hot.Current.BoundingRectangle;$v=$vip.Current.BoundingRectangle
    Expect ($m.Left -lt $h.Left -and $h.Left -lt $v.Left -and $m.Top -eq $h.Top -and $h.Top -eq $v.Top) '宽表格实际位置为主档案、热聊、VIP'
    Click $hot
    [void](Await {Find-Node $nameProperty '热聊，0 位客户，当前分类'} '热聊名单可打开')
    Click $vip
    [void](Await {Find-Node $nameProperty 'VIP，0 位客户，当前分类'} 'VIP 名单可打开')
    Expect (!(Find-Node $nameProperty '打开双账号演示')) '普通工作区无打开演示菜单'
    [void]$process.CloseMainWindow()
    if(!$process.WaitForExit(12000)){throw '测试窗口未关闭'}
    Start-Entry
    Expect ((Get-Theme) -eq 'Midnight Intelligence') '重启入口沿用所选深色主题'
    Click $open
    [void](Await {Find-Node $nameProperty '主档案，0 位客户，当前分类'} '重新进入原工作区')
    Expect ($true) '重开同一普通工作区成功'
    Save-Window '客户分类.png'
    [pscustomobject]@{passed=$results;workspaceKind='普通';process=$exePath}|ConvertTo-Json -Depth 3|Set-Content -Encoding utf8 (Join-Path $evidenceDir 'entry-check.json')
    $results
}finally{
    if($process -and !$process.HasExited){[void]$process.CloseMainWindow();if(!$process.WaitForExit(8000)){$process.Kill()}}
}
