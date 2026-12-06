param([Parameter(Mandatory)][string]$Executable)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$qa=& (Join-Path $PSScriptRoot '../tools/New-QaWorkspace.ps1')
$project=Join-Path $PSScriptRoot 'WorkflowChecks.csproj'
$qaArgs=$qa.Arguments
dotnet run -c Release --project $project -- --prepare-reset-ui @qaArgs
if($LASTEXITCODE -ne 0){throw 'Isolated reset fixtures failed'}
$start=[Diagnostics.ProcessStartInfo]::new((Resolve-Path -LiteralPath $Executable).Path)
$start.UseShellExecute=$false
$start.WorkingDirectory=$qa.Root
$start.EnvironmentVariables['WSNEXUS_QA_ONLY']='1'
foreach($arg in (@('--ui-check','--local-entry-check')+$qa.Arguments)){$start.ArgumentList.Add($arg)}
$p=[Diagnostics.Process]::Start($start)
try{
    function Await($query,$description){
        $until=[DateTime]::UtcNow.AddSeconds(35)
        do{
            if($p.HasExited){throw "Client exited during $description"}
            try{$value=& $query;if($value){return $value}}catch [Windows.Automation.ElementNotAvailableException]{}
            Start-Sleep -Milliseconds 120
        }while([DateTime]::UtcNow -lt $until)
        throw "Missing UI state: $description"
    }
    $root=Await {$p.Refresh();if($p.MainWindowHandle -ne [IntPtr]::Zero){[Windows.Automation.AutomationElement]::FromHandle($p.MainWindowHandle)}} 'isolated client'
    if($root.Current.ProcessId -ne $p.Id){throw "Unexpected test window"}
    $id=[Windows.Automation.AutomationElement]::AutomationIdProperty
    $name=[Windows.Automation.AutomationElement]::NameProperty
    function Find($property,$text){
        $root.FindFirst([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.PropertyCondition]::new($property,$text))
    }
    function Click($node){$node.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
    function ReadData($expected){
        dotnet run --no-build -c Release --project $project -- --verify-reset-ui $expected @qaArgs
        if($LASTEXITCODE -ne 0){throw "Unexpected database state $expected"}
    }
    Click (Await {Find $id 'ResetData'} 'reset entry')
    $confirm=Await {Find $name '确认清空'} 'confirmation'
    if($confirm.Current.IsEnabled){throw 'Empty confirmation was accepted'}
    $field=Await {Find $id 'ResetConfirmation'} 'confirmation input'
    $field.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('清空')
    if($confirm.Current.IsEnabled){throw 'Partial phrase was accepted'}
    Click (Find $name '取消')
    ReadData 'full'
    Click (Await {Find $id 'ResetData'} 'reset entry again')
    $field=Await {Find $id 'ResetConfirmation'} 'confirmation input'
    $field.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('清空当前资料库')
    Click (Await {$c=Find $name '确认清空';if($c -and $c.Current.IsEnabled){$c}} 'confirmed reset')
    [void](Await {Find $name '资料库已清空，可以打开工作区。'} 'committed reset')
    ReadData 'empty'
    "PASS native cancel, partial phrase, confirmed reset, independent database reopen ($($qa.Root))"
}finally{
    if(!$p.HasExited){[void]$p.CloseMainWindow();if(!$p.WaitForExit(6000)){$p.Kill()}}
}
