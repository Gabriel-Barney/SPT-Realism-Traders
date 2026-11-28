param([string]$BaseUrl = 'https://127.0.0.1:6987', [switch]$ExpectDisabled)
$ErrorActionPreference = 'Stop'
if (([uri]$BaseUrl).Host -ne '127.0.0.1' -or ([uri]$BaseUrl).Port -ne 6987) { throw 'Only the disposable localhost:6987 test server is supported.' }
$root = Split-Path $PSScriptRoot -Parent
$evidence = Join-Path $root $(if ($ExpectDisabled) { 'artifacts\http-disabled' } else { 'artifacts\http-shared-stock' })
New-Item -ItemType Directory -Force -Path $evidence | Out-Null
$handler = [System.Net.Http.HttpClientHandler]::new()
$handler.UseCookies = $false
$handler.ServerCertificateCustomValidationCallback = [System.Net.Http.HttpClientHandler]::DangerousAcceptAnyServerCertificateValidator
$client = [System.Net.Http.HttpClient]::new($handler)
$client.Timeout = [TimeSpan]::FromSeconds(30)
function Request([string]$route, [string]$session, [string]$body = '{}') {
    $memory = [IO.MemoryStream]::new()
    $compress = [IO.Compression.ZLibStream]::new($memory, [IO.Compression.CompressionLevel]::Fastest, $true)
    $bytes = [Text.Encoding]::UTF8.GetBytes($body)
    $compress.Write($bytes, 0, $bytes.Length); $compress.Dispose()
    $message = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, "$BaseUrl$route")
    $message.Content = [System.Net.Http.ByteArrayContent]::new($memory.ToArray())
    $message.Content.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::new('application/json')
    $message.Headers.Add('Cookie', "PHPSESSID=$session")
    $memory.Dispose()
    return $client.SendAsync($message)
}
function Decode($task, [string]$name) {
    $response = $task.GetAwaiter().GetResult()
    $response.EnsureSuccessStatusCode() | Out-Null
    $bytes = $response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult()
    $stream = [IO.MemoryStream]::new($bytes)
    $zlib = [IO.Compression.ZLibStream]::new($stream, [IO.Compression.CompressionMode]::Decompress)
    $reader = [IO.StreamReader]::new($zlib)
    try { $text = $reader.ReadToEnd() } finally { $reader.Dispose(); $stream.Dispose(); $response.Dispose() }
    $text | Set-Content -LiteralPath (Join-Path $evidence "$name.json") -Encoding utf8
    return $text | ConvertFrom-Json -AsHashtable
}
function ReadGame($route, $session, $name, $body = '{}') { return Decode (Request $route $session $body) $name }
function Unwrap($value) {
    if ($value.err -and $value.err -ne 0) { throw 'Native SPT route returned an error.' }
    if ($value.ContainsKey('data')) { return $value.data }
    return $value
}
function Assert($condition, $label) { if (!$condition) { throw "FAIL: $label" }; Write-Output "PASS: $label" }
$sessions = @()
try {
    foreach ($number in @(1, 2)) {
        $username = "ShortagesSmoke$number"
        $list = ReadGame '/launcher/v2/profiles' 'aaaaaaaaaaaaaaaaaaaaaaaa' "profiles-$number"
        $selected = @($list.Response | Where-Object { $_.username -eq $username })
        if ($selected.Count -eq 0) {
            $registered = ReadGame '/launcher/v2/register' 'aaaaaaaaaaaaaaaaaaaaaaaa' "register-$number" (@{username=$username;edition='Standard'} | ConvertTo-Json -Compress)
            $selected = @($registered.Profiles | Where-Object { $_.username -eq $username })
        }
        if ($selected.Count -ne 1) { throw 'Unable to create disposable smoke account.' }
        $session = $selected[0].profileId
        if ($selected[0].wipe) {
            $created = ReadGame '/client/game/profile/create' $session "create-$number" (@{side='Usec';nickname=$username;headId='5cde96047d6c8b20b577f016';voiceId='5fc1223595572123ae7384a3'} | ConvertTo-Json -Compress)
            if ($created.err -ne 0 -or !$created.data.uid) { throw 'Disposable profile initialization failed.' }
        }
        $sessions += $session
    }
    $version = ReadGame '/fika/client/check/version' $sessions[0] 'fika-version'
    Assert ($null -ne $version) 'Fika route available alongside standalone mod'
    $tid = '54cb50c76803fa8b248b4571'
    $route = "/client/trading/api/getTraderAssort/$tid"
    $status = ReadGame '/RealismShortages/GetStatus' $sessions[0] 'status-initial'
    if ($ExpectDisabled) {
        Assert (!$status.Enabled -and !$status.TransactionLockInstalled -and $status.Traders.Count -eq 0) 'disabled mode installs no patches or stock rolls'
        $assort = Unwrap (ReadGame $route $sessions[0] 'disabled-assort')
        $baseline = Get-Content -LiteralPath (Join-Path $root "artifacts\smoke-server\SPT_Data\database\traders\$tid\assort.json") -Raw | ConvertFrom-Json -AsHashtable
        $count = 0
        foreach ($offer in $assort.items | Where-Object { $_.parentId -eq 'hideout' }) {
            $original = @($baseline.items | Where-Object { $_._id -eq $offer._id })
            if ($original.Count -ne 1) { continue }
            if ($offer.upd.StackObjectsCount -ne $original[0].upd.StackObjectsCount -or $offer.upd.UnlimitedCount -ne $original[0].upd.UnlimitedCount) { throw 'Disabled mode altered native quantities.' }
            $count++
        }
        Assert ($count -gt 10) "disabled mode preserves $count native offer quantities"
        @{Passed=$true;Enabled=$false;NativeOffersChecked=$count;TransactionLockInstalled=$false} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $evidence 'results.json')
        return
    }
    # New accounts enter scaling at the next native restock, never by rerolling an open trader.
    $deadline = [DateTime]::UtcNow.AddSeconds(85)
    do {
        $null = ReadGame $route $sessions[0] 'poll-assort-population'
        $status = ReadGame '/RealismShortages/GetStatus' $sessions[0] 'status-population'
        if ($status.HumanProfiles -eq 2 -and $status.HeadlessExcluded -ge 1) { break }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)
    Assert ($status.Enabled -and $status.Traders.Count -eq 7 -and $status.TransactionLockInstalled) 'seven traders and transaction guard loaded'
    Assert ($status.HumanProfiles -eq 2 -and $status.EffectivePlayers -eq 2 -and $status.HeadlessExcluded -eq 1) 'two human profiles scale supplies; Fika headless profile excluded'
    $one = Unwrap (ReadGame $route $sessions[0] 'assort-player-one')
    $two = Unwrap (ReadGame $route $sessions[1] 'assort-player-two')
    $rootsA = @{}; $rootsB = @{}
    foreach ($offer in $one.items | Where-Object { $_.parentId -eq 'hideout' }) { $rootsA[$offer._id] = $offer.upd.StackObjectsCount }
    foreach ($offer in $two.items | Where-Object { $_.parentId -eq 'hideout' }) { $rootsB[$offer._id] = $offer.upd.StackObjectsCount }
    foreach ($id in $rootsA.Keys) { if ($rootsA[$id] -ne $rootsB[$id]) { throw 'Different human accounts see different stock.' } }
    Assert ($rootsA.Count -gt 10) 'both human accounts see identical stock without rerolls'
    $pmcs = @(); $cash = @()
    foreach ($number in @(0, 1)) {
        $characters = Unwrap (ReadGame '/client/game/profile/list' $sessions[$number] "character-$number")
        $pmc = @($characters | Where-Object { $_.Info.Side -eq 'Usec' })[0]
        $pmcs += $pmc
        $cash += @($pmc.Inventory.items | Where-Object { $_._tpl -eq '5449016a4bdc2d6f028b456f' } | Sort-Object { $_.upd.StackObjectsCount } -Descending)[0]
    }
    $templates = Get-Content -LiteralPath (Join-Path $root 'artifacts\smoke-server\SPT_Data\database\templates\items.json') -Raw | ConvertFrom-Json -AsHashtable
    $candidate = @($one.items | Where-Object {
        $cost = $one.barter_scheme[$_._id]
        $_.parentId -eq 'hideout' -and $_.upd.StackObjectsCount -eq 1 -and $_.upd.UnlimitedCount -eq $false -and
        $one.loyal_level_items[$_._id] -eq 1 -and $cost.Count -eq 1 -and $cost[0].Count -eq 1 -and
        $cost[0][0]._tpl -eq '5449016a4bdc2d6f028b456f' -and $cost[0][0].count -gt 0 -and $cost[0][0].count -lt 10000 -and
        $templates[$_._tpl]._props.Width -le 2 -and $templates[$_._tpl]._props.Height -le 2 -and (!$_.upd.BuyRestrictionMax -or $_.upd.BuyRestrictionMax -ge 1)
    } | Sort-Object { $one.barter_scheme[$_._id][0][0].count })[0]
    if (!$candidate) { throw 'No small cheap single-unit offer this roll; repeat after restock.' }
    $price = $one.barter_scheme[$candidate._id][0][0].count
    function BuyBody($number, $count) {
        return @{data=@(@{Action='TradingConfirm';type='buy_from_trader';tid=$tid;item_id=$candidate._id;count=$count;scheme_id=0;scheme_items=@(@{id=$cash[$number]._id;count=$price*$count})});tm=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()} | ConvertTo-Json -Depth 10 -Compress
    }
    $oversized = ReadGame '/client/game/profile/items/moving' $sessions[0] 'oversized-purchase' (BuyBody 0 2)
    Assert ($oversized.err -ne 0 -or $oversized.data.warnings.Count -gt 0) 'oversized purchase rejected before inventory changes'
    # Dispatch both requests before waiting for either response.
    $taskA = Request '/client/game/profile/items/moving' $sessions[0] (BuyBody 0 1)
    $taskB = Request '/client/game/profile/items/moving' $sessions[1] (BuyBody 1 1)
    $responseA = Decode $taskA 'competing-purchase-one'
    $responseB = Decode $taskB 'competing-purchase-two'
    $accepted = @(@($responseA, $responseB) | Where-Object { $_.err -eq 0 -and $_.data.warnings.Count -eq 0 }).Count
    Assert ($accepted -eq 1) 'exactly one competing buyer receives the final unit'
    $depleted = Unwrap (ReadGame $route $sessions[1] 'assort-depleted')
    Assert (@($depleted.items | Where-Object { $_._id -eq $candidate._id })[0].upd.StackObjectsCount -eq 0) 'purchase depletes shared server stock for everyone'
    $rejected = ReadGame '/client/game/profile/items/moving' $sessions[0] 'sold-out-purchase' (BuyBody 0 1)
    Assert ($rejected.err -ne 0 -or $rejected.data.warnings.Count -gt 0) 'sold-out purchase rejected'
    foreach ($number in @(0, 1)) {
        $after = Unwrap (ReadGame '/client/game/profile/list' $sessions[$number] "character-after-$number")
        $pmc = @($after | Where-Object { $_.Info.Side -eq 'Usec' })[0]
        $cashAfter = @($pmc.Inventory.items | Where-Object { $_._id -eq $cash[$number]._id })[0]
        $won = @($responseA, $responseB)[$number].err -eq 0 -and @($responseA, $responseB)[$number].data.warnings.Count -eq 0
        Assert (($cash[$number].upd.StackObjectsCount - $cashAfter.upd.StackObjectsCount) -eq $(if ($won) { $price } else { 0 })) "account $number charged only for a successful purchase"
        $beforeInventory = $pmcs[$number].Inventory.items
        if (!$won) { Assert (($beforeInventory | ConvertTo-Json -Depth 30 -Compress) -ceq ($pmc.Inventory.items | ConvertTo-Json -Depth 30 -Compress)) 'losing account inventory unchanged' }
    }
    $previous = $status.Traders | Where-Object { $_.TraderId -eq $tid }
    $deadline = [DateTime]::UtcNow.AddSeconds(85)
    do {
        $null = ReadGame $route $sessions[0] 'poll-assort-restock'
        $now = ReadGame '/RealismShortages/GetStatus' $sessions[0] 'status-restocked'
        $current = $now.Traders | Where-Object { $_.TraderId -eq $tid }
        if ($current.Restocks -gt $previous.Restocks) { break }
        Start-Sleep -Seconds 1
    } while ([DateTime]::UtcNow -lt $deadline)
    Assert ($current.Restocks -gt $previous.Restocks) 'native restock triggers a new server stock roll'
    @{Passed=$true;HumanProfiles=2;HeadlessExcluded=1;CompetingBuyers=2;SuccessfulPurchases=1;RestockObserved=$true;Offer=$candidate._id;FikaVersion=$version} | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath (Join-Path $evidence 'results.json')
} finally { $client.Dispose(); $handler.Dispose() }
