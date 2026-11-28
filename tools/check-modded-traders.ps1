# Live HTTP checks for modded-trader stock against a disposable server made by
#   prepare-smoke-server.ps1 -Destination artifacts\smoke-modded -Port 6988 -ExtraMods <trader mods>
# Runs on Windows PowerShell 5.1 and PowerShell 7. Only talks to 127.0.0.1.
param(
    [int]$Port = 6988,
    # Trader whose own refresh interval was shortened in the disposable copy, to observe a modded restock.
    [string]$RestockTraderId = '6688d464bc40c867f60e7d7e',
    [int]$RestockWaitSeconds = 180
)
$ErrorActionPreference = 'Stop'
if ($Port -eq 6969) { throw 'Refusing to run against the default SPT port; use the disposable smoke server.' }
$BaseUrl = "https://127.0.0.1:$Port"
$root = Split-Path $PSScriptRoot -Parent
$evidence = Join-Path $root 'artifacts\http-modded-traders'
New-Item -ItemType Directory -Force -Path $evidence | Out-Null
Add-Type -AssemblyName System.Net.Http
$handler = New-Object System.Net.Http.HttpClientHandler
$handler.UseCookies = $false
$handler.ServerCertificateCustomValidationCallback = [System.Net.Http.HttpClientHandler]::DangerousAcceptAnyServerCertificateValidator
$client = New-Object System.Net.Http.HttpClient($handler)
$client.Timeout = [TimeSpan]::FromSeconds(60)

function ConvertTo-Zlib([byte[]]$bytes) {
    $memory = New-Object IO.MemoryStream
    $memory.WriteByte(0x78); $memory.WriteByte(0x9C)
    $deflate = New-Object IO.Compression.DeflateStream($memory, [IO.Compression.CompressionMode]::Compress, $true)
    $deflate.Write($bytes, 0, $bytes.Length); $deflate.Dispose()
    [uint32]$a = 1; [uint32]$b = 0
    foreach ($x in $bytes) { $a = ($a + $x) % 65521; $b = ($b + $a) % 65521 }
    $adler = [uint32]($b * 65536 + $a)
    foreach ($shift in 24, 16, 8, 0) { $memory.WriteByte([byte](($adler -shr $shift) -band 0xFF)) }
    return $memory.ToArray()
}
function ConvertFrom-Zlib([byte[]]$bytes) {
    $stream = New-Object IO.MemoryStream(, $bytes)
    [void]$stream.ReadByte(); [void]$stream.ReadByte()
    $deflate = New-Object IO.Compression.DeflateStream($stream, [IO.Compression.CompressionMode]::Decompress)
    $reader = New-Object IO.StreamReader($deflate, [Text.Encoding]::UTF8)
    try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
}
function Send-Game([string]$route, [string]$session, [string]$body = '{}') {
    $message = New-Object System.Net.Http.HttpRequestMessage([System.Net.Http.HttpMethod]::Post, "$BaseUrl$route")
    $message.Content = New-Object System.Net.Http.ByteArrayContent(, (ConvertTo-Zlib ([Text.Encoding]::UTF8.GetBytes($body))))
    $message.Content.Headers.ContentType = New-Object System.Net.Http.Headers.MediaTypeHeaderValue('application/json')
    $message.Headers.Add('Cookie', "PHPSESSID=$session")
    return $client.SendAsync($message)
}
function Read-Response($task, [string]$name) {
    $response = $task.GetAwaiter().GetResult()
    [void]$response.EnsureSuccessStatusCode()
    $text = ConvertFrom-Zlib $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
    $response.Dispose()
    [IO.File]::WriteAllText((Join-Path $evidence "$name.json"), $text, (New-Object Text.UTF8Encoding($false)))
    return $text | ConvertFrom-Json
}
function Invoke-Game($route, $session, $name, $body = '{}') { return Read-Response (Send-Game $route $session $body) $name }
function Get-Data($value) {
    if ($null -ne $value.err -and $value.err -ne 0) { throw "Native SPT route returned error $($value.err): $($value.errmsg)" }
    if ($value.PSObject.Properties.Name -contains 'data') { return $value.data }
    return $value
}
function Assert-True($condition, $label) { if (!$condition) { throw "FAIL: $label" }; Write-Output "PASS: $label" }
function Get-Roots($assort) { @($assort.items | Where-Object { $_.parentId -eq 'hideout' }) }
function Get-StockMap($assort) { $map = @{}; foreach ($o in Get-Roots $assort) { $map[$o._id] = "$($o.upd.StackObjectsCount)|$($o.upd.UnlimitedCount)" }; return $map }
function Test-SameStock($a, $b) {
    $x = Get-StockMap $a; $y = Get-StockMap $b
    if ($x.Count -ne $y.Count) { return $false }
    foreach ($k in $x.Keys) { if ($x[$k] -ne $y[$k]) { return $false } }
    return $true
}
function Test-Rejected($response) {
    if ($response.err -ne 0) { return $true }
    return @($response.data.warnings).Count -gt 0
}

