using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace Realism.TraderShortages;

public sealed record StockPopulation(PmcData[] Players, int HeadlessExcluded, int EffectivePlayers)
{
    public double Loyalty(MongoId trader) => Players.Length == 0 ? 1 : Players.Average(p =>
        p.TradersInfo?.TryGetValue(trader, out var info) == true ? info.LoyaltyLevel ?? 1 : 1);
}

public static class FikaPopulation
{
    public static StockPopulation Select(IEnumerable<KeyValuePair<MongoId, SptProfile>> profiles, StockOptions options)
    {
        var players = new List<PmcData>();
        var headless = 0;
        foreach (var (id, profile) in profiles)
        {
            var pmc = profile.CharacterData?.PmcData;
            // Exact marker used by Fika server 2.4.1's IsHeadlessProfile(), no Fika DLL dependency.
            if (pmc?.Info?.MemberCategory == MemberCategory.UnitTest) { headless++; continue; }
            if (pmc?.Info is null || profile.ProfileInfo?.IsWiped == true
                || options.ExcludedProfileIds.Contains(id.ToString(), StringComparer.OrdinalIgnoreCase)) continue;
            players.Add(pmc);
        }
        return new(players.ToArray(), headless, options.PlayerCountOverride > 0 ? options.PlayerCountOverride : Math.Max(1, players.Count));
    }
}

public sealed record TraderStockReport(string TraderId, string Name, bool Modded, int Offers, int SoldOut, double AverageLoyalty, long Restocks);
public sealed record StockReport(bool Enabled, int EffectivePlayers, int HumanProfiles, int HeadlessExcluded,
    bool SharedServerStock, bool TransactionLockInstalled, StockOptions Options, TraderStockReport[] Traders);

[Injectable(InjectionType.Singleton)]
public sealed class TraderStockState(TemplateTable templates, ProfileHelper profiles, ISptLogger<TraderStockState> logger)
{
    // SPT's BuyItem/GetAssort/ResetExpiredTrader methods are synchronous; a reentrant monitor
    // holds the server transaction through native validation, payment and quantity reduction.
    public static object TransactionGate { get; } = new();
    public StockOptions Options { get; private set; } = new() { Enabled = false };
    public StockRuleCatalog? Catalog { get; private set; }
    public bool TransactionLockInstalled { get; internal set; }
    private StockPopulation population = new([], 0, 1);
    private readonly Dictionary<MongoId, (StockUpdate[] Plan, double Loyalty, long Restocks, string Name)> stocks = [];

    public void Configure(StockOptions options, StockRuleCatalog catalog)
    {
        options.Validate(); catalog.Validate();
        lock (TransactionGate) { Options = options; Catalog = catalog; }
    }
    public StockReport Report
    {
        get
        {
            lock (TransactionGate) return new(Options.Enabled, population.EffectivePlayers, population.Players.Length,
                population.HeadlessExcluded, true, TransactionLockInstalled, Options,
                stocks.Select(p => new TraderStockReport(p.Key.ToString(), p.Value.Name, StockOptions.IsModded(p.Key), p.Value.Plan.Length,
                    p.Value.Plan.Count(u => u.Item.Upd?.StackObjectsCount == 0), p.Value.Loyalty, p.Value.Restocks)).ToArray());
        }
    }
    public void Refresh(Trader trader, bool restock)
    {
        if (trader?.Base is null || !Options.Enabled || !Options.Selects(trader.Base.Id)) return;
        var id = trader.Base.Id;
        var modded = StockOptions.IsModded(id);
        // Mod-supplied traders can ship without an assort or barter table; leave those untouched.
        if (modded && (trader.Assort?.Items is null || trader.Assort.BarterScheme is null)) return;
        lock (TransactionGate)
        {
            try
            {
                population = FikaPopulation.Select(profiles.GetProfiles(), Options);
                var loyalty = population.Loyalty(id);
                var plan = StockRoller.Plan(trader, templates.Items, Catalog!, loyalty, population.EffectivePlayers, Random.Shared.NextDouble, Options);
                StockRoller.Apply(plan);
                var name = string.IsNullOrWhiteSpace(trader.Base.Nickname) ? id.ToString() : trader.Base.Nickname;
                stocks[id] = (plan, loyalty, stocks.GetValueOrDefault(id).Restocks + (restock ? 1 : 0), name);
            }
            // A malformed modded trader must not abort startup or SPT's restock loop for every other trader.
            catch (Exception exception) when (modded && exception is not OperationCanceledException)
            {
                logger.Warning($"[Realism Trader Shortages] Skipped modded trader {trader.Base.Nickname} [{id}]; its stock stays native.", exception);
            }
        }
    }
}
