using System.Globalization;
using SpokaPrint.Engine.Discovery;

namespace SpokaPrint.Engine.Export;

/// <summary>Export des imprimantes découvertes (CSV pour un tableur, JSON pour un outil ou un profil).</summary>
public static class DiscoveryExport
{
    public static readonly string[] Headers =
    {
        "Adresse", "Nom d'hôte", "Constructeur", "Modèle", "N° de série", "Adresse MAC", "Emplacement", "Protocoles",
        "Identifiée par", "Compteur de pages", "État", "Alertes", "Consommables", "Niveau le plus bas (%)", "Installée sur ce poste",
    };

    public static IEnumerable<IReadOnlyList<string?>> Rows(IEnumerable<NetworkPrinter> printers) =>
        printers.Select(p => (IReadOnlyList<string?>)new[]
        {
            p.Address, p.HostName, p.Manufacturer, p.Model, p.SerialNumber, p.MacAddress, p.Location, p.Protocols,
            string.Join("+", p.IdentifiedBy), p.PageCount?.ToString(CultureInfo.InvariantCulture), p.State,
            string.Join(", ", p.Alerts), string.Join(" · ", p.Supplies.Select(s => s.Label)),
            p.LowestSupplyPercent?.ToString(CultureInfo.InvariantCulture), p.InstalledAs,
        });

    public static void WriteCsv(string path, IEnumerable<NetworkPrinter> printers, char delimiter) =>
        Csv.Write(path, Headers, Rows(printers), delimiter);

    public static void WriteJson(string path, DiscoveryResult result)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, result.ToJson());
    }
}
