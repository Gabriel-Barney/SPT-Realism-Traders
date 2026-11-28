using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using HarmonyLib;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers.Commerce;
using SPTarkov.Server.Core.Helpers.Traders;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Trade;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Path = System.IO.Path;

namespace Realism.TraderShortages;

public static class StockRestockPatch
{
    public static TraderStockState? State { get; internal set; }
    public static void AfterReset(Trader __0) => State?.Refresh(__0, true);
}

public static class StockTransactionPatch
{
    public static StockPurchaseGuard? PurchaseGuard { get; internal set; }
    public static void Enter(out bool __state)
    {
        __state = false;
        Monitor.Enter(TraderStockState.TransactionGate);
        __state = true;
    }
    public static bool EnterBuy(ProcessBuyTradeRequestData __1, ItemEventRouterResponse __4, out bool __state)
    {
        Enter(out __state);
        return PurchaseGuard?.Allow(__1, __4) ?? true;
    }
    public static Exception? Exit(Exception? __exception, bool __state)
    {
        if (__state) Monitor.Exit(TraderStockState.TransactionGate);
        return __exception;
    }
}

[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.TraderRegistration + 10)]
public sealed class StockSetup(TraderStockState state, TraderConfig config, StockPurchaseGuard purchases) : IOnLoad
{
    public const string HarmonyId = "local.realism.trader-shortages";
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };
    public async Task OnLoadAsync(CancellationToken token)
    {
        var root = Path.GetDirectoryName(typeof(StockSetup).Assembly.Location)!;
        var options = JsonSerializer.Deserialize<StockOptions>(await File.ReadAllTextAsync(Path.Combine(root, "config/config.json"), token), JsonOptions)
            ?? throw new InvalidDataException("Missing shortages configuration.");
        options.Validate();
        var categories = JsonSerializer.Deserialize<Dictionary<string, StockRule>>(await File.ReadAllTextAsync(Path.Combine(root, "db/category-rules.json"), token), JsonOptions)
            ?? throw new InvalidDataException("Missing category stock data.");
        var calibers = JsonSerializer.Deserialize<Dictionary<string, StockRule>>(await File.ReadAllTextAsync(Path.Combine(root, "db/ammo-rules.json"), token), JsonOptions)
            ?? throw new InvalidDataException("Missing caliber stock data.");
        state.Configure(options, new(categories, calibers));
        if (!options.Enabled) return;
        var reset = VerifyMethod(typeof(TraderAssortHelper), nameof(TraderAssortHelper.ResetExpiredTrader), typeof(void), [typeof(Trader)]);
        var buy = VerifyMethod(typeof(TradeHelper), nameof(TradeHelper.BuyItem), typeof(void),
            [typeof(PmcData), typeof(ProcessBuyTradeRequestData), typeof(MongoId), typeof(bool), typeof(ItemEventRouterResponse)]);
        var assort = VerifyMethod(typeof(TraderAssortHelper), nameof(TraderAssortHelper.GetAssort), typeof(TraderAssort),
            [typeof(MongoId), typeof(MongoId), typeof(bool)]);
        if (Harmony.GetPatchInfo(reset)?.Owners.Contains("local.realism.server-stock") == true)
            throw new InvalidOperationException("Realism's ApplyTraderStock is enabled. Disable it before using the standalone shortages mod.");
        // Only explicitly listed traders take this mod's refresh interval; modded traders keep their own.
        var timings = config.UpdateTime.Where(t => options.Lists(t.TraderId)).ToArray();
        foreach (var id in options.TraderIds)
            if (!timings.Any(t => t.TraderId.ToString().Equals(id, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"Selected trader {id} has no standard refresh configuration.");
        token.ThrowIfCancellationRequested();
        var harmony = new Harmony(HarmonyId);
        var prefix = new HarmonyMethod(typeof(StockTransactionPatch).GetMethod(nameof(StockTransactionPatch.Enter))!) { priority = Priority.First };
        var finalizer = new HarmonyMethod(typeof(StockTransactionPatch).GetMethod(nameof(StockTransactionPatch.Exit))!) { priority = Priority.Last };
        try
        {
            StockRestockPatch.State = state;
            StockTransactionPatch.PurchaseGuard = purchases;
            harmony.Patch(reset, prefix: prefix, postfix: new HarmonyMethod(typeof(StockRestockPatch).GetMethod(nameof(StockRestockPatch.AfterReset))!), finalizer: finalizer);
            harmony.Patch(buy, prefix: new HarmonyMethod(typeof(StockTransactionPatch).GetMethod(nameof(StockTransactionPatch.EnterBuy))!) { priority = Priority.First }, finalizer: finalizer);
            harmony.Patch(assort, prefix: prefix, finalizer: finalizer);
            foreach (var timing in timings) { timing.Seconds.Min = options.RefreshSecondsMin; timing.Seconds.Max = options.RefreshSecondsMax; }
            state.TransactionLockInstalled = true;
        }
        catch { harmony.UnpatchSelf(); StockRestockPatch.State = null; StockTransactionPatch.PurchaseGuard = null; throw; }
    }

    public static MethodInfo VerifyMethod(Type type, string name, Type result, Type[] arguments)
    {
        var method = type.GetMethod(name, arguments);
        if (method is null || method.ReturnType != result || method.IsStatic
            || method.Module.Assembly.GetName().Version != new Version(4, 1, 6, 0))
            throw new InvalidOperationException($"Unsupported SPT method {type.Name}.{name}; this build requires SPT 4.1.6.");
        return method;
    }
}

[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.TraderCallbacks + 10)]
public sealed class StockInitialLoad(TraderStockState state, TradersTable traders, ISptLogger<StockInitialLoad> logger) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken token)
    {
        foreach (var trader in traders.Values) { token.ThrowIfCancellationRequested(); state.Refresh(trader, false); }
        var report = state.Report;
        logger.Info($"[Realism Trader Shortages] Enabled={report.Enabled}; traders={report.Traders.Length}; offers={report.Traders.Sum(t => t.Offers)}; sold out={report.Traders.Sum(t => t.SoldOut)}; supply players={report.EffectivePlayers}; excluded headless={report.HeadlessExcluded}.");
        var modded = report.Traders.Where(t => t.Modded).ToArray();
        if (modded.Length > 0)
            logger.Info($"[Realism Trader Shortages] Modded traders ({modded.Length}): {string.Join(", ", modded.Select(t => $"{t.Name} [{t.TraderId}] {t.Offers} offers"))}.");
        return Task.CompletedTask;
    }
}
