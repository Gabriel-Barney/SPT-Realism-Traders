using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils;

namespace Realism.TraderShortages;

[Injectable(InjectionType.Singleton)]
public sealed class StockRouter(JsonUtil json, TraderStockState state) : StaticRouter(json,
[
    new RouteAction<EmptyRequestData>("/RealismShortages/GetStatus", (_, _, _, _, token) =>
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(JsonSerializer.Serialize(state.Report));
    })
]);
