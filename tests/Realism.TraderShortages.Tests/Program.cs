using System.Reflection;
using System.Runtime.Loader;
using Mono.Cecil;

var runtime = args.FirstOrDefault() ?? @"F:\SPT-4.1.6-Mod-Dev - Copy\SPT_Runtime";
AssemblyLoadContext.Default.Resolving += (_, name) =>
    File.Exists(Path.Combine(runtime, name.Name + ".dll"))
        ? AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(runtime, name.Name + ".dll")) : null;
try
{
    if (args.Contains("--inspect"))
    {
        using var module = ModuleDefinition.ReadModule(Path.Combine(runtime, "SPTarkov.Server.Core.dll"));
foreach (var type in module.Types.Where(t => new[] { "TradeHelper", "TradeController", "TradingController", "TraderAssortHelper", "OnLoadOrder", "Info", "SptProfile", "Slot" }.Contains(t.Name)))
        {
            Console.WriteLine(type.FullName);
            foreach (var prop in type.Properties) Console.WriteLine("PROPERTY " + prop);
            foreach (var field in type.Fields.Where(f => f.HasConstant)) Console.WriteLine($"CONST {field.Name}={field.Constant}");
            foreach (var method in type.Methods.Where(m => new[] { "BuyItem", "ResetExpiredTrader", "GetAssort", "ConfirmTrading", "ConfirmRagfairTrading" }.Contains(m.Name)))
            {
                Console.WriteLine(method.FullName);
                foreach (var ins in method.Body.Instructions) Console.WriteLine(ins);
            }
        }
        return 0;
    }
    await StockTests.Run(runtime);
    return 0;
}
catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
