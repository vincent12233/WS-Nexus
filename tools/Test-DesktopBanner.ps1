param([Parameter(Mandatory)][int]$AppId,[Parameter(Mandatory)][string]$OutputDir,[ValidateSet('failure','groups')][string]$Kind,[switch]$UseVisible)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing,System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class NativeBannerInput {
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr mode);
 [StructLayout(LayoutKind.Sequential)] public struct Point {public int x,y; public Point(int x,int y){this.x=x;this.y=y;}}
 [DllImport("user32.dll")] public static extern bool SetPhysicalCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern bool GetPhysicalCursorPos(out Point p);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPhysicalPoint(Point p);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [StructLayout(LayoutKind.Sequential)] public struct Rect {public int left,top,right,bottom;}
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h,uint flag);
 public static Rect Bounds(int x,int y){Rect r;GetWindowRect(GetAncestor(WindowFromPhysicalPoint(new Point(x,y)),2),out r);return r;}
 public static int Owner(int x,int y){uint pid;GetWindowThreadProcessId(WindowFromPhysicalPoint(new Point(x,y)),out pid);return (int)pid;}
 [DllImport("user32.dll")] public static extern void mouse_event(uint f,uint x,uint y,uint data,UIntPtr extra);
 [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr hwnd,int n);
}
'@
[void][NativeBannerInput]::SetThreadDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName System.Runtime.WindowsRuntime
$null=[Windows.Media.Ocr.OcrEngine,Windows.Foundation,ContentType=WindowsRuntime]
$null=[Windows.Storage.StorageFile,Windows.Storage,ContentType=WindowsRuntime]
$null=[Windows.Graphics.Imaging.BitmapDecoder,Windows.Graphics.Imaging,ContentType=WindowsRuntime]
$null=[Windows.Globalization.Language,Windows.Globalization,ContentType=WindowsRuntime]
$asTask=[System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {$_.Name -eq 'AsTask' -and $_.IsGenericMethod -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1'} | Select-Object -First 1
function AwaitWin($operation,[type]$type){$task=$asTask.MakeGenericMethod($type).Invoke($null,@($operation));$task.Wait();$task.Result}
$engine=[Windows.Media.Ocr.OcrEngine]::TryCreateFromLanguage([Windows.Globalization.Language]::new('zh-Hans-CN'))
function Recognize($path){
 $file=AwaitWin ([Windows.Storage.StorageFile]::GetFileFromPathAsync($path)) ([Windows.Storage.StorageFile])
 $stream=AwaitWin ($file.OpenReadAsync()) ([Windows.Storage.Streams.IRandomAccessStreamWithContentType,Windows.Storage.Streams,ContentType=WindowsRuntime])
 try{
 $decoder=AwaitWin ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($stream)) ([Windows.Graphics.Imaging.BitmapDecoder])
 $software=AwaitWin ($decoder.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap,Windows.Graphics.Imaging,ContentType=WindowsRuntime])
 try{AwaitWin ($engine.RecognizeAsync($software)) ([Windows.Media.Ocr.OcrResult,Windows.Foundation,ContentType=WindowsRuntime])}finally{$software.Dispose()}
 }finally{$stream.Dispose()}
}

