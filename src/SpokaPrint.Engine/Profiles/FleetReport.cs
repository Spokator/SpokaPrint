using System.Globalization;
using SpokaPrint.Engine.Export;

namespace SpokaPrint.Engine.Profiles;

/// <summary>Une ligne par poste : dernier rapport de déploiement déposé dans un dossier partagé.</summary>
public sealed record FleetReportLine(string Computer, DateTime Date, string? Profile, int ExitCode, int Created, int Updated, int UpToDate,
    int Removed, int Failed, bool RebootRequired, bool DryRun, string Summary, string Failures, string File);

/// <summary>Consolidation des rapports &lt;POSTE&gt;.json produits par « spokaprint deploy --report-dir ».</summary>
public static class FleetReport
{
    public static (List<FleetReportLine> Lines, List<string> Unreadable) Read(string folder)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException($"Dossier de rapports introuvable : {folder}");
        var lines = new List<FleetReportLine>();
        var unreadable = new List<string>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json", SearchOption.TopDirectoryOnly))
        {
            var r = DeploymentRunner.ReadReport(file);
            if (r is null || string.IsNullOrWhiteSpace(r.Computer)) { unreadable.Add(Path.GetFileName(file)); continue; }
            int Count(string status) => r.Items.Count(i => i.Status == status);
            lines.Add(new FleetReportLine(r.Computer, r.Date, r.Profile, r.ExitCode, Count("Created"), Count("Updated"), Count("UpToDate"),
                Count("Removed"), Count("Failed"), r.RebootRequired, r.DryRun, r.Summary,
                string.Join(" ; ", r.Items.Where(i => i.Status == "Failed").Select(i => $"{i.Name} : {i.Message}").Concat(r.Errors)),
                Path.GetFileName(file)));
        }
        // Postes en échec d'abord, puis par nom.
        return (lines.OrderByDescending(l => l.ExitCode is 1 or 2).ThenBy(l => l.Computer, StringComparer.OrdinalIgnoreCase).ToList(), unreadable);
    }

    public static readonly string[] Headers =
    {
        "Poste", "Date", "Profil", "Code", "Créées", "Mises à jour", "À jour", "Retirées", "Échecs", "Redémarrage requis", "Simulation", "Résumé", "Détail des échecs",
    };

    public static void WriteCsv(string path, IEnumerable<FleetReportLine> lines, char delimiter) =>
        Csv.Write(path, Headers, lines.Select(l => (IReadOnlyList<string?>)new[]
        {
            l.Computer, l.Date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), l.Profile, l.ExitCode.ToString(CultureInfo.InvariantCulture),
            l.Created.ToString(CultureInfo.InvariantCulture), l.Updated.ToString(CultureInfo.InvariantCulture), l.UpToDate.ToString(CultureInfo.InvariantCulture),
            l.Removed.ToString(CultureInfo.InvariantCulture), l.Failed.ToString(CultureInfo.InvariantCulture),
            l.RebootRequired ? "oui" : "non", l.DryRun ? "oui" : "non", l.Summary, l.Failures,
        }), delimiter);
}
