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
    /// <summary>Pastilles de couleur et niveaux des toners (colonne « Toner »).</summary>
    public List<SupplyVM> Colorants { get; } = SupplyVM.Colorants(printer.Supplies);
    public string SupplyWarning => SupplyVM.LowWarning(Printer.Supplies);
    public string SuppliesAutomationName => string.Join(", ", Colorants.Select(s => s.Label));
    public IReadOnlyList<SupplyVM> AllSupplies => Printer.Supplies.Select(s => new SupplyVM(s)).ToList();
    public string Installed => Printer.InstalledAs ?? "";
    public string InstalledText => Printer.InstalledAs is { } n ? Loc.F("Oui (« {0} »)", n) : Loc.T("Non");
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

/// <summary>Niveau d'un consommable, en mots simples (« Noir 64 % ») avec la couleur de la cartouche.</summary>
public sealed class SupplyVM(SupplyLevel supply)
{
    public SupplyLevel Supply { get; } = supply;
    public int? Percent => Supply.Percent;
    public int Value => Supply.Percent ?? 0;
    public bool IsLow => Supply.Percent is <= 15 && !Supply.IsReceptacle;
    public string Name => FriendlyName(Supply);
    public string PercentText => Supply.Percent is { } p ? $"{p} %" : "?";
    public string Label => $"{Name} {PercentText}";
    /// <summary>Couleur de la pastille : noir (« text » : couleur du texte, visible en thème sombre), cyan, magenta, jaune ; sinon accent (null).</summary>
    public string? Swatch => ColorKey(Supply.Description);

    public static string? ColorKey(string description)
    {
        foreach (var (word, color) in new[] { ("Black", "text"), ("Noir", "text"), ("Cyan", "#00A3E0"), ("Magenta", "#D6007E"), ("Yellow", "#F2C200"), ("Jaune", "#F2C200") })
            if (description.Contains(word, StringComparison.OrdinalIgnoreCase)) return color;
        return null;
    }

    public static string FriendlyName(SupplyLevel s)
    {
        var d = s.Description;
        foreach (var (word, name) in new[] { ("Black", "Noir"), ("Noir", "Noir"), ("Cyan", "Cyan"), ("Magenta", "Magenta"), ("Yellow", "Jaune"), ("Jaune", "Jaune") })
            if (d.Contains(word, StringComparison.OrdinalIgnoreCase) && s.Kind is SupplyKind.Toner or SupplyKind.Ink or SupplyKind.Other) return Loc.T(name);
        return s.Kind switch
        {
            SupplyKind.Drum => Loc.T("Tambour"),
            SupplyKind.WasteToner or SupplyKind.WasteInk => Loc.T("Bac de récupération"),
            SupplyKind.Fuser => Loc.T("Unité de fusion"),
            _ => d.Length > 22 ? d[..22] + "…" : d,
        };
    }

    /// <summary>Toners et encres seulement (pas le tambour ni le bac de récupération), dans l'ordre noir, cyan, magenta, jaune.</summary>
    public static List<SupplyVM> Colorants(IEnumerable<SupplyLevel> supplies) => supplies
        .Where(s => !s.IsReceptacle && s.Kind is SupplyKind.Toner or SupplyKind.Ink)
        .Select(s => new SupplyVM(s))
        .OrderBy(s => s.Swatch switch { "text" => 0, "#00A3E0" => 1, "#D6007E" => 2, "#F2C200" => 3, _ => 4 })
        .ToList();

    /// <summary>« Toner Jaune presque vide (8 %) » : le consommable le plus bas, s'il est à 15 % ou moins.</summary>
    public static string LowWarning(IEnumerable<SupplyLevel> supplies)
    {
        var low = supplies.Where(s => !s.IsReceptacle && s.Percent is <= 15).OrderBy(s => s.Percent).FirstOrDefault();
        if (low is null) return "";
        return low.Percent == 0
            ? Loc.F("{0} : vide, à remplacer", FriendlyName(low))
            : Loc.F("{0} presque vide ({1} %)", FriendlyName(low), low.Percent);
    }
}

/// <summary>Imprimante installée sur ce poste : carte « Mes imprimantes » de l'accueil et ligne de la liste détaillée.</summary>
public sealed class QueueRow(QueueInfo queue, NetworkPrinter? seen = null, DateTime? seenAt = null)
{
    public QueueInfo Queue { get; } = queue;
    public string Name => Queue.Name;
    public string Default => Queue.Printer.IsDefault ? "★" : "";
    public bool IsDefault => Queue.Printer.IsDefault;
    public bool CanSetDefault => !IsDefault;
    public string Kind => Loc.T(Queue.Kind);
    public string Target => Queue.Printer.PortKind is InstalledPortKind.TcpIp or InstalledPortKind.Ipp ? Queue.Target : Queue.Printer.PortName;
    public string Driver => Queue.Printer.DriverName;
    public string State => Loc.T(Queue.State);
    public string Jobs => Queue.Jobs == 0 ? "" : Queue.Jobs.ToString(CultureInfo.CurrentCulture);
    public string Shared => Queue.Printer.Shared ? Loc.T("oui") : "";
    public string Location => Queue.Printer.Location ?? "";
    /// <summary>Imprimante réseau ou partagée : SpokaPrint peut la retirer (jamais PDF, XPS, OneNote, Fax, USB).</summary>
    public bool IsManaged => Queue.Printer.IsNetwork || Queue.Printer.IsConnection;

    /// <summary>Imprimante logicielle de Windows ou d'une application (PDF, XPS, OneNote, Fax…).</summary>
    public bool IsVirtual => IsVirtualPrinter(Queue.Printer);

