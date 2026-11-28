# Validation — October 4, 2026

Target: installed SPT 4.1.6 runtime, supplied Fika server 2.4.1 and Fika client 2.4.3 source.
The client has no mod-specific code to install. Tests run in a disposable server directory inside
this workspace; no existing game profile is copied or modified.

## Automated contracts

Release build succeeds with warnings treated as errors. Source-range fixtures cover 3,918
upstream-derived rules at LL1, LL4 and two-player scaling. Bounded whole-number rolls are checked
across those rules. Additional checks cover root-only changes, original quantities, prices,
purchase limits, child items, restock replenishment, currencies, tuning, unknown ammo calibers,
Fika headless exclusion, excluded accounts, average loyalty and invalid configuration.
Harmony tests verify contention for one unit and lock cleanup after an exception.
The final automated run passed 118,167 assertions.

## Actual SPT/Fika server checks

The standalone DLL is discovered by SPT and loads alongside Fika 2.4.1. All seven standard traders
are affected (2,677 recognized root offers in this runtime database).

The compressed native HTTP tests use two newly created Standard human accounts and one actual
Fika-created headless profile. They verify:

- Two human accounts see identical stock; repeated trader reads do not reroll it.
- Supply population is two humans, excluding the Fika headless account.
- An oversized purchase is rejected.
- Two competing requests for one remaining unit produce exactly one successful purchase.
- Both accounts see the offer depleted afterward; another purchase is rejected.
- Only the successful account pays; the losing account's inventory stays unchanged.
- Native restock triggers another server stock roll.
- With Enabled=false after a server restart, no stock patches are installed and native offer
  quantities and unlimited flags are preserved.

The disabled-mode HTTP check compared 122 visible Prapor offers against the untouched database.

Evidence is saved under `artifacts/http-shared-stock`, `artifacts/http-disabled` and the smoke
server logs. `tools/prepare-smoke-server.ps1` copies runtime files and Fika into a fresh disposable
directory, without copying existing profiles. `tools/check-shared-stock.ps1` checks only localhost
port 6987 and creates named test accounts there.

## Modded traders (0.2.0) — November 25, 2026

Disposable server on 127.0.0.1:6988 (`tools/prepare-smoke-server.ps1 -Destination artifacts\smoke-modded
-Port 6988 -ExtraMods ...`), SPT 4.1.6, Fika server 2.4.2, with Scorpion 1.1.1, Lotus 1.8.1,
WTT-Artem 3.0.2 (+ WTT-ServerCommonLib 3.0.8) and Epic's All In One 5.0.3 (Badger). Scorpion's own
refresh interval was set to 60 s in the copy. `tools/check-modded-traders.ps1` verified, with two new
Standard accounts:

- All four modded traders are rolled (Artem 280, Badger 205, Scorpion 132, Lotus 907 offers);
  Fence, Lightkeeper, BTR, Ref and Storyteller are untouched.
- Each trader's visible offers are finite, identical for both accounts and unchanged on reopen,
  including Scorpion's custom assort route (its `RandomizeStockAvailable` was false).
- Buying one unit from Artem reduced shared stock 114 → 113 for the other account and charged once;
  an oversized order was rejected by the shortage guard.
- Scorpion's own native restock produced a new shared roll.
- Startup log lists the modded traders; no warnings or errors. Fika headless still excluded.

Evidence: `artifacts/http-modded-traders` and `artifacts/smoke-modded*.log`.

## Remaining acceptance

The EFT trader UI and a live Fika co-op/headless raid session have not been exercised. Confirm
sold-out display, UI refresh after another player's purchase, and trader access before/after a
raid with your group. Other economy/trader mods need testing in their particular load order.
Scarcity state and purchases operate on the shared backend independently of raid networking.
