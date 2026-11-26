using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Printers;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Install;

namespace SpokaPrint.Cli;

/// <summary>install, remove.</summary>
internal static partial class Program
{
    private static async Task<int> InstallAsync(Args a, CancellationToken ct)
    {
        var target = a.Positional(0);
        if (string.IsNullOrWhiteSpace(target)) return Usage("install");
        if (a.Flag("ipp") && a.Flag("tcp")) throw new ArgumentException("--ipp et --tcp sont incompatibles.");
        var dryRun = a.Flag("dry-run");
        var settings = LoadSettings(a);
        Banner();
        if (!dryRun && !Elevation.IsAdministrator())
        {
            WriteLine("L'ajout d'une imprimante nécessite une console administrateur (ou --dry-run pour simuler).", ConsoleColor.Red);
            return ExitCodes.Error;
        }

        var request = new InstallRequest
        {
            Target = target,
            Name = a.Value("name"),
            Location = a.Value("location"),
            DriverName = a.Value("driver"),
            Mode = a.Flag("ipp") ? ConnectionMode.Ipp : a.Flag("tcp") ? ConnectionMode.TcpIp : ConnectionMode.Auto,
            SetDefault = a.Flag("default"),
            Shared = a.Flag("share"),
            PrintTestPage = a.Flag("test-page"),
        };
        var plan = await PrinterSetup.PlanAsync(request, settings, LoadPrintSettings(a), Steps(), ct);
        if (plan.Error is not null) { WriteLine(plan.Error, ConsoleColor.Red); return ExitCodes.Error; }

        var printer = plan.Printer!;
        WriteLine($"\nImprimante : {printer.DisplayName} ({printer.Address})" +
                  (printer.SerialNumber is null ? "" : $" · S/N {printer.SerialNumber}"), ConsoleColor.White);
        WriteLine("Pilotes vérifiés possibles :", ConsoleColor.Gray);
        foreach (var o in plan.Options)
            WriteLine($"  {(o == plan.Driver ? "→" : " ")} {o}{(o.Kind == PrinterDriverOptionKind.VendorPage ? "  " + o.Url : "")}", o == plan.Driver ? ConsoleColor.Cyan : ConsoleColor.DarkGray);
        foreach (var n in plan.Notes) WriteLine($"  ⚠ {n}", ConsoleColor.Yellow);
        if (plan.Driver is null) { WriteLine("Aucun pilote utilisable : installation impossible.", ConsoleColor.Red); return ExitCodes.Error; }

        WriteLine($"\nFile d'impression : « {plan.Name} » · {plan.ConnectionLabel} · pilote {plan.Driver.Label}" +
                  (request.SetDefault ? " · par défaut" : "") + (request.Shared ? " · partagée" : "") + (request.PrintTestPage ? " · page de test" : ""), ConsoleColor.White);

        if (a.Flag("verify"))
        {
            var (ok, message) = await PrinterSetup.VerifyAsync(plan, settings, Steps(), ct);
            WriteLine((ok ? "✓ " : "✗ ") + message, ok ? ConsoleColor.Green : ConsoleColor.Red);
            if (!ok) return ExitCodes.Error;
        }
        if (dryRun)
        {
            WriteLine("SIMULATION : rien n'a été installé.", ConsoleColor.Cyan);
            return ExitCodes.Ok;
        }
        if (!ConfirmOrYes(a, "Installer cette imprimante ?")) return ExitCodes.Ok;

        var result = await PrinterSetup.InstallAsync(plan, settings, Steps(), ct);
        WriteLine((result.Success ? "✓ " : "✗ ") + result.Message, result.Success ? ConsoleColor.Green : ConsoleColor.Red);
        return result.Success ? ExitCodes.Ok : ExitCodes.Error;
    }

    private static async Task<int> RemoveAsync(Args a, CancellationToken ct)
    {
        var name = a.Positional(0);
        if (string.IsNullOrWhiteSpace(name)) return Usage("remove");
        var dryRun = a.Flag("dry-run");
        Banner();
        var inventory = PrinterInventory.Read();
        var printer = inventory.Find(name);
        if (printer is null) { WriteLine($"Imprimante « {name} » introuvable sur ce poste.", ConsoleColor.Red); return ExitCodes.Error; }
        WriteLine($"Imprimante : {printer.Name} — {PrinterDeployPlanner.DescribeExisting(printer)}, pilote « {printer.DriverName} »", ConsoleColor.White);
        if (!printer.IsNetwork && !printer.IsConnection)
        {
            WriteLine($"Imprimante locale ou virtuelle (port {printer.PortName}) : non gérée par SpokaPrint.", ConsoleColor.Red);
            return ExitCodes.Error;
        }
        var portNote = printer.PortKind == InstalledPortKind.TcpIp
            ? inventory.IsPortUnused(printer.PortName, printer.Name) ? $"le port « {printer.PortName} » sera aussi retiré" : $"le port « {printer.PortName} » est conservé (autre imprimante)"
            : "";
        if (portNote.Length > 0) WriteLine($"  {portNote} ; le pilote reste installé.", ConsoleColor.Gray);
        if (printer.IsDefault) WriteLine("  ⚠ C'est l'imprimante par défaut de l'utilisateur courant.", ConsoleColor.Yellow);
        if (dryRun) { WriteLine("SIMULATION : rien n'a été retiré.", ConsoleColor.Cyan); return ExitCodes.Ok; }
        if (!Elevation.IsAdministrator()) { WriteLine("Le retrait nécessite une console administrateur.", ConsoleColor.Red); return ExitCodes.Error; }
        if (!ConfirmOrYes(a, "Retirer cette imprimante ?")) return ExitCodes.Ok;
        var (ok, message) = await PrinterProfileDeployer.RemoveAsync(printer.Name, ct);
        WriteLine((ok ? "✓ " : "✗ ") + message, ok ? ConsoleColor.Green : ConsoleColor.Red);
        return ok ? ExitCodes.Ok : ExitCodes.Error;
    }
}
