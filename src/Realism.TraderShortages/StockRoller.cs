using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;

namespace Realism.TraderShortages;

public sealed record StockRule(double Minimum = 0, double MaximumPerPlayer = 0, double MaximumFixed = 0,
    double LoyaltyAdd = 0, bool CanShortage = true, bool Ammo = false, double Maximum = 0,
    double Chance = 0, double PenThreshold = 0, double DamageThreshold = 0, bool StockModifiers = false)
{
    public void Validate()
    {
        if (new[] { Minimum, MaximumPerPlayer, MaximumFixed, LoyaltyAdd, Maximum, Chance, PenThreshold, DamageThreshold }
            .Any(x => !double.IsFinite(x) || x < 0) || Chance > 100 || (Ammo && Maximum < Minimum)
            || (!Ammo && MaximumFixed + MaximumPerPlayer < Minimum))
            throw new InvalidDataException("Invalid stock rule.");
    }
}
public sealed record StockUpdate(Item Item, Upd Properties);

public sealed class StockRuleCatalog(Dictionary<string, StockRule> categories, Dictionary<string, StockRule> calibers)
{
    public void Validate()
    {
        if (categories.Count == 0 || calibers.Count == 0) throw new InvalidDataException("Stock data is empty.");
        foreach (var (id, rule) in categories)
        {
            if (id.Length != 24 || !id.All(Uri.IsHexDigit) || rule is null || rule.Ammo)
                throw new InvalidDataException("Invalid category rule.");
            rule.Validate();
        }
        foreach (var rule in calibers.Values)
        {
            if (rule is null || !rule.Ammo) throw new InvalidDataException("Invalid ammo rule.");
            rule.Validate();
        }
    }

    public StockRule? Resolve(TemplateItem template)
    {
        var props = template.Properties;
        var parent = template.Parent.ToString();
        if (parent == "5485a8684bdc2da71d8b4567")
            return props?.Caliber is { } caliber && calibers.TryGetValue(caliber, out var ammo) ? ammo
                // The upstream fallback only matched an empty caliber. Cover new/custom calibers explicitly.
                : new(Minimum: 40, Maximum: 80, Ammo: true, Chance: 25, PenThreshold: 60, DamageThreshold: 60);
        if (parent == "5448bc234bdc2d3c308b4569")
        {
            var capacity = props?.Cartridges?.FirstOrDefault()?.MaxCount ?? double.PositiveInfinity;
            return new(MaximumPerPlayer: capacity <= 35 ? 4 : capacity <= 45 ? 3 : 1, LoyaltyAdd: 1, StockModifiers: true);
        }
        if (parent == "543be5dd4bdc2deb348b4569")
            return template.Id == "5449016a4bdc2d6f028b456f" ? new(30000, 300000, CanShortage: false)
                : new(350, 9000, CanShortage: false);
        return categories.GetValueOrDefault(parent);
    }
}

public static class StockRoller
{
    public static double Draw(double min, double max, Func<double> next) => Math.Floor(next() * (max - min + 1)) + min;
    public static double Roll(StockRule rule, TemplateItemProperties props, double loyalty, int players,
        Func<double> next, StockOptions? options = null)
    {
        options ??= new();
        players = Math.Max(1, players);
        loyalty = double.IsFinite(loyalty) ? Math.Clamp(loyalty, 1, 4) : 1;
        // Preserve upstream's exact LL bonuses, including its behavior at fractional average loyalty.
        var shortageBonus = loyalty == 4 ? 2 : loyalty == 3 ? 1 : 0;
        double min = rule.Minimum, max;
        if (rule.Ammo)
        {
            var stackBonus = loyalty == 4 ? 1.25 : loyalty == 3 ? 1.12 : loyalty == 2 ? 1.05 : 1;
            min *= stackBonus * players * options.AmmoStockMultiplier;
            max = rule.Maximum * stackBonus * players * options.AmmoStockMultiplier;
            double stockModifier = 1, oddsModifier = 1;
            var damage = (props.Damage ?? 0) * (props.ProjectileCount ?? 1);
            if (rule.DamageThreshold > 0 && damage >= rule.DamageThreshold)
            { stockModifier = rule.DamageThreshold / damage; oddsModifier = damage / rule.DamageThreshold; }
            else if (rule.PenThreshold > 0 && props.PenetrationPower is > 0)
            { stockModifier = rule.PenThreshold / props.PenetrationPower.Value; oddsModifier = props.PenetrationPower.Value / rule.PenThreshold; }
            if (Draw(0, 100, next) <= (rule.Chance - shortageBonus * 10) * oddsModifier) return 0;
            return Math.Max(0, Math.Floor(Math.Min(Math.Floor(Draw(min * stockModifier, max * stockModifier, next) + 0.5), max * 1.2) + 0.5));
        }
        if (rule.StockModifiers) min += options.MinimumStockModifier;
        max = Math.Max(min, rule.MaximumFixed + rule.MaximumPerPlayer * players
            + (rule.StockModifiers ? options.StockModifier * players : 0) + rule.LoyaltyAdd * Math.Max(loyalty - 2, 0));
        if (rule.CanShortage && Draw(0, 100, next) < 30 - shortageBonus * 4) return Math.Floor(min);
        var count = Draw(min, max, next);
        for (var retry = 0; count == 0 && retry < shortageBonus; retry++) count = Draw(min, max, next);
        return Math.Max(0, Math.Floor(count));
    }

    public static StockUpdate[] Plan(Trader trader, IReadOnlyDictionary<MongoId, TemplateItem> templates,
        StockRuleCatalog catalog, double loyalty, int players, Func<double> next, StockOptions options)
    {
        var plan = new List<StockUpdate>();
        foreach (var item in trader.Assort.Items.Where(i => i.ParentId == "hideout"
            && trader.Assort.BarterScheme.ContainsKey(i.Id) && i.Upd?.StackObjectsCount is not null))
        {
            if (!templates.TryGetValue(item.Template, out var template) || template.Properties is null) continue;
            var rule = catalog.Resolve(template);
            if (rule is null) continue;
            var count = Roll(rule, template.Properties, loyalty, players, next, options);
            if (!double.IsFinite(count) || count < 0) throw new InvalidDataException($"Invalid stock roll for {item.Template}");
            plan.Add(new(item, item.Upd! with { StackObjectsCount = count, OriginalStackObjectsCount = count, UnlimitedCount = false }));
        }
        return plan.ToArray();
    }
    public static void Apply(IEnumerable<StockUpdate> plan) { foreach (var update in plan) update.Item.Upd = update.Properties; }
}
