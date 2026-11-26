using SpokaPilote.Core.Printers;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Export;

namespace SpokaPrint.Cli;

/// <summary>discover, find-driver.</summary>
internal static partial class Program
{
    private static async Task<int> DiscoverAsync(Args a, CancellationToken ct)
    {
        var settings = LoadSettings(a);
        var print = LoadPrintSettings(a);
        Banner();

        var specs = new List<string>();
        foreach (var r in a.Values("range")) specs.AddRange(DiscoveryTargets.SplitSpecs(r));
        if (a.Value("ranges-file") is { } file)
        {
            var path = Path.GetFullPath(file);
            if (!File.Exists(path)) { WriteLine($"Fichier de plages introuvable : {path}", ConsoleColor.Red); return ExitCodes.Error; }
            specs.AddRange(DiscoveryTargets.SplitSpecs(await File.ReadAllTextAsync(path, ct)));
        }

        ScanPlan plan;
        try
        {
            plan = specs.Count > 0 ? DiscoveryTargets.Parse(specs) : DiscoveryTargets.LocalSubnets();
        }
        catch (FormatException ex)
        {
            WriteLine("Plages invalides, rien n'a été balayé :", ConsoleColor.Red);
            foreach (var line in ex.Message.Split(Environment.NewLine)) WriteLine($"  ✗ {line}", ConsoleColor.Red);
            return ExitCodes.Usage;
        }
        foreach (var w in plan.Warnings) WriteLine($"  ⚠ {w}", ConsoleColor.Yellow);
        WriteLine($"Plages : {string.Join(", ", plan.Ranges)} — {plan.Count:N0} adresse(s), {print.ScanParallelism} en parallèle", ConsoleColor.White);
        if (plan.Count == 0) return ExitCodes.Error;

        var result = await NetworkScanner.ScanAsync(plan, print, Steps(), ct);
        result.SaveAsLast();
        WriteLine($"\n{result.Printers.Count} imprimante(s) trouvée(s) en {result.Duration.TotalSeconds:0} s :", ConsoleColor.White);
        foreach (var p in result.Printers)
        {
            WriteLine($"  • {p.Address,-15} {p.DisplayName}", ConsoleColor.Cyan);
            var details = new List<string> { p.Protocols };
            if (p.SerialNumber is not null) details.Add($"S/N {p.SerialNumber}");
            if (p.MacAddress is not null) details.Add($"MAC {p.MacAddress}");
            if (p.HostName is not null && p.HostName != p.Address) details.Add(p.HostName);
            if (p.Location is not null) details.Add(p.Location);
            WriteLine($"      {string.Join(" · ", details)}", ConsoleColor.Gray);
            var status = new List<string>();
            if (p.PageCount is { } pages) status.Add($"{pages:N0} pages");
            if (p.State is not null) status.Add(p.State);
            if (p.Supplies.Count > 0) status.Add(p.SuppliesSummary);
            if (status.Count > 0) WriteLine($"      {string.Join(" · ", status)}", p.Supplies.Any(s => s.IsLow) ? ConsoleColor.Yellow : ConsoleColor.Gray);
            if (p.Alerts.Count > 0) WriteLine($"      ⚠ {string.Join(", ", p.Alerts)}", ConsoleColor.Yellow);
            if (p.InstalledAs is not null) WriteLine($"      déjà installée sur ce poste : « {p.InstalledAs} »", ConsoleColor.Green);
            if (a.Flag("drivers"))
            {
                var options = await PrinterDriverResolver.ResolveAsync(p.ToDiscovered(), settings, ct);
                foreach (var o in options.Take(3)) WriteLine($"      ↳ {o}", ConsoleColor.DarkCyan);
            }
        }

        if (a.Value("csv") is { } csv)
        {
            DiscoveryExport.WriteCsv(csv, result.Printers, print.Delimiter);
            WriteLine($"\nExport CSV : {Path.GetFullPath(csv)}", ConsoleColor.Gray);
        }
        if (a.Value("json") is { } json)
        {
            DiscoveryExport.WriteJson(json, result);
            WriteLine($"Export JSON : {Path.GetFullPath(json)} (utilisable par « spokaprint profile from-discovery »)", ConsoleColor.Gray);
        }
        return ExitCodes.Ok;
    }

    private static async Task<int> FindDriverAsync(Args a, CancellationToken ct)
    {
        var model = a.Positional(0);
        if (string.IsNullOrWhiteSpace(model)) return Usage("find-driver");
        var settings = LoadSettings(a);
        Banner();
        await PrinterVendorCatalog.LoadOrganizationCatalogAsync(settings, ct);
        var printer = new DiscoveredPrinter { Address = "0.0.0.0", Model = model.Trim(), Manufacturer = PrinterVendorCatalog.FindVendor(model)?.Name };
        WriteLine($"Modèle : {printer.Model} · constructeur : {printer.Manufacturer ?? "inconnu"}", ConsoleColor.White);
        var options = await PrinterDriverResolver.ResolveAsync(printer, settings, ct);
        if (options.Count == 0) { WriteLine("Aucun pilote trouvé.", ConsoleColor.Yellow); return ExitCodes.Error; }
        foreach (var o in options) WriteLine($"  {o}{(o.Url is null ? "" : "  " + o.Url)}", ConsoleColor.Cyan);
        if (!a.Flag("verify")) return ExitCodes.Ok;

        var installer = new PrinterInstaller(settings);
        foreach (var o in options.Where(o => o.Kind is PrinterDriverOptionKind.MicrosoftCatalog or PrinterDriverOptionKind.LocalRepository))
        {
            WriteLine($"\nVérification de « {o.Label} »...", ConsoleColor.White);
            var (inf, name, error) = await installer.PrepareInfAsync(o, printer, Steps(), ct);
            if (inf is not null)
            {
                WriteLine($"  ✓ Pilote « {name} » vérifié (paquet signé, modèle correspondant) : {inf}", ConsoleColor.Green);
                return ExitCodes.Ok;
            }
            WriteLine($"  ✗ {error}", ConsoleColor.Yellow);
        }
        WriteLine("Aucun paquet téléchargeable n'a passé les contrôles.", ConsoleColor.Red);
        return ExitCodes.Error;
    }
}
