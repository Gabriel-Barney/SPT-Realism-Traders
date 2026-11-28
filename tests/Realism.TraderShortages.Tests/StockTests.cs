using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using HarmonyLib;
using Realism.TraderShortages;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Utils;
using ProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;
using PmcInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using Path = System.IO.Path;

internal static class StockTests
{
    private static int checks;
    private static void Check(bool ok, string label) { if (!ok) throw new Exception("FAIL: " + label); checks++; }
    private static void Reject(Action action, string label)
    {
        try { action(); } catch (InvalidDataException) { checks++; return; }
        throw new Exception("FAIL: accepted " + label);
    }
    public static async Task Run(string runtime)
    {
        var root = AppContext.BaseDirectory;
        var options = JsonSerializer.Deserialize<StockOptions>(await File.ReadAllTextAsync(Path.Combine(root, "config/config.json")), StockSetup.JsonOptions)!;
        options.Validate();
        var catalog = new StockRuleCatalog(
            JsonSerializer.Deserialize<Dictionary<string, StockRule>>(await File.ReadAllTextAsync(Path.Combine(root, "db/category-rules.json")), StockSetup.JsonOptions)!,
            JsonSerializer.Deserialize<Dictionary<string, StockRule>>(await File.ReadAllTextAsync(Path.Combine(root, "db/ammo-rules.json")), StockSetup.JsonOptions)!);
        catalog.Validate();
        var json = new JsonUtil([new SPTarkov.Server.Core.Utils.Json.SptJsonConverterRegistrator()]);
        var items = json.Deserialize<Dictionary<MongoId, TemplateItem>>(await File.ReadAllTextAsync(Path.Combine(runtime, "SPT_Data/database/templates/items.json")))!;
        var fixtures = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(root, "Fixtures/stock-ranges.json")))!["Rules"]!.AsArray();
        foreach (var node in fixtures)
        {
            var id = node!["Id"]!.GetValue<string>();
            var rule = catalog.Resolve(items[id]) ?? throw new Exception("Missing stock rule " + id);
            foreach (var (name, loyalty, players) in new[] { ("LL1", 1, 1), ("LL4", 4, 1), ("Players2", 1, 2) })
            {
                var expected = node[name]!;
                var min = rule.Minimum * (rule.Ammo ? (loyalty == 4 ? 1.25 : 1) * players : 1);
                var max = rule.Ammo ? rule.Maximum * (loyalty == 4 ? 1.25 : 1) * players
                    : rule.MaximumFixed + rule.MaximumPerPlayer * players + rule.LoyaltyAdd * Math.Max(loyalty - 2, 0);
                Check(Math.Abs(min - expected["Minimum"]!.GetValue<double>()) < 1e-6, "source minimum " + id);
                Check(Math.Abs(max - expected["Maximum"]!.GetValue<double>()) < 1e-6, "source maximum " + id);
                if (rule.Ammo) Check(rule.Chance - (loyalty == 4 ? 20 : 0) == expected["Chance"]!.GetValue<double>(), "source ammo odds " + id);
                foreach (var draw in new[] { 0.0, 0.31, 0.5, 0.99999 })
                {
                    var count = StockRoller.Roll(rule, items[id].Properties!, loyalty, players, () => draw, options);
                    Check(double.IsFinite(count) && count >= 0 && count == Math.Floor(count), "finite integer roll " + id);
                    Check(count <= (rule.Ammo ? max * 1.2 + 1 : max + 1), "bounded roll " + id);
                }
            }
        }
        Console.WriteLine($"PASS: {fixtures.Count} source stock rules match LL1, LL4 and two-player ranges; bounded rolls across all fixtures.");
        var assort = json.Deserialize<TraderAssort>(await File.ReadAllTextAsync(Path.Combine(runtime, "SPT_Data/database/traders/54cb50c76803fa8b248b4571/assort.json")))!;
        var trader = new Trader { Base = new() { Id = "54cb50c76803fa8b248b4571" }, Assort = assort, Dialogue = [], QuestAssort = [] };
        var before = json.Serialize(assort)!;
        var plan = StockRoller.Plan(trader, items, catalog, 1, 2, () => 0, options);
        Check(before == json.Serialize(assort), "planning does not mutate database");
        Check(plan.Length > 10 && plan.All(p => p.Item.ParentId == "hideout"), "sale roots selected");
        StockRoller.Apply(plan);
        var expectedAssort = JsonNode.Parse(before)!;
        foreach (var update in plan)
        {
            var target = expectedAssort["items"]!.AsArray().Single(i => i!["_id"]!.GetValue<string>() == update.Item.Id.ToString())!;
            var upd = JsonNode.Parse(json.Serialize(update.Properties)!)!;
            foreach (var field in new[] { "StackObjectsCount", "OriginalStackObjectsCount", "UnlimitedCount" }) target["upd"]![field] = upd[field]?.DeepClone();
        }
        Check(JsonNode.DeepEquals(expectedAssort, JsonNode.Parse(json.Serialize(assort)!)), "only quantity fields change, purchase limits and all other data preserved");
        Check(plan.Any(p => p.Properties.StackObjectsCount == 0) && plan.All(p => p.Properties.UnlimitedCount == false), "genuine finite shortages");
        var soldOut = plan.First(p => p.Properties.StackObjectsCount == 0).Item;
        StockRoller.Apply(StockRoller.Plan(trader, items, catalog, 1, 2, () => 0.999, options));
        Check(soldOut.Upd!.StackObjectsCount > 0, "restock replenishes sold-out offer");
        var limited = new Item { Id = new(), ParentId = "hideout", Upd = new() { StackObjectsCount = 1, UnlimitedCount = false } };
        Check(StockAvailability.Error(limited, 1) is null, "last unit allowed");
        Check(StockAvailability.Error(limited, 2) is not null, "oversized request rejected before payment");
        Check(StockAvailability.Error(limited with { Upd = limited.Upd with { StackObjectsCount = 0 } }, 1) is not null, "sold-out request rejected before payment");
        Check(StockAvailability.Error(limited, -1) is not null && StockAvailability.Error(limited, null) is not null, "invalid purchase quantity rejected");
        var currency = catalog.Resolve(items["5449016a4bdc2d6f028b456f"])!;
        Check(StockRoller.Roll(currency, new(), 1, 1, () => 0) == 30000, "currency minimum without shortage");
        var normal = new StockRule(MaximumPerPlayer: 1, StockModifiers: true);
        Check(StockRoller.Roll(normal, new(), 1, 1, () => 0.999, options with { StockModifier = 2 }) == 3, "stock modifier applied");
        Check(StockRoller.Roll(normal, new(), 1, 1, () => 0, options with { MinimumStockModifier = 4 }) == 4, "minimum modifier and inverted-range protection");
        var draws = new Queue<double>([0.99, 0, 0.99]);
        Check(StockRoller.Roll(normal, new(), 4, 1, () => draws.Dequeue()) == 1, "LL4 rescue reroll");
        Check(StockRoller.Roll(normal, new(), 1, 0, () => 0.99) == 1, "empty population baseline");
        var template = items.Values.First(t => t.Parent == "5485a8684bdc2da71d8b4567");
        var unknown = template with { Properties = template.Properties! with { Caliber = "CaliberCustom", PenetrationPower = 0 } };
        Check(catalog.Resolve(unknown) is { Ammo: true }, "unknown ammo caliber covered");
        Check(double.IsFinite(StockRoller.Roll(catalog.Resolve(unknown)!, unknown.Properties!, 1, 1, () => 0.99)), "zero-penetration guard");
        Console.WriteLine("PASS: finite shortages, restock, preserved prices/limits/children, tuning and custom caliber handling.");

        var prapor = new MongoId("54cb50c76803fa8b248b4571");
        SptProfile Profile(MemberCategory category, int loyalty, bool wiped = false) => new()
        {
            ProfileInfo = new ProfileInfo { IsWiped = wiped },
            CharacterData = new Characters { PmcData = new PmcData { Info = new PmcInfo { MemberCategory = category },
                TradersInfo = new() { [prapor] = new() { LoyaltyLevel = loyalty } } } }
        };
        var profiles = new Dictionary<MongoId, SptProfile>
        {
            ["aaaaaaaaaaaaaaaaaaaaaaaa"] = Profile(MemberCategory.Default, 2),
            ["bbbbbbbbbbbbbbbbbbbbbbbb"] = Profile(MemberCategory.Default, 4),
            ["cccccccccccccccccccccccc"] = Profile(MemberCategory.UnitTest, 4),
            ["dddddddddddddddddddddddd"] = Profile(MemberCategory.Default, 4, true),
            ["eeeeeeeeeeeeeeeeeeeeeeee"] = new() { ProfileInfo = new() }
        };
        var population = FikaPopulation.Select(profiles, options);
        Check(population.EffectivePlayers == 2 && population.HeadlessExcluded == 1 && population.Loyalty(prapor) == 3, "Fika headless/wiped/incomplete excluded from stock and LL");
        Check(FikaPopulation.Select(profiles, options with { PlayerCountOverride = 5 }).EffectivePlayers == 5, "explicit group size");
        Check(FikaPopulation.Select(profiles, options with { ExcludedProfileIds = ["bbbbbbbbbbbbbbbbbbbbbbbb"] }).Loyalty(prapor) == 2, "excluded human account");
        Check(FikaPopulation.Select([], options).EffectivePlayers == 1 && FikaPopulation.Select([], options).Loyalty(prapor) == 1, "no profiles baseline");
        Reject(() => (options with { RefreshSecondsMin = 1 }).Validate(), "short refresh");
        Reject(() => (options with { RefreshSecondsMax = 100 }).Validate(), "inverted refresh");
        Reject(() => (options with { AmmoStockMultiplier = double.NaN }).Validate(), "NaN multiplier");
        Reject(() => (options with { TraderIds = ["579dc571d53a0658a154fbec"] }).Validate(), "Fence selection");
        Reject(() => (options with { TraderIds = ["579DC571D53A0658A154FBEC"] }).Validate(), "uppercase Fence selection");
        Reject(() => (options with { TraderIds = ["6617beeaa9cfa777ca915b7c"] }).Validate(), "Arena selection");
        Console.WriteLine("PASS: Fika headless exclusion, shared group sizing, average loyalty and configuration validation.");

        // Modded traders: anything outside SPT's own Traders enum.
        var modTrader = new MongoId("6688d464bc40c867f60e7d7e");
        Check(StockOptions.VanillaTraders.Count == 12 && StockOptions.VanillaTraders.Contains(Traders.LIGHTHOUSEKEEPER)
            && StockOptions.VanillaTraders.Contains(Traders.REF), "vanilla trader set read from SPT");
        var databaseTraders = Directory.GetDirectories(Path.Combine(runtime, "SPT_Data/database/traders")).Select(d => new MongoId(Path.GetFileName(d))).ToArray();
        Check(databaseTraders.Length > 0 && databaseTraders.All(StockOptions.VanillaTraders.Contains), "every trader in SPT's own database counts as vanilla (incl. Storyteller)");
        Check(!options.Selects(StockOptions.Storyteller), "Storyteller is not treated as modded");
        Check(options.IncludeModdedTraders && options.ExcludedTraderIds.Length == 0, "shipped config includes modded traders");
        Check(options.Selects(prapor) && options.Lists(prapor), "standard trader selected and takes mod refresh interval");
        Check(options.Selects(modTrader) && !options.Lists(modTrader), "modded trader selected but keeps its own refresh interval");
        foreach (var vanilla in new[] { Traders.FENCE, Traders.LIGHTHOUSEKEEPER, Traders.BTR, Traders.REF })
            Check(!options.Selects(vanilla), "vanilla special trader never auto-selected " + vanilla);
        Check(!(options with { IncludeModdedTraders = false }).Selects(modTrader), "modded traders can be disabled");
        Check(!(options with { ExcludedTraderIds = ["6688D464BC40C867F60E7D7E"] }).Selects(modTrader), "modded trader exclusion (case-insensitive)");
        Check(!(options with { TraderIds = ["54cb57776803fa99248b456e"], ExcludedTraderIds = ["54cb50c76803fa8b248b4571"] }).Selects(prapor), "standard trader exclusion");
        Reject(() => (options with { ExcludedTraderIds = ["54cb50c76803fa8b248b4571"] }).Validate(), "trader both listed and excluded");
        Reject(() => (options with { ExcludedTraderIds = ["not-a-trader-id"] }).Validate(), "invalid excluded trader ID");
        Reject(() => (options with { ExcludedTraderIds = null! }).Validate(), "null excluded trader list");
        var medkit = items.Values.First(t => catalog.Resolve(t) is { Ammo: false, CanShortage: true } && t.Properties is not null);
        var unlimitedOffer = new Item { Id = new(), Template = medkit.Id, ParentId = "hideout", SlotId = "hideout",
            Upd = new() { StackObjectsCount = 9999999, UnlimitedCount = true, BuyRestrictionMax = 3 } };
        var modAssort = new TraderAssort { Items = [unlimitedOffer], BarterScheme = new() { [unlimitedOffer.Id] = [] } };
        var moddedPlan = StockRoller.Plan(new Trader { Base = new() { Id = modTrader }, Assort = modAssort, Dialogue = [], QuestAssort = [] },
            items, catalog, 1, 1, () => 0.5, options);
        Check(moddedPlan.Length == 1 && moddedPlan[0].Properties is { UnlimitedCount: false, StackObjectsCount: < 9999999, BuyRestrictionMax: 3 },
            "modded unlimited offer becomes finite stock, purchase limit kept");
        Console.WriteLine("PASS: modded trader selection, exclusions, refresh ownership and unlimited-offer rolls.");

        Check(typeof(TradeHelper).GetMethod(nameof(TradeHelper.BuyItem))!.ReturnType == typeof(void), "native purchase is synchronous");
        Check(typeof(TraderAssortHelper).GetMethod(nameof(TraderAssortHelper.ResetExpiredTrader))!.ReturnType == typeof(void), "native restock is synchronous");
        var harmony = new Harmony("local.realism.trader-shortages.tests");
        var method = typeof(TransactionFixture).GetMethod(nameof(TransactionFixture.Buy))!;
        harmony.Patch(method,
            prefix: new HarmonyMethod(typeof(StockTransactionPatch).GetMethod(nameof(StockTransactionPatch.Enter))!),
            finalizer: new HarmonyMethod(typeof(StockTransactionPatch).GetMethod(nameof(StockTransactionPatch.Exit))!));
        try
        {
            var fixture = new TransactionFixture();
            await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() => fixture.Buy(false))));
            Check(fixture.Stock == 0 && fixture.Purchases == 1, "concurrent buyers cannot duplicate last unit under installed patch");
            try { fixture.Buy(true); } catch (IOException) { }
            var released = await Task.Run(() => { var entered = Monitor.TryEnter(TraderStockState.TransactionGate, 1000); if (entered) Monitor.Exit(TraderStockState.TransactionGate); return entered; });
            Check(released, "finalizer releases transaction lock on native failure");
        }
        finally { harmony.UnpatchSelf(); }
        Console.WriteLine($"PASS: Harmony contention and exception cleanup. Total assertions: {checks}.");
    }
}
public class TransactionFixture
{
    public int Stock = 1;
    public int Purchases;
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Buy(bool fail)
    {
        if (fail) throw new IOException("Native purchase fixture failure");
        if (Stock <= 0) return;
        Thread.SpinWait(100000);
        Stock--; Purchases++;
    }
}