$results = [ordered]@{ Passed = $false; Traders = @() }
try {
    $sessions = @()
    foreach ($number in 1, 2) {
        $username = "ModdedSmoke$number"
        $list = Invoke-Game '/launcher/v2/profiles' 'aaaaaaaaaaaaaaaaaaaaaaaa' "profiles-$number"
        $selected = @($list.Response | Where-Object { $_.username -eq $username })
        if ($selected.Count -eq 0) {
            $registered = Invoke-Game '/launcher/v2/register' 'aaaaaaaaaaaaaaaaaaaaaaaa' "register-$number" (@{ username = $username; edition = 'Standard' } | ConvertTo-Json -Compress)
            $selected = @($registered.Profiles | Where-Object { $_.username -eq $username })
        }
        if ($selected.Count -ne 1) { throw 'Unable to create disposable smoke account.' }
        $session = $selected[0].profileId
        if ($selected[0].wipe) {
            $created = Invoke-Game '/client/game/profile/create' $session "create-$number" (@{ side = 'Usec'; nickname = $username; headId = '5cde96047d6c8b20b577f016'; voiceId = '5fc1223595572123ae7384a3' } | ConvertTo-Json -Compress)
            if ($created.err -ne 0) { throw 'Disposable profile initialization failed.' }
        }
        $sessions += $session
    }

    $status = Invoke-Game '/RealismShortages/GetStatus' $sessions[0] 'status-initial'
    $modded = @($status.Traders | Where-Object { $_.Modded -and $_.Offers -gt 0 })
    Assert-True ($status.Enabled -and $status.TransactionLockInstalled) 'mod enabled with transaction guard'
    Assert-True ($modded.Count -ge 1) "$($modded.Count) modded traders with rolled offers reported"
    Assert-True (@($status.Traders | Where-Object { $_.TraderId -in '579dc571d53a0658a154fbec', '638f541a29ffd1183d187f57', '656f0f98d80a697f855d34b1', '6617beeaa9cfa777ca915b7c' }).Count -eq 0) 'Fence, Lightkeeper, BTR and Ref untouched'

    foreach ($trader in $modded) {
        $tid = $trader.TraderId
        $route = "/client/trading/api/getTraderAssort/$tid"
        $one = Get-Data (Invoke-Game $route $sessions[0] "assort-$tid-player-one")
        $again = Get-Data (Invoke-Game $route $sessions[0] "assort-$tid-player-one-again")
        $two = Get-Data (Invoke-Game $route $sessions[1] "assort-$tid-player-two")
        $roots = Get-Roots $one
        $finite = @($roots | Where-Object { $_.upd.UnlimitedCount -ne $true })
        $soldOut = @($finite | Where-Object { $_.upd.StackObjectsCount -eq 0 })
        Assert-True ($finite.Count -gt 0) "$($trader.Name): $($finite.Count) of $($roots.Count) visible offers have finite stock ($($soldOut.Count) sold out)"
        Assert-True (Test-SameStock $one $again) "$($trader.Name): reopening the trader does not reroll stock"
        Assert-True (Test-SameStock $one $two) "$($trader.Name): both accounts see identical shared stock"
        $results.Traders += [ordered]@{ Id = $tid; Name = $trader.Name; Visible = $roots.Count; Finite = $finite.Count; SoldOut = $soldOut.Count }
    }

    # Purchase checks on a modded trader: one unit, then an oversized request.
    $cash = @(); $pmcs = @()
    foreach ($number in 0, 1) {
        $characters = Get-Data (Invoke-Game '/client/game/profile/list' $sessions[$number] "character-$number")
        $pmc = @($characters | Where-Object { $_.Info.Side -eq 'Usec' })[0]
        $pmcs += $pmc
        $cash += @($pmc.Inventory.items | Where-Object { $_._tpl -eq '5449016a4bdc2d6f028b456f' } | Sort-Object { [double]$_.upd.StackObjectsCount } -Descending)[0]
    }
    $purchase = $null
    foreach ($trader in $modded) {
        $tid = $trader.TraderId
        $assort = Get-Data (Invoke-Game "/client/trading/api/getTraderAssort/$tid" $sessions[0] "purchase-scan-$tid")
        # Single items only (no weapon presets with attached children).
        $parents = @{}; foreach ($item in $assort.items) { if ($item.parentId -ne 'hideout') { $parents[$item.parentId] = $true } }
        $offers = @(Get-Roots $assort | Where-Object {
            $scheme = $assort.barter_scheme.($_._id)
            $_.upd.UnlimitedCount -ne $true -and [double]$_.upd.StackObjectsCount -ge 2 -and $assort.loyal_level_items.($_._id) -eq 1 -and
            @($scheme).Count -eq 1 -and @($scheme[0]).Count -eq 1 -and $scheme[0][0]._tpl -eq '5449016a4bdc2d6f028b456f' -and
            [double]$scheme[0][0].count -gt 0 -and [double]$scheme[0][0].count -lt 20000 -and
            !$parents.ContainsKey($_._id)
        } | Sort-Object { [double]$assort.barter_scheme.($_._id)[0][0].count })
        foreach ($offer in $offers) {
            $price = [double]$assort.barter_scheme.($offer._id)[0][0].count
            $stock = [double]$offer.upd.StackObjectsCount
            $buy = { param($count) @{ data = @(@{ Action = 'TradingConfirm'; type = 'buy_from_trader'; tid = $tid; item_id = $offer._id; count = $count; scheme_id = 0; scheme_items = @(@{ id = $cash[0]._id; count = $price * $count }) }); tm = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() } | ConvertTo-Json -Depth 10 -Compress }
            $oversized = Invoke-Game '/client/game/profile/items/moving' $sessions[0] "purchase-oversized-$tid" (& $buy ($stock + 1))
            $bought = Invoke-Game '/client/game/profile/items/moving' $sessions[0] "purchase-one-$tid" (& $buy 1)
            if (Test-Rejected $bought) { continue }   # e.g. no stash space for this item; try another offer
            $purchase = @{ Trader = $trader.Name; TraderId = $tid; Offer = $offer._id; Price = $price; Before = $stock; Oversized = $oversized }
            break
        }
        if ($purchase) { break }
    }
    Assert-True ($null -ne $purchase) "bought one unit from modded trader $($purchase.Trader)"
    $oversizedText = ($purchase.Oversized | ConvertTo-Json -Depth 10 -Compress)
    Assert-True ((Test-Rejected $purchase.Oversized) -and $oversizedText -match 'enough stock') 'oversized modded purchase rejected by the shortage guard'
    $after = Get-Data (Invoke-Game "/client/trading/api/getTraderAssort/$($purchase.TraderId)" $sessions[1] 'purchase-after-other-account')
    $remaining = [double](@(Get-Roots $after | Where-Object { $_._id -eq $purchase.Offer })[0].upd.StackObjectsCount)
    Assert-True ($remaining -eq $purchase.Before - 1) "purchase reduced shared stock for the other account ($($purchase.Before) -> $remaining)"
    $pmcAfter = @((Get-Data (Invoke-Game '/client/game/profile/list' $sessions[0] 'character-after-0')) | Where-Object { $_.Info.Side -eq 'Usec' })[0]
    $cashAfter = [double](@($pmcAfter.Inventory.items | Where-Object { $_._id -eq $cash[0]._id })[0].upd.StackObjectsCount)
    Assert-True (([double]$cash[0].upd.StackObjectsCount - $cashAfter) -eq $purchase.Price) 'buyer charged once, for the single unit only'

    # Modded restock uses the trader's own interval and triggers a new roll.
    $previous = @($status.Traders | Where-Object { $_.TraderId -eq $RestockTraderId })[0]
    if ($previous) {
        $deadline = [DateTime]::UtcNow.AddSeconds($RestockWaitSeconds)
        do {
            Start-Sleep -Seconds 3
            $now = Invoke-Game '/RealismShortages/GetStatus' $sessions[0] 'status-restock'
            $current = @($now.Traders | Where-Object { $_.TraderId -eq $RestockTraderId })[0]
        } while ($current.Restocks -le $previous.Restocks -and [DateTime]::UtcNow -lt $deadline)
        Assert-True ($current.Restocks -gt $previous.Restocks) "$($current.Name) native restock rolled new stock (restocks $($previous.Restocks) -> $($current.Restocks))"
        $r1 = Get-Data (Invoke-Game "/client/trading/api/getTraderAssort/$RestockTraderId" $sessions[0] 'restocked-player-one')
        $r2 = Get-Data (Invoke-Game "/client/trading/api/getTraderAssort/$RestockTraderId" $sessions[1] 'restocked-player-two')
        Assert-True (Test-SameStock $r1 $r2) "$($current.Name) restocked stock is shared"
        $results.RestockObserved = $true
    }
    $results.Purchase = @{ Trader = $purchase.Trader; Offer = $purchase.Offer; Before = $purchase.Before; After = $remaining }
    $results.Passed = $true
} finally {
    [IO.File]::WriteAllText((Join-Path $evidence 'results.json'), ($results | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))
    $client.Dispose(); $handler.Dispose()
}
