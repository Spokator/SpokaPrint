using System.Collections.ObjectModel;
using System.Globalization;
using SpokaPilote.Core.Printers;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Inventory;
using SpokaPrint.Engine.Profiles;

namespace SpokaPrint.App.ViewModels;

/// <summary>Imprimante découverte (ligne de la grille et fiche détaillée).</summary>
public sealed class DiscoveredRow(NetworkPrinter printer)
{
    public NetworkPrinter Printer { get; } = printer;
    public string Address => Printer.Address;
    public string Model => Printer.DisplayName;
    public string Manufacturer => Printer.Manufacturer ?? "";
    public string HostName => Printer.HostName is { } h && h != Printer.Address ? h : "";
    public string Serial => Printer.SerialNumber ?? "";
    public string Mac => Printer.MacAddress ?? "";
    public string Location => Printer.Location ?? "";
    public string Protocols => Printer.Protocols;
    public string Pages => Printer.PageCount is { } p ? p.ToString("N0", CultureInfo.CurrentCulture) : "";
    public long? PageCount => Printer.PageCount;
    /// <summary>Niveaux compacts : « K 64 · C 41 · M 37 · Y 8 % » (lettres CMJN internationales).</summary>
    public string Supplies
    {
        get
        {
            var parts = Printer.Supplies.Where(s => !s.IsReceptacle && s.Kind is SupplyKind.Toner or SupplyKind.Ink or SupplyKind.Other)
                .Select(s => s.Percent is { } v ? $"{ShortName(s)} {v}" : $"{ShortName(s)} ?").ToList();
            return parts.Count == 0 ? "" : string.Join(" · ", parts) + " %";
        }
    }
    public int? Lowest => Printer.LowestSupplyPercent;
    public string Installed => Printer.InstalledAs ?? "";
    public string IdentifiedBy => string.Join(" + ", Printer.IdentifiedBy);
    public string State => Printer.State is null ? "" : Loc.T(Printer.State);
    public string Alerts => string.Join(", ", Printer.Alerts.Select(Loc.T));
    public bool HasAlerts => Printer.Alerts.Count > 0;
    public IReadOnlyList<SupplyLevel> SupplyList => Printer.Supplies;
    public string Title => $"{Printer.DisplayName} — {Printer.Address}";

    private static string ShortName(SupplyLevel s)
    {
        var d = s.Description;
        foreach (var (word, letter) in new[] { ("Black", "K"), ("Noir", "K"), ("Cyan", "C"), ("Magenta", "M"), ("Yellow", "Y"), ("Jaune", "Y") })
            if (d.Contains(word, StringComparison.OrdinalIgnoreCase)) return letter;
        return d.Length > 12 ? d[..12] + "…" : d;
    }

    public bool Matches(string filter) =>
        filter.Length == 0 || new[] { Address, Model, Serial, Mac, Location, HostName, Installed }.Any(v => v.Contains(filter, StringComparison.OrdinalIgnoreCase));
}

public sealed class QueueRow(QueueInfo queue)
{
    public QueueInfo Queue { get; } = queue;
    public string Name => Queue.Name;
    public string Default => Queue.Printer.IsDefault ? "★" : "";
    public bool IsDefault => Queue.Printer.IsDefault;
    public string Kind => Loc.T(Queue.Kind);
    public string Target => Queue.Printer.PortKind is InstalledPortKind.TcpIp or InstalledPortKind.Ipp ? Queue.Target : Queue.Printer.PortName;
    public string Driver => Queue.Printer.DriverName;
    public string State => Loc.T(Queue.State);
    public string Jobs => Queue.Jobs == 0 ? "" : Queue.Jobs.ToString(CultureInfo.CurrentCulture);
    public string Shared => Queue.Printer.Shared ? Loc.T("oui") : "";
    public string Location => Queue.Printer.Location ?? "";
    public bool IsManaged => Queue.Printer.IsNetwork || Queue.Printer.IsConnection;
}

public sealed class DriverRow(DriverInfo driver)
{
    public DriverInfo Driver { get; } = driver;
    public string Name => Driver.Name;
    public string Environment => Driver.Environment;
    public string Version => Driver.Version;
    public string Manufacturer => Driver.Manufacturer ?? "";
    public string UsedBy => Driver.IsUnused ? Loc.T("inutilisé") : string.Join(", ", Driver.UsedBy);
    public string Origin => Driver.IsInbox ? "Windows" : Loc.T("tiers");
    public bool IsOrphan => Driver.IsUnused && !Driver.IsInbox;
}

