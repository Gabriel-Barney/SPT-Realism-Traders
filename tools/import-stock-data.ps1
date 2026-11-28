param([string]$UpstreamRoot = 'F:\Mod Projects\Main Project\SPT Realism\Realism-Mod-1.6.4-SPT-3.11.0\user\mods\SPT-Realism')
$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot '..\src\Realism.TraderShortages\db'
$source = Get-Content -LiteralPath (Join-Path $UpstreamRoot 'src\traders\traders.ts') -Raw
$enums = Get-Content -LiteralPath (Join-Path $UpstreamRoot 'src\utils\enums.ts') -Raw
$arrays = Get-Content -LiteralPath (Join-Path $UpstreamRoot 'src\utils\arrays.ts') -Raw
$ids = @{}
foreach ($match in [regex]::Matches($enums, '(\w+)\s*=\s*"([a-f0-9]{24}|Caliber[^"]+)"')) { $ids[$match.Groups[1].Value] = $match.Groups[2].Value }
$categories = [ordered]@{}
function Add-Rule($id, [double]$perPlayer, [double]$fixed = 0, [double]$loyalty = 0, [double]$minimum = 0) {
    $categories[$id] = [ordered]@{Minimum=$minimum; MaximumPerPlayer=$perPlayer; MaximumFixed=$fixed; LoyaltyAdd=$loyalty; CanShortage=$true; StockModifiers=$true}
}
foreach ($name in @('weaponParentIDs','modParentIDs','gearParentIDs','barterParentIDs','keyParentIDs')) {
    $body = [regex]::Match($arrays, ('static ' + $name + ' = \[([\s\S]*?)\]')).Groups[1].Value
    if (!$body) { throw "Missing upstream array $name" }
    foreach ($match in [regex]::Matches($body, '"([a-f0-9]{24})"')) {
        Add-Rule $match.Groups[1].Value 1 0 $(if ($name -eq 'barterParentIDs') { 1 } else { 0 })
    }
}
foreach ($name in @('NIGHTVISION','SPECIAL_SCOPE','THEMALVISION','PORTABLE_RANGE_FINDER','COMPASS','SIMPLE_CONTAINER','LOCKABLE_CONTAINER')) { Add-Rule $ids[$name] 1 }
foreach ($name in @('MAP','STIMULATOR','THROW_WEAPON')) { Add-Rule $ids[$name] 1 0 1 }
foreach ($name in @('DRUGS','MEDICAL','MEDKIT')) { Add-Rule $ids[$name] 2 0 1 }
foreach ($name in @('AMMO_BOX','FOOD','DRINK')) { Add-Rule $ids[$name] 0 2 1 }
Add-Rule $ids['SPEC_ITEM'] 4 0 1 3
$ammo = [ordered]@{}
$pattern = 'randomizeAmmoStockHelper\(item, Calibers\.(\w+), (\d+) \* modConfig.rand_stackable_modifier \* llStackableFactor, (\d+) \* modConfig.rand_stackable_modifier \* llStackableFactor, (\d+) - llOutOfStockFactor(?:, (\d+))?(?:, (\d+))?\)'
foreach ($match in [regex]::Matches($source, $pattern)) {
    $ammo[$ids[$match.Groups[1].Value]] = [ordered]@{
        Minimum=[double]$match.Groups[2].Value; Maximum=[double]$match.Groups[3].Value; Ammo=$true; CanShortage=$true;
        Chance=[double]$match.Groups[4].Value; PenThreshold=$(if ($match.Groups[5].Success) { [double]$match.Groups[5].Value } else { 0 });
        DamageThreshold=$(if ($match.Groups[6].Success) { [double]$match.Groups[6].Value } else { 0 })
    }
}
if ($ammo.Count -ne 26) { throw "Expected 26 upstream caliber rules, found $($ammo.Count)" }
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$categories | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $destination 'category-rules.json') -Encoding utf8
$ammo | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $destination 'ammo-rules.json') -Encoding utf8
@{ TraderSourceSha256=(Get-FileHash -LiteralPath (Join-Path $UpstreamRoot 'src\traders\traders.ts')).Hash.ToLowerInvariant(); Author='Fontaine'; SourceRelease='Realism 1.6.4 for SPT 3.11.0'; CategoryRules=$categories.Count; CaliberRules=$ammo.Count } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $destination 'source.json') -Encoding utf8
Write-Output "Imported $($categories.Count) categories and $($ammo.Count) calibers."
