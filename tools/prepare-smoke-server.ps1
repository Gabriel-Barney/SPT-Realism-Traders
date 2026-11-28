param(
    # SPT 4.1.6 SPT_Runtime directory; defaults to the SPT_RUNTIME_PATH environment variable.
    [string]$SptRuntimePath = $env:SPT_RUNTIME_PATH,
    # Fresh directory for this isolated server; must not exist yet.
    [string]$Destination = '',
    [int]$Port = 6987,
    # Folder names under <SptRuntimePath>\user\mods to copy alongside this mod (e.g. modded traders).
    [string[]]$ExtraMods = @(),
    [switch]$SkipFika
)
$ErrorActionPreference = 'Stop'
if (!$SptRuntimePath) { throw 'Pass -SptRuntimePath or set SPT_RUNTIME_PATH to an SPT 4.1.6 SPT_Runtime directory.' }
$root = Split-Path $PSScriptRoot -Parent
if (!$Destination) { $Destination = Join-Path $root 'artifacts\smoke-server' }
if (Test-Path -LiteralPath $Destination) { throw 'Smoke server already exists; use a fresh directory for a new isolated run.' }
if ($Port -lt 1024 -or $Port -gt 65535 -or $Port -eq 6969) { throw 'Use a free port other than the default SPT port 6969.' }
function Write-Json($path, $value) {
    # UTF-8 without BOM on both Windows PowerShell 5.1 and PowerShell 7.
    [IO.File]::WriteAllText($path, ($value | ConvertTo-Json -Depth 30), [Text.UTF8Encoding]::new($false))
}
New-Item -ItemType Directory -Path $Destination | Out-Null
Get-ChildItem -LiteralPath $SptRuntimePath -File | Where-Object { $_.Extension -in @('.dll','.exe','.json') } | Copy-Item -Destination $Destination
Copy-Item -LiteralPath (Join-Path $SptRuntimePath 'SPT_Data') -Destination $Destination -Recurse
$mods = Join-Path $Destination 'user\mods'
New-Item -ItemType Directory -Force -Path $mods | Out-Null
$version = ([xml](Get-Content -LiteralPath (Join-Path $root 'src\Realism.TraderShortages\Realism.TraderShortages.csproj') -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Copy-Item -LiteralPath (Join-Path $root "artifacts\Realism-Trader-Shortages-$version\SPT_Runtime\user\mods\Realism.TraderShortages") -Destination $mods -Recurse
foreach ($mod in $ExtraMods) {
    $source = Join-Path $SptRuntimePath "user\mods\$mod"
    if (!(Test-Path -LiteralPath $source)) { throw "Extra mod not found: $source" }
    Copy-Item -LiteralPath $source -Destination $mods -Recurse
}
$fika = Join-Path $SptRuntimePath 'user\mods\fika-server'
if (!$SkipFika -and (Test-Path -LiteralPath $fika)) {
    Copy-Item -LiteralPath $fika -Destination $mods -Recurse
    $fikaConfigFile = Join-Path $mods 'fika-server\assets\configs\fika.jsonc'
    $fikaConfig = Get-Content -LiteralPath $fikaConfigFile -Raw | ConvertFrom-Json
    $fikaConfig.server.SPT.http.ip = '127.0.0.1'; $fikaConfig.server.SPT.http.backendIp = '127.0.0.1'
    $fikaConfig.server.SPT.http.port = $Port; $fikaConfig.server.SPT.http.backendPort = $Port
    $fikaConfig.server.webhook.enabled = $false
    $fikaConfig.headless.profiles.amount = 1
    $fikaConfig.headless.scripts.generate = $false
    Write-Json $fikaConfigFile $fikaConfig
}
$httpFile = Join-Path $Destination 'SPT_Data\configs\http.json'
$http = Get-Content -LiteralPath $httpFile -Raw | ConvertFrom-Json
$http.ip = '127.0.0.1'; $http.backendIp = '127.0.0.1'; $http.port = $Port; $http.backendPort = $Port
Write-Json $httpFile $http
$stockFile = Join-Path $mods 'Realism.TraderShortages\config\config.json'
$stock = Get-Content -LiteralPath $stockFile -Raw | ConvertFrom-Json
$stock.RefreshSecondsMin = 60; $stock.RefreshSecondsMax = 60
Write-Json $stockFile $stock
Write-Output "Isolated server prepared at $Destination on 127.0.0.1:$Port; no game profiles copied."