public sealed class PortRow(PortInfo port)
{
    public PortInfo Port { get; } = port;
    public string Name => Port.Name;
    public string Target => Port.Target;
    public string UsedBy => Port.IsUnused ? Loc.T("inutilisé") : string.Join(", ", Port.UsedBy);
    public bool IsOrphan => Port.IsUnused;
}

/// <summary>Résultat d'un déploiement ou d'une simulation, par imprimante.</summary>
public sealed class DeployRow(PrinterDeployItem item)
{
    public string Name => item.Name;
    public string Status => Loc.T(item.StatusLabel);
    public string Symbol => item.Status switch
    {
        PrinterDeployStatus.Created or PrinterDeployStatus.Updated => "✓",
        PrinterDeployStatus.UpToDate => "=",
        PrinterDeployStatus.Removed => "−",
        PrinterDeployStatus.Skipped => "·",
        _ => "✗",
    };
    public bool Failed => item.Status == PrinterDeployStatus.Failed;
    public string Detail => string.Join(" — ", new[] { item.Message }.Concat(item.Status == PrinterDeployStatus.UpToDate ? Array.Empty<string>() : item.Changes).Where(s => s.Length > 0));
}

// ---------------------------------------------------------------------- édition des profils

/// <summary>Conditions d'application éditables (texte : valeurs séparées par des virgules ; OU séparées par « ; »).</summary>
public abstract class ConditionHolder : ObservableObject
{
    private string _subnets = "", _computers = "", _excluded = "", _sites = "", _ous = "";
    public string Subnets { get => _subnets; set { if (Set(ref _subnets, value)) Changed(); } }
    public string ComputerNames { get => _computers; set { if (Set(ref _computers, value)) Changed(); } }
    public string ExcludeComputerNames { get => _excluded; set { if (Set(ref _excluded, value)) Changed(); } }
    public string AdSites { get => _sites; set { if (Set(ref _sites, value)) Changed(); } }
    public string OrganizationalUnits { get => _ous; set { if (Set(ref _ous, value)) Changed(); } }

    public string ConditionSummary => ProfileBuilder.Describe(ToCondition(), Loc.T);
    public bool HasCondition => ToCondition() is not null;

    protected virtual void Changed()
    {
        OnPropertyChanged(nameof(ConditionSummary));
        OnPropertyChanged(nameof(HasCondition));
    }

    public PrinterProfileCondition? ToCondition()
    {
        var c = new PrinterProfileCondition
        {
            Subnets = ProfileBuilder.ParseList(Subnets),
            ComputerNames = ProfileBuilder.ParseList(ComputerNames),
            ExcludeComputerNames = ProfileBuilder.ParseList(ExcludeComputerNames),
            AdSites = ProfileBuilder.ParseList(AdSites),
            OrganizationalUnits = ProfileBuilder.ParseList(OrganizationalUnits, commaSeparates: false),
        };
        return c.Subnets is null && c.ComputerNames is null && c.ExcludeComputerNames is null && c.AdSites is null && c.OrganizationalUnits is null ? null : c;
    }

    protected void LoadCondition(PrinterProfileCondition? c)
    {
        _subnets = string.Join(", ", c?.Subnets ?? new());
        _computers = string.Join(", ", c?.ComputerNames ?? new());
        _excluded = string.Join(", ", c?.ExcludeComputerNames ?? new());
        _sites = string.Join(", ", c?.AdSites ?? new());
        _ous = string.Join("; ", c?.OrganizationalUnits ?? new());
    }
}

public sealed class ProfileEntryVM : ConditionHolder
{
    public static readonly string[] ConnectionChoices = { "Automatique", "TCP/IP RAW (9100)", "TCP/IP LPR", "IPP (pilote Windows)" };
    public static readonly string[] SharedChoices = { "Inchangé", "Partagée", "Non partagée" };

    private string _name = "", _address = "", _connection = "", _model = "", _driver = "", _location = "", _comment = "", _port = "", _queue = "", _ippUrl = "";
    private int _protocol, _shared;
    private bool _setDefault;

    public Action? OnChanged { get; set; }

