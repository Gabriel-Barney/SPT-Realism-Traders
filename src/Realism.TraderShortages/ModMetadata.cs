using SPTarkov.Server.Core.Models.Spt.Mod;

namespace Realism.TraderShortages;

public sealed record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "local.realism.trader-shortages";
    public string Name { get; init; } = "Realism Trader Shortages";
    public string Author { get; init; } = "Gabriel-Barney (port); Fontaine (original Realism)";
    public List<string>? Contributors { get; init; }
    public SemanticVersioning.Version Version { get; init; } = new("0.2.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("=4.1.6");
    public bool HasPrepatcher { get; init; }
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, SemanticVersioning.Range>? ModDependencies { get; init; }
    public string? Url { get; init; } = "https://github.com/Gabriel-Barney/SPT-Realism-Traders";
    public string License { get; init; } = "CC-BY-NC-ND-4.0";
}
