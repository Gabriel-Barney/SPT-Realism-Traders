# Realism Trader Shortages 0.2.0

Standalone trader stock and scarcity extracted from Fontaine's Realism, targeting **SPT 4.1.6**.
Install on the shared SPT server used by Fika. No client plugin or full Realism installation is required.

## Install

Download `Realism-Trader-Shortages-<version>.zip` from the
[Releases page](https://github.com/Gabriel-Barney/SPT-Realism-Traders/releases).
Stop the SPT server. Extract the release ZIP into the game folder containing `SPT_Runtime`.
The DLL belongs at `SPT_Runtime/user/mods/Realism.TraderShortages/Realism.TraderShortages.dll`.
Start the server and look for `[Realism Trader Shortages]` in its log: the seven standard traders
plus any modded traders, which are listed by name on a second line.
Clients and headless clients need no extra files. All players must connect to the same SPT server.

Stock is randomized at startup and each native restock. Every player shares the same finite stock;
purchases reduce it for everyone. Opening a trader does not reroll supplies. Sold-out offers stay
sold out until restock. Restarting the server generates fresh stock, as in Realism.
The default refresh interval is 30–45 minutes. Fence, BTR and Arena are excluded.

Prices, offer loyalty requirements, quests, per-player purchase limits and item stats stay native.
This extraction contains only scarcity, without Realism's other economy or gameplay systems.

## Configure

Edit `SPT_Runtime/user/mods/Realism.TraderShortages/config/config.json`, then restart the server.

| Setting | Default | Effect |
| --- | --- | --- |
| Enabled | true | Enables stock rolls and restock interval changes. |
| RefreshSecondsMin / RefreshSecondsMax | 1800 / 2700 | Native random refresh interval; 5–86400 seconds, max >= min. |
| PlayerCountOverride | 0 | 0 counts all initialized human profiles on the server; 1+ fixes supply scaling to your group size. Offline human accounts count in automatic mode. |
| StockModifier | 0 | Extra maximum units per player for ordinary items. Currency and ammo use their own ranges. |
| MinimumStockModifier | 0 | Raises the ordinary item minimum, including the shortage floor. A value above zero softens shortages. |
| AmmoStockMultiplier | 1.0 | Multiplies available ammo quantities; shortage odds remain unchanged. |
| ExcludedProfileIds | [] | Accounts excluded from both supply scaling and average trader loyalty. |
| TraderIds | Seven standard traders | Traders that get stock rolls **and** the refresh interval above. A trader listed here must have an SPT refresh entry. |
| IncludeModdedTraders | true | Also roll stock for every trader added by a mod. They keep their own refresh interval. |
| ExcludedTraderIds | [] | Traders that never get stock rolls, e.g. a modded trader that manages its own stock. |

## Modded traders

Any trader that is not one of SPT's own (Prapor–Jaeger, Fence, Lightkeeper, BTR, Ref, Storyteller) counts as
modded. Their offers use the same category and ammo rules, so unlimited offers become finite shared
stock; items in categories without a rule keep their native quantity. Rolls happen at startup and on
each of the trader's own native restocks, using its own loyalty levels and refresh time. A modded
trader registered after SPT's trader startup is rolled at its first restock. A trader whose data
cannot be rolled is skipped with a warning and keeps native stock.

Some trader mods randomize their own stock. Scorpion does this when its `RandomizeStockAvailable`
option is on, rerolling on every visit and overwriting the shared stock: keep that option `false`,
or add `6688d464bc40c867f60e7d7e` to `ExcludedTraderIds`. Exclude any other trader the same way if
its stock resets when opened.

Fika headless accounts are excluded using the same `MemberCategory.UnitTest` marker used by
Fika server 2.4.1. Supply and trader loyalty use human profiles only. Higher loyalty improves
availability using Realism's original bonuses. Ammo availability depends on caliber, penetration
and projectile damage. Native medkits receive medical supply ranges without changing their stats.
Category rules also apply to added items; unknown ammo calibers use a conservative fallback.

## Compatibility and diagnostics

Targets the supplied Fika server 2.4.1 / client 2.4.3 sources and the installed SPT 4.1.6 APIs.
SPT alone also works. Stock rolls run entirely on the server; no raid packets are needed.
Native purchases, assortment snapshots and restocks share a transaction lock. Native SPT
purchase processing and profile saving remain responsible for payment and inventory changes.
The mod rejects sold-out, oversized and invalid-quantity purchases before native inventory/payment
processing, so competing players cannot buy the same final unit.

If using the full local Realism server port, set its `ApplyTraderStock` to false before installing
this mod. Startup rejects the known overlapping stock patch. Other mods that overwrite trader
quantities or refresh intervals can compete with this mod and require individual testing.

POST `/RealismShortages/GetStatus` through SPT's usual compressed HTTP transport to read enabled
state, effective population, excluded headless accounts, affected offers, current sold-out counts
and restock counters. It is a read-only diagnostic route.

## Build and verify

Requires .NET SDK 10 and the SPT 4.1.6 runtime assemblies. No NuGet packages are downloaded.

```powershell
.\build.ps1 -SptRuntimePath 'F:\Your SPT\SPT_Runtime'
```

`-SptRuntimePath` defaults to the `SPT_RUNTIME_PATH` environment variable. `dotnet` is taken from
`PATH` unless you pass `-DotnetPath` or set `SPT_DOTNET_PATH`.

The build runs source-range, stock integrity, Fika profile-selection and Harmony transaction tests,
then creates `artifacts/Realism-Trader-Shortages-<version>.zip`, named from the project version. The build never installs into your game.
`tools/import-stock-data.ps1 -UpstreamRoot <path>` regenerates data from the supplied original source.

See [VALIDATION.md](VALIDATION.md) for the actual server checks and remaining in-game acceptance.

See [CHANGELOG.md](CHANGELOG.md) for release history.

## License and credits

Original author: Fontaine. This is an unofficial derivative of SPT Realism, not affiliated with or
endorsed by its author. Realism is licensed under
[CC BY-NC-ND 4.0](https://creativecommons.org/licenses/by-nc-nd/4.0/), and this repository carries the
same license ([LICENSE](LICENSE)). Non-commercial use only. See
[PROVENANCE.md](src/Realism.TraderShortages/PROVENANCE.md) for what was derived from upstream and how.
