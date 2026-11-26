using System.Management;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Printers;

namespace SpokaPrint.Engine.Inventory;

/// <summary>File d'impression du poste, avec son état.</summary>
public sealed record QueueInfo(InstalledPrinter Printer, string State, int Jobs)
{
    public string Name => Printer.Name;
    public string Kind => Printer.PortKind switch
    {
        InstalledPortKind.TcpIp => Printer.Protocol == "lpr" ? "TCP/IP (LPR)" : "TCP/IP",
        InstalledPortKind.Ipp => "IPP",
        InstalledPortKind.Wsd => "WSD",
        InstalledPortKind.Connection => "Connexion partagée",
        _ => "Locale / virtuelle",
    };
    public string Target => PrinterDeployPlanner.DescribeExisting(Printer);
}

/// <summary>Pilote d'impression installé (MSFT_PrinterDriver).</summary>
public sealed record DriverInfo(string Name, string Environment, int? MajorVersion, string? InfPath, string? Manufacturer, IReadOnlyList<string> UsedBy)
{
    /// <summary>Pilote fourni par Windows (PDF, XPS, IPP, Bureau à distance...) : jamais proposé au nettoyage.</summary>
    public bool IsInbox => LocalInventory.IsInboxDriver(Name, Manufacturer, InfPath);
    public bool IsUnused => UsedBy.Count == 0;
    public string Version => MajorVersion switch { 3 => "v3", 4 => "v4", { } v => $"v{v}", _ => "" };
}

/// <summary>Port d'imprimante TCP/IP du poste et files qui l'utilisent.</summary>
public sealed record PortInfo(InstalledPort Port, IReadOnlyList<string> UsedBy)
{
    public string Name => Port.Name;
    public bool IsUnused => UsedBy.Count == 0;
    public string Target => Port.Protocol == "lpr" ? $"{Port.Host} LPR/{Port.LprQueue}" : $"{Port.Host}:{Port.PortNumber}";
}

public sealed class LocalInventorySnapshot
{
    public DateTime Date { get; init; } = DateTime.Now;
    public string ComputerName { get; init; } = System.Environment.MachineName;
    public List<QueueInfo> Queues { get; init; } = new();
    public List<DriverInfo> Drivers { get; init; } = new();
    public List<PortInfo> Ports { get; init; } = new();
    public PrinterInventory Raw { get; init; } = new();

    public QueueInfo? Default => Queues.FirstOrDefault(q => q.Printer.IsDefault);
    public int NetworkCount => Queues.Count(q => q.Printer.IsNetwork || q.Printer.IsConnection);
    public IEnumerable<PortInfo> OrphanPorts => Ports.Where(p => p.IsUnused);
    public IEnumerable<DriverInfo> OrphanDrivers => Drivers.Where(d => d.IsUnused && !d.IsInbox);
}

/// <summary>Inventaire en lecture seule des imprimantes, pilotes et ports d'impression du poste (WMI).</summary>
public static class LocalInventory
{
    public static LocalInventorySnapshot Read()
    {
        var raw = PrinterInventory.Read();
        var states = ReadStates();
        var jobs = ReadJobCounts();
        var queues = raw.Printers
            .OrderByDescending(p => p.IsDefault).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(p => new QueueInfo(p, states.GetValueOrDefault(p.Name, ""), jobs.GetValueOrDefault(p.Name)))
            .ToList();
        var ports = raw.TcpPorts
            .Select(port => new PortInfo(port, raw.Printers.Where(p => p.PortName.Equals(port.Name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name).ToList()))
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var drivers = ReadDrivers(raw.Printers);
        return new LocalInventorySnapshot { Queues = queues, Ports = ports, Drivers = drivers, Raw = raw };
    }

    private static Dictionary<string, string> ReadStates()
    {
        var states = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, PrinterStatus, WorkOffline, DetectedErrorState FROM Win32_Printer");
            foreach (var o in s.Get())
                using (o)
                    states[o["Name"]?.ToString() ?? ""] = StateLabel(ToInt(o["PrinterStatus"]), o["WorkOffline"] is true, ToInt(o["DetectedErrorState"]));
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn($"État des imprimantes illisible : {ex.Message}");
        }
        return states;
    }

