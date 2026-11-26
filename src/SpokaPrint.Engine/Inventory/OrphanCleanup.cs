using System.Text;
using System.Text.Json;
using SpokaPilote.Core.Infrastructure;

namespace SpokaPrint.Engine.Inventory;

/// <summary>Éléments orphelins : ports TCP/IP et pilotes tiers qu'aucune file d'impression n'utilise.</summary>
public sealed class CleanupPlan
{
    public List<PortInfo> Ports { get; init; } = new();
    public List<DriverInfo> Drivers { get; init; } = new();
    public bool IsEmpty => Ports.Count == 0 && Drivers.Count == 0;

    public string Summary => IsEmpty
        ? "Aucun port ni pilote orphelin."
        : $"{Ports.Count} port(s) et {Drivers.Count} pilote(s) inutilisé(s).";

    public static CleanupPlan From(LocalInventorySnapshot inventory, bool ports = true, bool drivers = true) => new()
    {
        Ports = ports ? inventory.OrphanPorts.ToList() : new(),
        Drivers = drivers ? inventory.OrphanDrivers.ToList() : new(),
    };
}

public sealed record CleanupItemResult(string Kind, string Name, bool Ok, string Message);

public sealed class CleanupResult
{
    public string? BackupFolder { get; init; }
    public List<CleanupItemResult> Items { get; } = new();
    public bool HasFailures => Items.Any(i => !i.Ok);
    public bool AllFailed => Items.Count > 0 && Items.All(i => !i.Ok);
    public int ExitCode => AllFailed ? ExitCodes.Error : HasFailures ? ExitCodes.Partial : ExitCodes.Ok;
}

/// <summary>
/// Nettoyage des ports et pilotes d'impression orphelins, après sauvegarde. Le pilote est retiré du spouleur
/// (Remove-PrinterDriver) mais son paquet reste dans le magasin de pilotes de Windows : la sauvegarde contient en plus
/// une copie du paquet et un script « restaurer.ps1 » qui recrée ports et pilotes.
/// Chaque élément est revérifié juste avant son retrait (une file a pu être créée entre-temps).
/// </summary>
public static class OrphanCleanup
{
    public static async Task<CleanupResult> ApplyAsync(CleanupPlan plan, bool backup, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!Elevation.IsAdministrator()) throw new InvalidOperationException("Le nettoyage nécessite les droits administrateur.");
        string? folder = null;
        if (backup && !plan.IsEmpty)
        {
            progress?.Report("Sauvegarde des ports et pilotes...");
            folder = WriteBackup(plan, Path.Combine(AppPaths.Backups, $"nettoyage-{DateTime.Now:yyyyMMdd-HHmmss}"));
        }
        var result = new CleanupResult { BackupFolder = folder };

        foreach (var port in plan.Ports)
        {
            ct.ThrowIfCancellationRequested();
            var now = LocalInventory.Read();
            if (now.Ports.FirstOrDefault(p => p.Name.Equals(port.Name, StringComparison.OrdinalIgnoreCase)) is not { IsUnused: true })
            {
                result.Items.Add(new CleanupItemResult("port", port.Name, true, "conservé : utilisé entre-temps ou déjà absent"));
                continue;
            }
            progress?.Report($"Retrait du port {port.Name}...");
            var q = ProcessRunner.PsQuote(port.Name);
            var script = $"for ($i = 0; $i -lt 10; $i++) {{ if (-not (Get-PrinterPort -Name {q} -ErrorAction SilentlyContinue)) {{ break }}; " +
                         $"try {{ Remove-PrinterPort -Name {q} -ErrorAction Stop }} catch {{ Start-Sleep -Milliseconds 500 }} }}; " +
                         $"if (Get-PrinterPort -Name {q} -ErrorAction SilentlyContinue) {{ 'PORT_KEPT' }}";
            var r = await ProcessRunner.RunPowerShellAsync(script, TimeSpan.FromMinutes(1), ct).ConfigureAwait(false);
            var ok = r.ExitCode == 0 && !r.StdOut.Contains("PORT_KEPT");
            result.Items.Add(new CleanupItemResult("port", port.Name, ok, ok ? "retiré" : "encore retenu par le spouleur (il disparaîtra à son redémarrage)"));
        }