$process=Get-Process -Id $AppId
$ready=[Diagnostics.Stopwatch]::StartNew()
do{
 $process.Refresh()
 if($process.HasExited){throw '演示窗口已退出。'}
 if($process.MainWindowHandle -ne [IntPtr]::Zero){break}
 Start-Sleep -Milliseconds 120
}while($ready.Elapsed.TotalSeconds -lt 12)
$window=[Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
$scope=[Windows.Automation.TreeScope]::Descendants
function ByName($view,$name){$view.FindFirst($scope,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty,$name))}
$trigger=if($Kind -eq 'groups'){'演示群组提醒'}else{'演示接收失败'}
$button=ByName $window $trigger
if(!$button){throw '必须使用单独的横幅合成演示窗口。'}
$OutputDir=[IO.Directory]::CreateDirectory($OutputDir).FullName
$sample=Join-Path $OutputDir "$Kind.sample.png"
[void][NativeBannerInput]::ShowWindowAsync($process.MainWindowHandle,9)
[void](New-Object -ComObject WScript.Shell).AppActivate($AppId)
$area=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$size=[Drawing.Size]::new([Math]::Min(650,$area.Width),[Math]::Min(450,$area.Height))
$left=$area.Right-$size.Width;$top=$area.Bottom-$size.Height
function ReadScreen {
 $tx=$area.Right-125;$ty=$area.Bottom-72
 $hostProcess=Get-Process -Id ([NativeBannerInput]::Owner($tx,$ty)) -ErrorAction SilentlyContinue
 if($hostProcess.ProcessName -notin 'ShellExperienceHost','ShellHost','explorer'){return}
 $bounds=[NativeBannerInput]::Bounds($tx,$ty)
 $width=$bounds.right-$bounds.left;$height=$bounds.bottom-$bounds.top
 if($width -ge 250 -and $width -le 750 -and $height -ge 72 -and $height -le 360){
  $script:left=$bounds.left;$script:top=$bounds.top;$script:size=[Drawing.Size]::new($width,$height)
 }else{
  $script:left=$area.Right-480;$script:top=$area.Bottom-152;$script:size=[Drawing.Size]::new(468,146)
 }
 $bmp=[Drawing.Bitmap]::new($size.Width,$size.Height)
 $g=[Drawing.Graphics]::FromImage($bmp)
 try{$g.CopyFromScreen($left,$top,0,0,$size);$bmp.Save($sample,[Drawing.Imaging.ImageFormat]::Png)}finally{$g.Dispose();$bmp.Dispose()}
 Recognize $sample
}
function FirstBox($line) {
 $rects=$line.Words.BoundingRect
 [Drawing.RectangleF]::new(@($rects.X)[0],@($rects.Y)[0],@($rects.Width)[0],@($rects.Height)[0])
}
function MatchBanner($ocr) {
 $brand=@($ocr.Lines|Where-Object {($_.Text -replace '\s','') -match '^WSNexus$'} |Select-Object -Last 1)
 if(!$brand){return}
 $header=FirstBox $brand[0]
 foreach($line in $ocr.Lines){
  $bounds=FirstBox $line
  if($bounds.Y -lt $header.Bottom -or $bounds.Y -gt $header.Y+160 -or [Math]::Abs($bounds.X-$header.X) -gt 100){continue}
  $value=$line.Text -replace '\s',''
  if(($Kind -eq 'failure' -and $value -match '(json|失败原因)') -or ($Kind -eq 'groups' -and $value -match '周三.*(组|提醒)')){
   return [pscustomobject]@{Header=$header;ScreenX=$left+$header.X;Body=$bounds;Text=$value}
  }
 }
}
$match=MatchBanner (ReadScreen)
if($match -and !$UseVisible){throw '请等上一条同类型横幅消失后再运行。'}
if(!$match){$button.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
$timer=[Diagnostics.Stopwatch]::StartNew()
while($timer.Elapsed.TotalSeconds -lt 32 -and !$match){$match=MatchBanner (ReadScreen);if(!$match){Start-Sleep -Milliseconds 140}}
if(!$match){if(Test-Path -LiteralPath $sample){Remove-Item -LiteralPath $sample};throw '未在桌面识别到 WS Nexus 原生横幅。'}
# After OCR identifies the toast, keep its native window as the target during animation.
$px=[int]($left+$match.Body.X+60);$py=[int]($top+$match.Body.Y+5)
$hwnd=[NativeBannerInput]::GetAncestor([NativeBannerInput]::WindowFromPhysicalPoint([NativeBannerInput+Point]::new($px,$py)),2)
$owner=Get-Process -Id ([NativeBannerInput]::Owner($px,$py))
if($owner.ProcessName -notin 'ShellExperienceHost','ShellHost','explorer'){throw '横幅不属于 Windows 通知进程。'}
[void][NativeBannerInput]::SetPhysicalCursorPos($px,$py)
Start-Sleep -Milliseconds 350
$rect=New-Object NativeBannerInput+Rect
[void][NativeBannerInput]::GetWindowRect($hwnd,[ref]$rect)
$w=$rect.right-$rect.left;$h=$rect.bottom-$rect.top
if($w -ge 250 -and $w -le 750 -and $h -ge 72 -and $h -le 360){
 $x=[Math]::Max(0,$rect.left+22);$y=[Math]::Max(0,$rect.top+22)
 $crop=[Drawing.Bitmap]::new($w-44,$h-44)
 $g=[Drawing.Graphics]::FromImage($crop)
 try{$g.CopyFromScreen($x,$y,0,0,$crop.Size);$crop.Save((Join-Path $OutputDir "$Kind.png"),[Drawing.Imaging.ImageFormat]::Png)}
 finally{$g.Dispose();$crop.Dispose()}
 $px=[int]($rect.left+$w*0.5);$py=[int]($rect.top+$h*0.63)
}else{
 $img=[Drawing.Bitmap]::FromFile($sample)
 try{
  $x=[Math]::Max(0,[int]$match.Body.X-12);$y=[Math]::Max(0,[int]$match.Header.Y-12)
  $crop=$img.Clone([Drawing.Rectangle]::new($x,$y,$img.Width-$x-4,[Math]::Min([int]($match.Body.Y-$y+32),$img.Height-$y)),$img.PixelFormat)
  try{$crop.Save((Join-Path $OutputDir "$Kind.png"),[Drawing.Imaging.ImageFormat]::Png)}finally{$crop.Dispose()}
 }finally{$img.Dispose()}
}
Remove-Item -LiteralPath $sample
# Use a physical click on the recognized toast, not an invocation of the application's handler.
if(![NativeBannerInput]::SetPhysicalCursorPos($px,$py)){throw '无法定位桌面指针。'}
Start-Sleep -Milliseconds 140
$point=New-Object NativeBannerInput+Point
[void][NativeBannerInput]::GetPhysicalCursorPos([ref]$point)
$owner=Get-Process -Id ([NativeBannerInput]::Owner($px,$py))
"Banner point ($px,$py); pointer ($($point.x),$($point.y)); owner $($owner.ProcessName) $($owner.Id)"
if($owner.ProcessName -notin 'ShellExperienceHost','ShellHost','explorer','ShellExperienceHostBroker'){throw '横幅下方的窗口没有通过系统进程核对。'}
[NativeBannerInput]::mouse_event(2,0,0,0,[UIntPtr]::Zero)
Start-Sleep -Milliseconds 75
[NativeBannerInput]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
$timer.Restart();$selected=$null
do{
 $list=$window.FindFirst($scope,[Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::AutomationIdProperty,'Items'))
 if($list){
  $selection=$list.GetCurrentPattern([Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection()
  if($selection.Count -gt 0){
   $names=@($selection[0].FindAll($scope,[Windows.Automation.Condition]::TrueCondition)|ForEach-Object {$_.Current.Name})
   if(($Kind -eq 'failure' -and ($names -match '提醒演示-\d+\.json') -and ($names -match '普通 B') -and (ByName $window '返回账号管理')) -or
     ($Kind -eq 'groups' -and ($names -match '专用 B / BANNER-DEMO') -and ($names -match '进群|退群'))){$selected=$names;break}
  }
 }
 Start-Sleep -Milliseconds 120
}while($timer.Elapsed.TotalSeconds -lt 8)
if(!$selected){throw '已识别并点击桌面横幅，但未验证到对应的选中记录。'}
[pscustomobject]@{event=$Kind;processId=$AppId;sender=$owner.ProcessName;desktopText=$match.Text;selectedRow=$selected;localTime=(Get-Date -Format o)} |
 ConvertTo-Json |Set-Content -Encoding UTF8 (Join-Path $OutputDir "$Kind.json")
$selected