    /// <summary>Win32_Printer.PrinterStatus / WorkOffline / DetectedErrorState → libellé.</summary>
    public static string StateLabel(int? status, bool offline, int? error)
    {
        if (offline) return "hors ligne";
        var e = error switch
        {
            4 => "plus de papier", 5 => "toner bas", 6 => "plus de toner", 7 => "capot ouvert", 8 => "bourrage",
            9 => "hors ligne", 10 => "intervention requise", 11 => "bac de sortie plein", _ => null,
        };
        if (e is not null) return e;
        return status switch
        {
            3 => "prête",
            4 => "impression",
            5 => "préchauffage",
            6 => "arrêtée",
            7 => "hors ligne",
            _ => "prête",
        };
    }

    private static Dictionary<string, int> ReadJobCounts()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name FROM Win32_PrintJob");
            foreach (var o in s.Get())
                using (o)
                {
                    // « Nom de l'imprimante, 12 » : le numéro du travail est après la dernière virgule.
                    var name = o["Name"]?.ToString() ?? "";
                    var cut = name.LastIndexOf(',');
                    if (cut > 0) counts[name[..cut]] = counts.GetValueOrDefault(name[..cut]) + 1;
                }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Log.Debug($"Travaux d'impression illisibles : {ex.Message}");
        }
        return counts;
    }

    private static List<DriverInfo> ReadDrivers(IReadOnlyCollection<InstalledPrinter> printers)
    {
        var list = new List<DriverInfo>();
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(@"root\StandardCimv2"),
                new ObjectQuery("SELECT Name, PrinterEnvironment, MajorVersion, InfPath, Manufacturer FROM MSFT_PrinterDriver"));
            foreach (var o in s.Get())
                using (o)
                {
                    var name = o["Name"]?.ToString() ?? "";
                    if (name.Length == 0) continue;
                    list.Add(new DriverInfo(name, o["PrinterEnvironment"]?.ToString() ?? "", ToInt(o["MajorVersion"]),
                        NullIfEmpty(o["InfPath"]?.ToString()), NullIfEmpty(o["Manufacturer"]?.ToString()),
                        printers.Where(p => p.DriverName.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name).ToList()));
                }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn($"Pilotes d'impression illisibles : {ex.Message}");
            // Repli : noms seuls (Win32_PrinterDriver, via le moteur).
            foreach (var name in PrinterDriverResolver.InstalledPrinterDrivers())
                list.Add(new DriverInfo(name, "", null, null, null, printers.Where(p => p.DriverName.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(p => p.Name).ToList()));
        }
        return list.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static readonly string[] InboxNames =
    {
        "Microsoft Print To PDF", "Microsoft XPS Document Writer", "Microsoft Shared Fax Driver", "Microsoft IPP Class Driver",
        "Microsoft enhanced Point and Print compatibility driver", "Microsoft Software Printer Driver", "Remote Desktop Easy Print",
        "Microsoft PS Class Driver", "Microsoft PCL6 Class Driver", "Microsoft Print To PDF Driver", "Send to Microsoft OneNote",
        "Microsoft Universal Print Class Driver", "Microsoft Mopria Class Driver", "Generic / Text Only",
    };

    /// <summary>Pilote fourni avec Windows (jamais retiré par le nettoyage).</summary>
    public static bool IsInboxDriver(string name, string? manufacturer, string? infPath)
    {
        if (InboxNames.Any(n => name.StartsWith(n, StringComparison.OrdinalIgnoreCase))) return true;
        if (string.Equals(manufacturer, "Microsoft", StringComparison.OrdinalIgnoreCase)) return true;
        var inf = Path.GetFileName(infPath ?? "");
        return inf.StartsWith("ntprint", StringComparison.OrdinalIgnoreCase) || inf.StartsWith("prnms", StringComparison.OrdinalIgnoreCase);
    }

    private static int? ToInt(object? o) => o is null ? null : int.TryParse(o.ToString(), out var v) ? v : null;
    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
