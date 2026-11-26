using System.Text.Json;
using SpokaPrint.Engine.Inventory;

namespace SpokaPrint.Engine.Export;

/// <summary>Export de l'inventaire local (files, pilotes, ports).</summary>
public static class InventoryExport
{
    public static readonly string[] Headers =
    {
        "Poste", "Imprimante", "Type", "Destination", "Port", "Pilote", "État", "Travaux", "Par défaut", "Partagée", "Emplacement", "Commentaire",
    };

    public static IEnumerable<IReadOnlyList<string?>> Rows(LocalInventorySnapshot s) =>
        s.Queues.Select(q => (IReadOnlyList<string?>)new[]
        {
            s.ComputerName, q.Name, q.Kind, q.Target, q.Printer.PortName, q.Printer.DriverName, q.State, q.Jobs.ToString(),
            q.Printer.IsDefault ? "oui" : "non", q.Printer.Shared ? "oui" : "non", q.Printer.Location, q.Printer.Comment,
        });

    public static void WriteCsv(string path, LocalInventorySnapshot s, char delimiter) => Csv.Write(path, Headers, Rows(s), delimiter);

    public static object ToDocument(LocalInventorySnapshot s) => new
    {
        computer = s.ComputerName,
        date = s.Date,
        product = SpokaPrintProduct.VersionLabel,
        printers = s.Queues.Select(q => new
        {
            name = q.Name, type = q.Kind, target = q.Target, port = q.Printer.PortName, host = q.Printer.Host, protocol = q.Printer.Protocol,
            driver = q.Printer.DriverName, state = q.State, jobs = q.Jobs, isDefault = q.Printer.IsDefault, shared = q.Printer.Shared,
            location = q.Printer.Location, comment = q.Printer.Comment,
        }),
        drivers = s.Drivers.Select(d => new { name = d.Name, environment = d.Environment, version = d.Version, manufacturer = d.Manufacturer, inf = d.InfPath, inbox = d.IsInbox, usedBy = d.UsedBy }),
        ports = s.Ports.Select(p => new { name = p.Name, host = p.Port.Host, protocol = p.Port.Protocol, portNumber = p.Port.PortNumber, lprQueue = p.Port.LprQueue, usedBy = p.UsedBy }),
    };

    public static void WriteJson(string path, LocalInventorySnapshot s)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, JsonSerializer.Serialize(ToDocument(s), new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }));
    }
}
