param(
    # SPT 4.1.6 SPT_Runtime directory; defaults to the SPT_RUNTIME_PATH environment variable.
    [string]$SptRuntimePath = $env:SPT_RUNTIME_PATH,
    # dotnet executable; defaults to SPT_DOTNET_PATH, then dotnet on PATH.
    [string]$DotnetPath = $env:SPT_DOTNET_PATH,
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
if (!$SptRuntimePath) { throw 'Pass -SptRuntimePath or set SPT_RUNTIME_PATH to an SPT 4.1.6 SPT_Runtime directory.' }
if (!$DotnetPath) { $DotnetPath = (Get-Command dotnet -ErrorAction Stop).Source }
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.build-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$project = Join-Path $PSScriptRoot 'src\Realism.TraderShortages\Realism.TraderShortages.csproj'
$tests = Join-Path $PSScriptRoot 'tests\Realism.TraderShortages.Tests\Realism.TraderShortages.Tests.csproj'
& $DotnetPath build $project -c Release --nologo -p:UseSharedCompilation=false "-p:SptRuntimePath=$SptRuntimePath"
if ($LASTEXITCODE -ne 0) { throw 'Mod build failed.' }
if (!$SkipTests) {
    & $DotnetPath build $tests -c Release --nologo -p:UseSharedCompilation=false "-p:SptRuntimePath=$SptRuntimePath"
    if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }
    & $DotnetPath (Join-Path $PSScriptRoot 'tests\Realism.TraderShortages.Tests\bin\Release\net10.0\Realism.TraderShortages.Tests.dll') $SptRuntimePath
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (!$version) { throw 'Version not found in the mod .csproj.' }
$packageRoot = Join-Path $PSScriptRoot "artifacts\Realism-Trader-Shortages-$version"
$package = Join-Path $packageRoot 'SPT_Runtime\user\mods\Realism.TraderShortages'
New-Item -ItemType Directory -Force -Path $package | Out-Null
$output = Join-Path $PSScriptRoot 'src\Realism.TraderShortages\bin\Release\net10.0'
foreach ($entry in @('Realism.TraderShortages.dll','LICENSE.upstream.txt','PROVENANCE.md')) {
    Copy-Item -LiteralPath (Join-Path $output $entry) -Destination $package -Force
}
foreach ($entry in @('config','db')) {
    $destination = Join-Path $package $entry
    New-Item -ItemType Directory -Force -Path $destination | Out-Null
    Copy-Item -Path (Join-Path $output "$entry\*") -Destination $destination -Recurse -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md') -Destination $packageRoot -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'VALIDATION.md') -Destination $packageRoot -Force
$zip = Join-Path $PSScriptRoot "artifacts\Realism-Trader-Shortages-$version.zip"
# Windows PowerShell 5.1 (Compress-Archive and ZipFile.CreateFromDirectory) writes backslash entry
# names, which other extractors and Linux servers treat as file names. Write '/' paths explicitly.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
$archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
try {
    $base = (Resolve-Path -LiteralPath $packageRoot).Path.TrimEnd('\') + '\'
    foreach ($file in Get-ChildItem -LiteralPath $packageRoot -Recurse -File) {
        $name = $file.FullName.Substring($base.Length).Replace('\', '/')
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $name, [IO.Compression.CompressionLevel]::Optimal)
    }
}
finally { $archive.Dispose() }
Write-Output "Built package: $zip"