        foreach (var driver in plan.Drivers)
        {
            ct.ThrowIfCancellationRequested();
            var now = LocalInventory.Read();
            if (now.Drivers.FirstOrDefault(d => d.Name.Equals(driver.Name, StringComparison.OrdinalIgnoreCase) && d.Environment == driver.Environment) is not { IsUnused: true, IsInbox: false })
            {
                result.Items.Add(new CleanupItemResult("pilote", driver.Name, true, "conservé : utilisé entre-temps ou déjà absent"));
                continue;
            }
            progress?.Report($"Retrait du pilote {driver.Name}...");
            var script = $"Remove-PrinterDriver -Name {ProcessRunner.PsQuote(driver.Name)}" +
                         (driver.Environment.Length > 0 ? $" -PrinterEnvironment {ProcessRunner.PsQuote(driver.Environment)}" : "");
            var r = await ProcessRunner.RunPowerShellAsync(script, TimeSpan.FromMinutes(2), ct).ConfigureAwait(false);
            var ok = r.ExitCode == 0;
            result.Items.Add(new CleanupItemResult("pilote", driver.Name, ok, ok ? "retiré (paquet conservé dans le magasin de pilotes)" : FirstLine(r.StdErr)));
        }
        Log.Info($"Nettoyage des imprimantes : {result.Items.Count(i => i.Ok)} élément(s) traités, {result.Items.Count(i => !i.Ok)} échec(s){(folder is null ? "" : $", sauvegarde {folder}")}.");
        return result;
    }

    /// <summary>Écrit la sauvegarde (ports.json, drivers.json, paquets de pilotes, restaurer.ps1) et renvoie son dossier.</summary>
    public static string WriteBackup(CleanupPlan plan, string folder)
    {
        Directory.CreateDirectory(folder);
        var json = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        File.WriteAllText(Path.Combine(folder, "ports.json"), JsonSerializer.Serialize(plan.Ports.Select(p => p.Port), json));
        File.WriteAllText(Path.Combine(folder, "drivers.json"), JsonSerializer.Serialize(plan.Drivers.Select(d => new { d.Name, d.Environment, d.MajorVersion, d.InfPath, d.Manufacturer }), json));

        var packages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in plan.Drivers.Where(d => d.InfPath is not null))
        {
            var source = Path.GetDirectoryName(d.InfPath!);
            if (source is null || !Directory.Exists(source) || packages.ContainsKey(source)) continue;
            var target = Path.Combine(folder, "paquets", Path.GetFileName(source));
            try
            {
                CopyDirectory(source, target);
                packages[source] = Path.Combine("paquets", Path.GetFileName(source), Path.GetFileName(d.InfPath!));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Paquet du pilote « {d.Name} » non copié : {ex.Message}");
            }
        }
        File.WriteAllText(Path.Combine(folder, "restaurer.ps1"), BuildRestoreScript(plan, packages), new UTF8Encoding(true));
        return folder;
    }

    /// <summary>Script PowerShell qui recrée les ports et pilotes sauvegardés (à lancer en administrateur).</summary>
    internal static string BuildRestoreScript(CleanupPlan plan, IReadOnlyDictionary<string, string> packages)
    {
        var q = ProcessRunner.PsQuote;
        var sb = new StringBuilder();
        sb.AppendLine("# Restauration SpokaPrint : recrée les ports et pilotes d'impression retirés par le nettoyage.");
        sb.AppendLine("# À exécuter dans une console PowerShell administrateur, depuis ce dossier.");
        sb.AppendLine("$ErrorActionPreference = 'Continue'");
        sb.AppendLine("Set-Location -LiteralPath $PSScriptRoot");
        foreach (var p in plan.Ports.Select(p => p.Port))
        {
            sb.AppendLine(p.Protocol == "lpr"
                ? $"if (-not (Get-PrinterPort -Name {q(p.Name)} -ErrorAction SilentlyContinue)) {{ Add-PrinterPort -Name {q(p.Name)} -LprHostAddress {q(p.Host)} -LprQueueName {q(p.LprQueue ?? "lp")} }}"
                : $"if (-not (Get-PrinterPort -Name {q(p.Name)} -ErrorAction SilentlyContinue)) {{ Add-PrinterPort -Name {q(p.Name)} -PrinterHostAddress {q(p.Host)} -PortNumber {p.PortNumber} }}");
        }
        foreach (var inf in packages.Values.Distinct(StringComparer.OrdinalIgnoreCase))
            sb.AppendLine($"pnputil.exe /add-driver {q(inf)}");
        foreach (var d in plan.Drivers)
            sb.AppendLine($"Add-PrinterDriver -Name {q(d.Name)}" + (d.Environment.Length > 0 ? $" -PrinterEnvironment {q(d.Environment)}" : ""));
        return sb.ToString();
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        foreach (var dir in Directory.GetDirectories(source)) CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
    }

    private static string FirstLine(string s) =>
        s.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => !l.StartsWith('+') && !l.StartsWith("Au caractère") && !l.StartsWith("At line")) ?? s.Trim();
}
