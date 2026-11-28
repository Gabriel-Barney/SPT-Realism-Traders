using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Trade;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace Realism.TraderShortages;

public static class StockAvailability
{
    public static string? Error(Item? offer, int? requested)
    {
        if (requested is null or <= 0) return "Invalid purchase quantity.";
        if (offer?.ParentId != "hideout" || offer.Upd is null) return "This trader offer is no longer available.";
        if (offer.Upd.UnlimitedCount == true) return null;
        if (offer.Upd.StackObjectsCount is not { } available || !double.IsFinite(available) || requested > available)
            return "This trader does not have enough stock. Refresh the trader and try again.";
        return null;
    }
}

[Injectable(InjectionType.Singleton)]
public sealed class StockPurchaseGuard(TraderStockState state, TradersTable traders, HttpResponseUtil http)
{
    public bool Allow(ProcessBuyTradeRequestData request, ItemEventRouterResponse output)
    {
        if (!state.Options.Enabled || !state.Options.Selects(request.TransactionId) || request.Type == "buy_from_ragfair_pmc") return true;
        var offer = traders.TryGetValue(request.TransactionId, out var trader)
            ? trader.Assort?.Items?.FirstOrDefault(i => i.Id == request.ItemId) : null;
        var error = StockAvailability.Error(offer, request.Count);
        if (error is null) return true;
        http.AppendErrorToOutput(output, error);
        return false;
    }
}
