[CmdletBinding()]
param([Parameter(Mandatory)][string]$Directory,[Parameter(Mandatory)][int]$ExitCode)
$ErrorActionPreference='Stop'
if($ExitCode -ne 0 -or (Test-Path -LiteralPath "$Directory/design/preview-error.txt")){throw 'Native center process failed'}
$observed=@(Get-Content -LiteralPath "$Directory/center-checks.json" -Raw -Encoding utf8|ConvertFrom-Json)
$expected=@(Get-Content -LiteralPath "$PSScriptRoot/center-suite.json" -Raw -Encoding utf8|ConvertFrom-Json)
if($observed.Count -ne $expected.Count -or (Compare-Object $observed $expected)){throw 'Missing or unexpected center assertions'}
function Confirm-Screenshot([string]$path){
    $stream=[IO.File]::OpenRead($path)
    try{
        $buffer=[byte[]]::new(24)
        if($stream.Length -le 1000 -or $stream.Read($buffer,0,24) -ne 24 -or [Convert]::ToHexString($buffer[0..7]) -cne '89504E470D0A1A0A'){throw "Invalid screenshot $path"}
    }finally{$stream.Dispose()}
}
$pages=@(Get-Content -LiteralPath "$Directory/migration/pages.json" -Raw -Encoding utf8|ConvertFrom-Json)
$mapped=@($expected|Where-Object{$_ -like '页面入口 · *'})
if($pages.Count -ne 49 -or (Compare-Object $mapped @($pages|ForEach-Object{"页面入口 · $($_.page.Route) / $($_.page.Tab)"}))){throw 'Incomplete page migration'}
foreach($page in $pages){
    if($page.passed -isnot [bool] -or !$page.passed -or $page.screenshot -cne "$($page.page.Route)-$($page.page.Tab).png"){throw 'Invalid page evidence'}
    Confirm-Screenshot "$Directory/migration/$($page.screenshot)"
}
$boards=@('运营总览','消息工作台','群组监控','客户运营中心','业务管理','AI 与翻译','数据分析','自动化中心','系统管理','进退群','指定消息阅读','入金核实','规则执行历史','语言资源','配置与诊断')
foreach($theme in @('light','top','dark')){foreach($board in $boards){Confirm-Screenshot "$Directory/centers/$theme-$board.png"}}
[pscustomobject]@{Passed=$true;Exit=$ExitCode;Tests=$observed.Count;Screenshots=$boards.Count*3;Migrated=$pages.Count;Evidence=$Directory}
