[CmdletBinding()]
param([ValidateSet('Learn','DeepWiki','Context7')][string[]]$Service = @('Learn','DeepWiki','Context7'))

$ErrorActionPreference = 'Stop'
$servers = @{
    Learn = @{ Url = 'https://learn.microsoft.com/api/mcp'; Tool = 'microsoft_docs_search'; Arguments = @{ query = 'WinUI 3 desktop' } }
    DeepWiki = @{ Url = 'https://mcp.deepwiki.com/mcp'; Tool = 'read_wiki_structure'; Arguments = @{ repoName = 'microsoft/WinUI-Gallery' } }
    Context7 = @{ Url = 'https://mcp.context7.com/mcp'; Tool = 'resolve-library-id'; Arguments = @{ libraryName = 'sqlite'; query = 'SQLite transactions' } }
}
$configPath = Join-Path (Split-Path $PSScriptRoot -Parent) '.codex/config.toml'
$config = Get-Content -Raw -LiteralPath $configPath
$configNames = @{ Learn='microsoft_learn'; DeepWiki='deepwiki'; Context7='context7' }
function Invoke-Rpc($url, $headers, $request) {
    $response = Invoke-WebRequest -Uri $url -Method Post -Headers $headers -ContentType 'application/json' -TimeoutSec 35 -Body ($request | ConvertTo-Json -Depth 8 -Compress)
    if ($response.Headers['Mcp-Session-Id']) { $headers['Mcp-Session-Id'] = $response.Headers['Mcp-Session-Id'][0] }
    if (!$request.ContainsKey('id')) { return }
    $body = [string]$response.Content
    if ($body.TrimStart().StartsWith('{')) { $messages = @($body) }
    else { $messages = @($body -split '\r?\n' | Where-Object { $_ -match '^data:\s*\{' } | ForEach-Object { $_ -replace '^data:\s*','' }) }
    foreach ($message in $messages) {
        $reply = $message | ConvertFrom-Json
        if ($reply.id -ne $request.id) { continue }
        if ($reply.error) { throw $reply.error.message }
        return $reply.result
    }
    throw "No JSON-RPC response for id $($request.id)"
}
$failed = $false
foreach ($name in $Service) {
    try {
        $server = $servers[$name]
        # Only query the reviewed public endpoint. Never send queries to a URL substituted in a local config.
        $section = [regex]::Match($config, "(?ms)^\[mcp_servers\.$($configNames[$name])\]\s*\r?\n(?<body>.*?)(?=^\[|\z)").Groups['body'].Value
        $url = [regex]::Match($section,'(?m)^url\s*=\s*"([^"]+)"\s*$').Groups[1].Value
        $allowed = [regex]::Match($section,'(?m)^enabled_tools\s*=\s*\[(.*?)\]\s*$').Groups[1].Value
        if ($url -cne $server.Url -or $allowed -notlike ('*"'+$server.Tool+'"*')) { throw 'Project URL or tool allowlist differs from probe' }
        if ($name -eq 'Context7' -and $allowed -notlike '*"query-docs"*') { throw 'Project configuration does not enable query-docs' }
        $headers = @{ Accept = 'application/json, text/event-stream' }
        $init = Invoke-Rpc $server.Url $headers @{jsonrpc='2.0'; id=1; method='initialize'; params=@{ protocolVersion='2025-03-26'; capabilities=@{}; clientInfo=@{name='ws-nexus-doc-probe';version='1.0'} }}
        $headers['MCP-Protocol-Version'] = $init.protocolVersion
        Invoke-Rpc $server.Url $headers @{jsonrpc='2.0';method='notifications/initialized'}
        $catalog = Invoke-Rpc $server.Url $headers @{jsonrpc='2.0';id=2;method='tools/list';params=@{}}
        $tool = $catalog.tools | Where-Object name -eq $server.Tool
        if (!$tool) { throw "Tool missing. Advertised: $($catalog.tools.name -join ', ')" }
        $result = Invoke-Rpc $server.Url $headers @{jsonrpc='2.0';id=3;method='tools/call';params=@{name=$tool.name;arguments=$server.Arguments}}
        $payload = ($result.content.text -join ' ').Trim()
        if ($result.isError -or !$payload -or $payload -match '(?i)rate limit exceeded|invalid api key|unauthorized|^error:') { throw "Tool returned error: $($payload.Substring(0,[Math]::Min(160,$payload.Length)))" }
        $expected = @{Learn='(?i)winui|windows app';DeepWiki='(?i)gallery';Context7='(?i)sqlite'}
        if ($payload -notmatch $expected[$name]) { throw 'Response does not answer public test query' }
        [pscustomobject]@{Service=$name;Version=$init.serverInfo.version;Protocol=$init.protocolVersion;Tool=$tool.name;Characters=$payload.Length;Status='PASS'}
        if ($name -eq 'Context7') {
            $match = [regex]::Match($payload, '(?i)(?:library ID|libraryId|/websites)[^\r\n]*?(/[\w.-]+/[\w.-]+)')
            if (!$match.Success) { $match = [regex]::Match($payload,'(/[\w.-]+/[\w.-]*sqlite[\w.-]*)') }
            if (!$match.Success) { throw 'No SQLite library identifier returned' }
            $argsForDocs = @{ libraryId=$match.Groups[1].Value; query='SQLite BEGIN TRANSACTION and ROLLBACK' }
            $docs = Invoke-Rpc $server.Url $headers @{jsonrpc='2.0';id=4;method='tools/call';params=@{name='query-docs';arguments=$argsForDocs}}
            $body = ($docs.content.text -join ' ')
            if ($docs.isError -or $body -notmatch '(?i)rollback' -or $body -notmatch '(?i)transaction' -or $body.Length -lt 120) { throw 'No matching transaction documentation returned' }
            [pscustomobject]@{Service=$name;Version=$init.serverInfo.version;Protocol=$init.protocolVersion;Tool='query-docs';Characters=$body.Length;Status='PASS'}
        }
    } catch { $failed=$true; Write-Warning "$name : $($_.Exception.Message)" }
}
if ($failed) { exit 1 }