    public static bool IsVirtualPrinter(InstalledPrinter p)
    {
        if (p.PortKind != InstalledPortKind.Local) return false;
        var port = p.PortName.Trim();
        return port.Equals("PORTPROMPT:", StringComparison.OrdinalIgnoreCase) || port.Equals("nul:", StringComparison.OrdinalIgnoreCase) ||
               port.Equals("SHRFAX:", StringComparison.OrdinalIgnoreCase) || port.Equals("FILE:", StringComparison.OrdinalIgnoreCase) ||
               port.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) || port.StartsWith("XPS", StringComparison.OrdinalIgnoreCase) ||
               p.DriverName.StartsWith("Microsoft Print To PDF", StringComparison.OrdinalIgnoreCase) ||
               p.DriverName.StartsWith("Microsoft XPS", StringComparison.OrdinalIgnoreCase) ||
               p.DriverName.Contains("OneNote", StringComparison.OrdinalIgnoreCase) ||
               p.DriverName.Contains("Fax", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>État en mots simples : « Prête », « Hors ligne », « Bourrage papier · 2 documents en attente ».</summary>
    public string StatusText
    {
        get
        {
            var state = Queue.State.Length == 0 ? Loc.T("prête") : Loc.T(Queue.State);
            state = state.Length > 0 ? char.ToUpper(state[0], CultureInfo.CurrentCulture) + state[1..] : state;
            return Queue.Jobs switch
            {
                0 => state,
                1 => state + " · " + Loc.T("1 document en attente"),
                var n => state + " · " + Loc.F("{0} documents en attente", n),
            };
        }
    }

    /// <summary>Problème signalé par Windows (hors ligne, bourrage…) : texte mis en évidence.</summary>
    public bool HasProblem => Queue.State.Length > 0 && Queue.State is not ("prête" or "impression" or "préchauffage");

    /// <summary>Comment l'imprimante est reliée, en mots simples (« Imprimante réseau · 192.0.2.21 »).</summary>
    public string ConnectionText => Queue.Printer.PortKind switch
    {
        InstalledPortKind.TcpIp or InstalledPortKind.Ipp => Loc.F("Imprimante réseau · {0}", Queue.Printer.Host ?? Queue.Target),
        InstalledPortKind.Wsd => Loc.T("Imprimante réseau (détectée par Windows)"),
        InstalledPortKind.Connection => Loc.F("Partagée par un serveur d'impression · {0}", Queue.Name),
        _ when IsVirtual => Loc.T("Imprimante virtuelle (fichier ou application)"),
        _ => Loc.F("Branchée sur ce poste ({0})", Queue.Printer.PortName),
    };

    /// <summary>Niveaux de toner relevés lors de la dernière recherche sur le réseau (vide si inconnus).</summary>
    public List<SupplyVM> Supplies { get; } = seen is null ? new() : SupplyVM.Colorants(seen.Supplies);
    public bool HasSupplies => Supplies.Count > 0;
    public string SupplyWarning => seen is null ? "" : SupplyVM.LowWarning(seen.Supplies);
    public string SuppliesDate => seenAt is { } d ? Loc.F("Niveaux relevés le {0:g}", d) : "";
    public string Model => seen?.DisplayName ?? "";

    /// <summary>Noms des boutons de la carte pour le lecteur d'écran (avec le nom de l'imprimante).</summary>
    public string TestPageName => Loc.F("Imprimer une page de test sur « {0} »", Name);
    public string SetDefaultName => Loc.F("Faire de « {0} » l'imprimante par défaut", Name);
    public string RemoveName => Loc.F("Retirer « {0} » de ce poste", Name);

    /// <summary>Nom lu par le lecteur d'écran pour la carte entière.</summary>
    public string AutomationName => string.Join(", ", new[]
    {
        Name, IsDefault ? Loc.T("imprimante par défaut") : "", StatusText, ConnectionText,
        string.Join(", ", Supplies.Select(s => s.Label)), SupplyWarning,
    }.Where(s => s.Length > 0));
}

/// <summary>Imprimante trouvée par l'assistant « Ajouter une imprimante » (carte cliquable).</summary>
public sealed class FoundPrinterVM(NetworkPrinter printer)
{
    public NetworkPrinter Printer { get; } = printer;
    public string Title => Printer.DisplayName;
    public string Location => Printer.Location ?? "";
    public bool HasLocation => Location.Length > 0;
    public string AddressLine => Printer.HostName is { Length: > 0 } h && h != Printer.Address ? $"{Printer.Address} · {h}" : Printer.Address;
    public bool IsInstalled => Printer.InstalledAs is not null;
    public string InstalledLabel => Printer.InstalledAs is { } n ? Loc.F("Déjà installée (« {0} »)", n) : "";
    public string AutomationName => string.Join(", ", new[] { Title, Location, AddressLine, InstalledLabel }.Where(s => s.Length > 0));
}

/// <summary>Étape de l'assistant (indicateur de progression : à venir, en cours, terminée).</summary>
public sealed class WizardStepVM(int number, string title) : ObservableObject
{
    public int Number { get; } = number;
    public string Title { get; } = title;
    private int _state;
    /// <summary>0 : à venir · 1 : en cours · 2 : terminée.</summary>
    public int State { get => _state; set { if (Set(ref _state, value)) { OnPropertyChanged(nameof(IsActive)); OnPropertyChanged(nameof(IsDone)); OnPropertyChanged(nameof(Badge)); OnPropertyChanged(nameof(AutomationName)); } } }
    public bool IsActive => State == 1;
    public bool IsDone => State == 2;
    public string Badge => IsDone ? "✓" : Number.ToString(CultureInfo.CurrentCulture);
    public string AutomationName => Loc.F("Étape {0} : {1}", Number, Title) + (IsActive ? " (" + Loc.T("en cours") + ")" : IsDone ? " (" + Loc.T("terminée") + ")" : "");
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
