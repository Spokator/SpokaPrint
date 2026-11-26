using SpokaPilote.Core.Infrastructure;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Export;
using SpokaPrint.Engine.Inventory;

namespace SpokaPrint.Cli;

/// <summary>inventory, cleanup.</summary>
internal static partial class Program
{
    private static Task<int> InventoryAsync(Args a, CancellationToken ct)
    {
        if (a.Positional(0) is "cleanup" or "nettoyer") return CleanupAsync(a, ct);
        if (a.Positional(0) is not null) return Task.FromResult(Usage("inventory"));
        Banner();
        var s = LocalInventory.Read();
        WriteLine($"\n{s.Queues.Count} file(s) d'impression sur {s.ComputerName} ({s.NetworkCount} réseau) :", ConsoleColor.White);
        foreach (var q in s.Queues)
        {
            var color = q.Printer.IsNetwork || q.Printer.IsConnection ? ConsoleColor.Cyan : ConsoleColor.Gray;
            WriteLine($"  {(q.Printer.IsDefault ? "★" : "•")} {q.Name,-36} {q.Kind,-18} {q.Target}", color);
            WriteLine($"      pilote « {q.Printer.DriverName} » · {q.State}{(q.Jobs > 0 ? $" · {q.Jobs} travail(aux)" : "")}" +
                      $"{(q.Printer.Shared ? " · partagée" : "")}{(q.Printer.Location is null ? "" : " · " + q.Printer.Location)}", ConsoleColor.DarkGray);
        }
        if (a.Flag("drivers"))
        {
            WriteLine($"\n{s.Drivers.Count} pilote(s) d'impression :", ConsoleColor.White);
            foreach (var d in s.Drivers)
                WriteLine($"  {(d.IsInbox ? "·" : d.IsUnused ? "○" : "•")} {d.Name} ({d.Environment} {d.Version}){(d.IsInbox ? " — Windows" : "")}" +
                          $"{(d.IsUnused ? " — inutilisé" : $" — {string.Join(", ", d.UsedBy)}")}", d.IsUnused && !d.IsInbox ? ConsoleColor.Yellow : ConsoleColor.Gray);
        }
        if (a.Flag("ports"))
        {
            WriteLine($"\n{s.Ports.Count} port(s) TCP/IP :", ConsoleColor.White);
            foreach (var p in s.Ports)
                WriteLine($"  {(p.IsUnused ? "○" : "•")} {p.Name,-30} {p.Target}{(p.IsUnused ? " — inutilisé" : $" — {string.Join(", ", p.UsedBy)}")}", p.IsUnused ? ConsoleColor.Yellow : ConsoleColor.Gray);
        }
        var plan = CleanupPlan.From(s);
        if (!plan.IsEmpty) WriteLine($"\n{plan.Summary} Aperçu du nettoyage : spokaprint cleanup --dry-run", ConsoleColor.Yellow);

        var print = PrintSettings.Load();
        if (a.Value("csv") is { } csv) { InventoryExport.WriteCsv(csv, s, print.Delimiter); WriteLine($"Export CSV : {Path.GetFullPath(csv)}", ConsoleColor.Gray); }
        if (a.Value("json") is { } json) { InventoryExport.WriteJson(json, s); WriteLine($"Export JSON : {Path.GetFullPath(json)}", ConsoleColor.Gray); }
        return Task.FromResult(ExitCodes.Ok);
    }

    private static async Task<int> CleanupAsync(Args a, CancellationToken ct)
    {
        Banner();
        var both = !a.Flag("ports") && !a.Flag("drivers");
        var plan = CleanupPlan.From(LocalInventory.Read(), ports: both || a.Flag("ports"), drivers: both || a.Flag("drivers"));
        WriteLine(plan.Summary, plan.IsEmpty ? ConsoleColor.Green : ConsoleColor.White);
        foreach (var p in plan.Ports) WriteLine($"  ○ port   {p.Name,-30} {p.Target}", ConsoleColor.Gray);
        foreach (var d in plan.Drivers) WriteLine($"  ○ pilote {d.Name} ({d.Environment} {d.Version}){(d.Manufacturer is null ? "" : " — " + d.Manufacturer)}", ConsoleColor.Gray);
        if (plan.IsEmpty) return ExitCodes.Ok;
        if (a.Flag("dry-run")) { WriteLine("SIMULATION : rien n'a été retiré.", ConsoleColor.Cyan); return ExitCodes.Ok; }
        if (!Elevation.IsAdministrator()) { WriteLine("Le nettoyage nécessite une console administrateur.", ConsoleColor.Red); return ExitCodes.Error; }
        var backup = !a.Flag("no-backup");
        if (!ConfirmOrYes(a, $"Retirer ces éléments{(backup ? " (après sauvegarde)" : " SANS sauvegarde")} ?")) return ExitCodes.Ok;

        var result = await OrphanCleanup.ApplyAsync(plan, backup, Steps(), ct);
        foreach (var i in result.Items) WriteLine($"  {(i.Ok ? "✓" : "✗")} {i.Kind} {i.Name} — {i.Message}", i.Ok ? ConsoleColor.Green : ConsoleColor.Red);
        if (result.BackupFolder is not null) WriteLine($"Sauvegarde : {result.BackupFolder} (restaurer.ps1 pour revenir en arrière)", ConsoleColor.Gray);
        return result.ExitCode;
    }
}
