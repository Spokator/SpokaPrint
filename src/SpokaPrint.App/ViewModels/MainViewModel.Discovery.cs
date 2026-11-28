using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using Microsoft.Win32;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Export;

namespace SpokaPrint.App.ViewModels;

/// <summary>
/// Page « Imprimantes du réseau » (inventaire pour le service informatique) : recherche en lecture seule, niveaux de
/// toner et compteurs, filtres, export, installation sur ce poste ou ajout à un profil de déploiement.
/// </summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<DiscoveredRow> Discovered { get; } = new();
    public ICollectionView DiscoveredView { get; private set; } = null!;
    public ObservableCollection<string> Manufacturers { get; } = new();

    private void InitializeDiscovery()
    {
        DiscoveredView = CollectionViewSource.GetDefaultView(Discovered);
        DiscoveredView.Filter = o => o is DiscoveredRow r && r.Matches(DiscoveryFilter.Trim()) &&
                                     (SelectedManufacturer <= 0 || r.Manufacturer == Manufacturers[SelectedManufacturer]) &&
                                     (!OnlyNotInstalled || r.Installed.Length == 0) &&
                                     (!OnlyLowSupplies || r.Lowest is <= 15 || r.HasAlerts);
        Manufacturers.Add(Loc.T("Toutes marques"));
        if (IsDemo) LocalNetworksLabel = "192.0.2.0/24 (Ethernet)";
        else
        {
            try { LocalNetworksLabel = string.Join(", ", DiscoveryTargets.LocalSubnets().Ranges); }
            catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException) { LocalNetworksLabel = ""; }
        }
        DiscoverCommand = new RelayCommand(DiscoverAsync, () => !IsBusy);
        ExportDiscoveryCommand = new RelayCommand(ExportDiscovery, () => !IsBusy && Discovered.Count > 0);
        InstallDiscoveredCommand = new RelayCommand(InstallSelectedDiscovered, () => !IsBusy && SelectedDiscovered is not null);
        AddDiscoveredToProfileCommand = new RelayCommand(AddDiscoveredToProfile, () => !IsBusy && Discovered.Count > 0);
        if (IsDemo) LoadDemoDiscovery();
    }

    private string _ranges = "";
    /// <summary>Plages saisies (vide : réseaux locaux).</summary>
    public string Ranges { get => _ranges; set => Set(ref _ranges, value); }
    public string LocalNetworksLabel { get; private set; } = "";
    public string RangesWatermark => LocalNetworksLabel.Length > 0
        ? Loc.F("Laissez vide pour le réseau de ce poste ({0}). Autre site : 10.2.0.0/24, 10.2.0.10-80, imp-lyon.corp.local", LocalNetworksLabel)
        : Loc.T("Plages à parcourir. Exemples : 10.2.0.0/24, 10.2.0.10-80, imp-lyon.corp.local");

    public bool ReadStatus { get => PrintSettings.ReadStatusDuringDiscovery; set { PrintSettings.ReadStatusDuringDiscovery = value; OnPropertyChanged(); } }

    private string _discoveryFilter = "";
    public string DiscoveryFilter { get => _discoveryFilter; set { if (Set(ref _discoveryFilter, value)) RefreshDiscoveryView(); } }
    private int _selectedManufacturer;
    public int SelectedManufacturer { get => _selectedManufacturer; set { if (Set(ref _selectedManufacturer, value)) RefreshDiscoveryView(); } }
    private bool _onlyNotInstalled;
    public bool OnlyNotInstalled { get => _onlyNotInstalled; set { if (Set(ref _onlyNotInstalled, value)) RefreshDiscoveryView(); } }
    private bool _onlyLowSupplies;
    public bool OnlyLowSupplies { get => _onlyLowSupplies; set { if (Set(ref _onlyLowSupplies, value)) RefreshDiscoveryView(); } }

    private DiscoveredRow? _selectedDiscovered;
    public DiscoveredRow? SelectedDiscovered { get => _selectedDiscovered; set { Set(ref _selectedDiscovered, value); OnPropertyChanged(nameof(HasSelectedDiscovered)); } }
    public bool HasSelectedDiscovered => SelectedDiscovered is not null;
    /// <summary>Lignes sélectionnées dans la grille (sélection multiple, mise à jour par la vue).</summary>
    public List<DiscoveredRow> SelectedDiscoveredRows { get; set; } = new();

    private string _discoverySummary = "";
    public string DiscoverySummary { get => _discoverySummary; private set => Set(ref _discoverySummary, value); }

    public RelayCommand DiscoverCommand { get; private set; } = null!;
    public RelayCommand ExportDiscoveryCommand { get; private set; } = null!;
    public RelayCommand InstallDiscoveredCommand { get; private set; } = null!;
    public RelayCommand AddDiscoveredToProfileCommand { get; private set; } = null!;

    private void RefreshDiscoveryView()
    {
        DiscoveredView.Refresh();
        var shown = DiscoveredView.Cast<object>().Count();
        DiscoverySummary = Discovered.Count == 0 ? "" : shown == Discovered.Count
            ? Loc.F("{0} imprimante(s)", Discovered.Count)
            : Loc.F("{0} imprimante(s) affichée(s) sur {1}", shown, Discovered.Count);
    }

    private async Task DiscoverAsync()
    {
        ScanPlan plan;
        try
        {
            plan = Ranges.Trim().Length == 0 ? DiscoveryTargets.LocalSubnets() : DiscoveryTargets.Parse(DiscoveryTargets.SplitSpecs(Ranges));
        }
        catch (FormatException ex)
        {
            Status = Loc.T("Plages invalides : ") + ex.Message.Replace(Environment.NewLine, " · ");
            return;
        }
        if (plan.Count == 0) { Status = Loc.T("Aucune adresse à balayer : indiquez une plage."); return; }
        if (Ranges.Trim().Length > 0) { PrintSettings.RememberRange(Ranges.Trim()); PrintSettings.Save(); }

        await RunBusyAsync(Loc.F("Recherche des imprimantes sur {0} adresse(s)...", plan.Count), async ct =>
        {
            var result = await NetworkScanner.ScanAsync(plan, PrintSettings, StatusProgress(), ct);
            result.SaveAsLast();
            ShowDiscovery(result);
            Status = result.Printers.Count == 0
                ? Loc.T("Aucune imprimante trouvée. Si elles sont sur un autre réseau, indiquez ses plages d'adresses.")
                : Loc.F("{0} imprimante(s) trouvée(s) en {1:0} s.", result.Printers.Count, result.Duration.TotalSeconds);
        });
    }

    private void ShowDiscovery(DiscoveryResult result)
    {
        LastDiscovery = result;
        Discovered.Clear();
        foreach (var p in result.Printers) Discovered.Add(new DiscoveredRow(p));
        var selected = SelectedManufacturer > 0 && SelectedManufacturer < Manufacturers.Count ? Manufacturers[SelectedManufacturer] : null;
        while (Manufacturers.Count > 1) Manufacturers.RemoveAt(1);
        foreach (var m in Discovered.Select(d => d.Manufacturer).Where(m => m.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order())
            Manufacturers.Add(m);
        _selectedManufacturer = selected is null ? 0 : Math.Max(0, Manufacturers.IndexOf(selected));
        OnPropertyChanged(nameof(SelectedManufacturer));
        SelectedDiscovered = Discovered.FirstOrDefault();
        RefreshDiscoveryView();
        // Niveaux de toner des cartes « Mes imprimantes ».
        if (LocalInventory is not null) ShowInventory(LocalInventory);
    }

    /// <summary>Export des imprimantes affichées : CSV (tableur) ou JSON (profil, outils), selon le type choisi.</summary>
    private Task ExportDiscovery()
    {
        var rows = DiscoveredView.Cast<DiscoveredRow>().Select(r => r.Printer).ToList();
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Exporter les imprimantes découvertes"),
            FileName = $"imprimantes-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            Filter = Loc.T("Fichier CSV (*.csv)|*.csv") + "|" + Loc.T("Fichier JSON (*.json)|*.json"),
        };
        if (dialog.ShowDialog() != true) return Task.CompletedTask;
        var csv = !dialog.FileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        if (csv) DiscoveryExport.WriteCsv(dialog.FileName, rows, PrintSettings.Delimiter);
        else DiscoveryExport.WriteJson(dialog.FileName, new DiscoveryResult
        {
            StartedAt = LastDiscovery?.StartedAt ?? DateTime.Now, Duration = LastDiscovery?.Duration ?? TimeSpan.Zero,
            Ranges = LastDiscovery?.Ranges ?? new(), AddressesScanned = LastDiscovery?.AddressesScanned ?? 0, Printers = rows,
        });
        Status = Loc.F("{0} imprimante(s) exportée(s) : {1}", rows.Count, dialog.FileName);
        return Task.CompletedTask;
    }

    /// <summary>Ouvre l'assistant « Ajouter une imprimante » directement à l'étape « Vérifier » pour l'imprimante sélectionnée.</summary>
    private Task InstallSelectedDiscovered()
    {
        if (SelectedDiscovered is not { } row) return Task.CompletedTask;
        _wizardOpening = true;
        try { SelectedPage = AddPage; }
        finally { _wizardOpening = false; }
        // « Retour » ramène à la liste des imprimantes déjà trouvées, sans nouvelle recherche.
        LoadFound(Discovered.Select(d => d.Printer));
        SearchDone = true;
        return PrepareAsync(row.Printer.ToDiscovered());
    }

    private Task AddDiscoveredToProfile()
    {
        var rows = SelectedDiscoveredRows.Count > 0 ? SelectedDiscoveredRows : DiscoveredView.Cast<DiscoveredRow>().ToList();
        var (added, skipped) = AddToProfile(rows.Select(r => r.Printer));
        ShowSection(DeployPage, "DeployPrepare");
        Status = Loc.F("{0} imprimante(s) ajoutée(s) au profil ({1} déjà présente(s)).", added, skipped);
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ démonstration (--demo)

    /// <summary>Imprimantes fictives (adresses de documentation 192.0.2.0/24) pour les captures et la formation.</summary>
    private void LoadDemoDiscovery()
    {
        static NetworkPrinter P(string ip, string vendor, string model, string serial, string mac, string location, long pages, string? installed, params (string D, SupplyKind K, int? P)[] supplies) => new()
        {
            Address = ip, Manufacturer = vendor, Model = model, SerialNumber = serial, MacAddress = mac, Location = location, PageCount = pages,
            HostName = $"imp-{ip.Split('.')[3]}.demo.example", OpenPorts = new() { 9100, 631 }, IdentifiedBy = new() { "SNMP", "IPP" },
            IppUrl = $"http://{ip}:631/ipp/print", InstalledAs = installed, State = "prête",
            Supplies = supplies.Select(s => new SupplyLevel { Description = s.D, Kind = s.K, Percent = s.P, IsReceptacle = s.K == SupplyKind.WasteToner }).ToList(),
        };
        var result = new DiscoveryResult
        {
            StartedAt = DateTime.Now.AddMinutes(-3), Duration = TimeSpan.FromSeconds(14), Ranges = new() { "192.0.2.0/24" }, AddressesScanned = 254,
            Printers = new()
            {
                P("192.0.2.21", "KYOCERA", "TASKalfa 3253ci", "R4P0Z01234", "00:17:C8:2A:11:21", "Paris — RDC, accueil", 184_233, "Paris - Accueil",
                    ("Black Toner", SupplyKind.Toner, 64), ("Cyan Toner", SupplyKind.Toner, 41), ("Magenta Toner", SupplyKind.Toner, 37), ("Yellow Toner", SupplyKind.Toner, 8), ("Waste Toner Box", SupplyKind.WasteToner, 70)),
                P("192.0.2.22", "HP", "HP LaserJet Enterprise M507", "PHBQK01234", "3C:52:82:4D:20:22", "Paris — 1er étage, compta", 52_910, "Paris - Compta",
                    ("Black Cartridge HP 89A", SupplyKind.Toner, 22)),
                P("192.0.2.30", "Xerox", "Xerox VersaLink C405", "3390012345", "9C:93:4E:61:0A:30", "Paris — 2e étage", 98_402, null,
                    ("Black Toner", SupplyKind.Toner, 78), ("Cyan Toner", SupplyKind.Toner, 55), ("Magenta Toner", SupplyKind.Toner, 60), ("Yellow Toner", SupplyKind.Toner, 52), ("Drum", SupplyKind.Drum, 31)),
                P("192.0.2.41", "Brother", "Brother HL-L8360CDW", "E78123A9N1", "30:05:5C:7B:3E:41", "Paris — direction", 12_004, null,
                    ("Black Toner", SupplyKind.Toner, 90), ("Cyan Toner", SupplyKind.Toner, 88), ("Magenta Toner", SupplyKind.Toner, 86), ("Yellow Toner", SupplyKind.Toner, 91)),
                P("192.0.2.55", "Ricoh", "RICOH IM C3000", "3101R12345", "00:26:73:5F:88:55", "Paris — salle de réunion", 301_557, null,
                    ("Black Toner", SupplyKind.Toner, 15), ("Cyan Toner", SupplyKind.Toner, 70), ("Magenta Toner", SupplyKind.Toner, 69), ("Yellow Toner", SupplyKind.Toner, 72)),
                P("192.0.2.60", "Canon", "Canon iR-ADV C5535", "QKH01234", "F4:81:39:CC:12:60", "Paris — atelier", 412_998, null,
                    ("Black Toner", SupplyKind.Toner, 47), ("Cyan Toner", SupplyKind.Toner, 33), ("Magenta Toner", SupplyKind.Toner, 5), ("Yellow Toner", SupplyKind.Toner, 49)),
            },
        };
        result.Printers[1].Alerts.Add("toner bas");
        ShowDiscovery(result);
        Status = Loc.T("Mode démonstration : données fictives (adresses de documentation 192.0.2.0/24).");
    }
}