    public string Name { get => _name; set { if (Set(ref _name, value)) Changed(); } }
    public string Address { get => _address; set { if (Set(ref _address, value)) Changed(); } }
    /// <summary>Connexion partagée \\serveur\file (à la place d'une adresse).</summary>
    public string SharedConnection { get => _connection; set { if (Set(ref _connection, value)) Changed(); } }
    public string Model { get => _model; set { if (Set(ref _model, value)) Changed(); } }
    public string DriverName { get => _driver; set { if (Set(ref _driver, value)) Changed(); } }
    public string Location { get => _location; set { if (Set(ref _location, value)) Changed(); } }
    public string Comment { get => _comment; set { if (Set(ref _comment, value)) Changed(); } }
    public int Protocol { get => _protocol; set { if (Set(ref _protocol, value)) Changed(); } }
    public string PortNumber { get => _port; set { if (Set(ref _port, value)) Changed(); } }
    public string LprQueue { get => _queue; set { if (Set(ref _queue, value)) Changed(); } }
    public string IppUrl { get => _ippUrl; set { if (Set(ref _ippUrl, value)) Changed(); } }
    public int Shared { get => _shared; set { if (Set(ref _shared, value)) Changed(); } }
    public bool SetDefault { get => _setDefault; set { if (Set(ref _setDefault, value)) Changed(); } }

    public string DisplayName => SharedConnection.Trim().Length > 0 ? SharedConnection.Trim() : Name.Trim().Length > 0 ? Name.Trim() : Loc.T("(sans nom)");
    public string Target => SharedConnection.Trim().Length > 0 ? Loc.T("connexion partagée") : Address.Trim() + Protocol switch { 2 => " (LPR)", 3 => " (IPP)", _ => "" };
    public string DefaultMark => SetDefault ? "★" : "";

    protected override void Changed()
    {
        base.Changed();
        OnPropertyChanged(nameof(DisplayName));
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(DefaultMark));
        OnChanged?.Invoke();
    }

    public static ProfileEntryVM From(PrinterProfileEntry e)
    {
        var vm = new ProfileEntryVM
        {
            _name = e.Name ?? "", _address = e.Address ?? "", _connection = e.Connection ?? "", _model = e.Model ?? "", _driver = e.DriverName ?? "",
            _location = e.Location ?? "", _comment = e.Comment ?? "", _port = e.PortNumber?.ToString(CultureInfo.InvariantCulture) ?? "",
            _queue = e.LprQueue ?? "", _ippUrl = e.IppUrl ?? "", _setDefault = e.SetDefault,
            _shared = e.Shared switch { true => 1, false => 2, _ => 0 },
            _protocol = e.IppOnly || string.Equals(e.Protocol, "ipp", StringComparison.OrdinalIgnoreCase) ? 3
                : string.Equals(e.Protocol, "lpr", StringComparison.OrdinalIgnoreCase) ? 2
                : string.Equals(e.Protocol, "raw", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
        };
        vm.LoadCondition(e.When);
        return vm;
    }

    public PrinterProfileEntry ToEntry()
    {
        static string? N(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var connection = N(SharedConnection);
        return new PrinterProfileEntry
        {
            Name = connection is null ? N(Name) : null,
            Address = connection is null ? N(Address) : null,
            Connection = connection,
            Model = N(Model),
            DriverName = connection is null ? N(DriverName) : null,
            Location = N(Location),
            Comment = N(Comment),
            SetDefault = SetDefault,
            Shared = connection is not null ? null : Shared switch { 1 => true, 2 => false, _ => null },
            IppOnly = connection is null && Protocol == 3,
            Protocol = connection is not null ? null : Protocol switch { 1 => "raw", 2 => "lpr", _ => null },
            PortNumber = Protocol == 1 && int.TryParse(PortNumber, out var p) && p != 9100 ? p : null,
            LprQueue = Protocol == 2 ? N(LprQueue) : null,
            IppUrl = Protocol == 3 ? N(IppUrl) : null,
            When = ToCondition(),
        };
    }
}

public sealed class ProfileGroupVM : ConditionHolder
{
    private string _name = "";
    public bool IsCommon { get; init; }
    public Action? OnChanged { get; set; }
    public string Name { get => _name; set { if (Set(ref _name, value)) { OnPropertyChanged(nameof(DisplayName)); OnChanged?.Invoke(); } } }
    public string DisplayName => IsCommon ? Loc.T("Imprimantes communes") : Name.Trim().Length > 0 ? Name.Trim() : Loc.T("(groupe sans nom)");
    public ObservableCollection<ProfileEntryVM> Entries { get; } = new();
    public string CountLabel => Loc.F("{0} imprimante(s)", Entries.Count);

    public ProfileGroupVM() => Entries.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(CountLabel)); OnChanged?.Invoke(); };

    protected override void Changed()
    {
        base.Changed();
        OnChanged?.Invoke();
    }

    public static ProfileGroupVM From(PrinterProfileGroup g)
    {
        var vm = new ProfileGroupVM { _name = g.Name ?? "" };
        vm.LoadCondition(g.When);
        foreach (var e in g.Printers ?? new()) vm.Entries.Add(ProfileEntryVM.From(e));
        return vm;
    }
}
