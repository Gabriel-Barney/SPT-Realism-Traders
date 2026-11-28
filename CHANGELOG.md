# Changelog

## 0.2.0 — 2026-11-25

- Modded traders: every trader added by a mod now gets shared, finite stock rolls using the same
  category and ammo rules (`IncludeModdedTraders`, default `true`).
- `ExcludedTraderIds` keeps traders that manage their own stock (for example Scorpion with
  `RandomizeStockAvailable` on) out of the rolls.
- Modded traders keep their own refresh interval and are rolled on each of their native restocks.
- Startup log lists the modded traders that were picked up.
- Validated against Scorpion, Lotus, WTT-Artem and Epic's All In One (Badger) on SPT 4.1.6 / Fika 2.4.2.

## 0.1.0 — 2026-10-04

- First standalone extraction of Realism's trader scarcity for SPT 4.1.6.
- Shared stock across all players on a Fika server, rerolled at startup and on native restock.
- Purchase guard rejects sold-out, oversized and invalid-quantity purchases under a transaction lock.
- Fika headless profiles excluded from population and average loyalty.
- `/RealismShortages/GetStatus` diagnostic route.
