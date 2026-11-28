# Provenance

Original scarcity behavior: Fontaine's SPT Realism release supplied as
`Realism-Mod-1.6.4-SPT-3.11.0/user/mods/SPT-Realism` (its package metadata says 1.6.3).
The original license is preserved in LICENSE.upstream.txt. This is an unofficial local derivative.

StockRoller adapts the C# TraderStock.cs implementation in the supplied realism-server-port
and upstream `src/traders/traders.ts` (RandomizeTraderAssort). Category and caliber data are
extracted from upstream by tools/import-stock-data.ps1; db/source.json records its SHA-256.
The test stock-ranges fixture comes from the existing port's independent upstream range extractor.

Integration changes: standalone metadata and configuration; category resolution at runtime;
native medkit category coverage without Realism's medical reparenting; explicit unknown-caliber
fallback; nonfinite/zero-penetration guards; whole-number stock; sale roots only; native purchase
limits retained; Fika UnitTest/headless profiles excluded from population and average loyalty;
optional fixed player count and excluded accounts; shared server restock and purchase locking.

Only standard trader stock is extracted. Prices, trader loyalty requirements, healing, repairs,
Fence, flea rules, bots, weapons, medical systems and client gameplay patches are not included.
