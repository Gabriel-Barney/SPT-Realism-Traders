using System.Reflection;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;

namespace Realism.TraderShortages;

public sealed record StockOptions
{
    // Storyteller ships in SPT 4.1.6's trader database but is missing from the Traders enum.
    public static readonly MongoId Storyteller = new("6864e812f9fe664cb8b8e152");
    // Every trader SPT itself ships (Prapor..Jaeger, Fence, Lightkeeper, BTR, Ref, Storyteller).
    // Any other trader in the database was added by a mod.
    public static IReadOnlySet<MongoId> VanillaTraders { get; } = typeof(Traders)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(MongoId))
        .Select(f => (MongoId)f.GetValue(null)!)
        .Append(Storyteller)
        .ToHashSet();
    public static bool IsModded(MongoId trader) => !VanillaTraders.Contains(trader);

    public bool Enabled { get; init; } = true;
    public int RefreshSecondsMin { get; init; } = 1800;
    public int RefreshSecondsMax { get; init; } = 2700;
    public int PlayerCountOverride { get; init; }
    public double StockModifier { get; init; }
    public double MinimumStockModifier { get; init; }
    public double AmmoStockMultiplier { get; init; } = 1;
    public string[] ExcludedProfileIds { get; init; } = [];
    public string[] TraderIds { get; init; } =
    [
        "54cb50c76803fa8b248b4571", "54cb57776803fa99248b456e", "58330581ace78e27b8b10cee",
        "5935c25fb3acc3127c3d8cd9", "5a7c2eca46aef81a7ca2145d", "5ac3b934156ae10c4430e83c", "5c0647fdd443bc2504c2d371"
    ];
    // Modded traders receive stock rolls on their own native restock interval.
    public bool IncludeModdedTraders { get; init; } = true;
    public string[] ExcludedTraderIds { get; init; } = [];

    public void Validate()
    {
        if (RefreshSecondsMin is < 5 or > 86400 || RefreshSecondsMax < RefreshSecondsMin || RefreshSecondsMax > 86400)
            throw new InvalidDataException("Refresh seconds must be 5..86400, with max >= min.");
        if (PlayerCountOverride is < 0 or > 1000)
            throw new InvalidDataException("PlayerCountOverride must be 0 (automatic) or 1..1000.");
        if (!double.IsFinite(StockModifier) || StockModifier is < 0 or > 1000
            || !double.IsFinite(MinimumStockModifier) || MinimumStockModifier is < 0 or > 1000
            || !double.IsFinite(AmmoStockMultiplier) || AmmoStockMultiplier is <= 0 or > 1000)
            throw new InvalidDataException("Stock modifiers must be finite 0..1000; ammo multiplier must be >0..1000.");
        if (TraderIds is null || ExcludedProfileIds is null || ExcludedTraderIds is null || TraderIds.Length == 0
            || TraderIds.Concat(ExcludedProfileIds).Concat(ExcludedTraderIds).Any(id => id is null || id.Length != 24 || !id.All(Uri.IsHexDigit))
            || TraderIds.Distinct(StringComparer.OrdinalIgnoreCase).Count() != TraderIds.Length)
            throw new InvalidDataException("TraderIds, ExcludedTraderIds and ExcludedProfileIds must contain valid 24-character IDs; traders must be unique.");
        if (TraderIds.Intersect(ExcludedTraderIds, StringComparer.OrdinalIgnoreCase).Any())
            throw new InvalidDataException("A trader cannot be in both TraderIds and ExcludedTraderIds.");
        // Fence/BTR have their own assort lifecycles, which this mod deliberately does not hook.
        if (TraderIds.Any(id => new[] { "579dc571d53a0658a154fbec", "656f0f98d80a697f855d34b1", "6617beeaa9cfa777ca915b7c" }
            .Contains(id, StringComparer.OrdinalIgnoreCase)))
            throw new InvalidDataException("Fence, BTR and Arena cannot be selected for standard trader stock rolls.");
    }
    // Listed traders also take RefreshSecondsMin/Max; automatically included modded traders keep their own.
    public bool Lists(MongoId trader) => TraderIds.Contains(trader.ToString(), StringComparer.OrdinalIgnoreCase);
    public bool Selects(MongoId trader) =>
        !ExcludedTraderIds.Contains(trader.ToString(), StringComparer.OrdinalIgnoreCase)
        && (Lists(trader) || IncludeModdedTraders && IsModded(trader));
}
