using System.Collections.ObjectModel;
using Microsoft.Win32;
using SpokaPilote.Core.Printers;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine.Export;
using SpokaPrint.Engine.Install;
using SpokaPrint.Engine.Inventory;

namespace SpokaPrint.App.ViewModels;

/// <summary>Page « Imprimantes de ce poste » : files d'impression, ajout d'une imprimante, pilotes et ports.</summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<QueueRow> Queues { get; } = new();
    public ObservableCollection<DriverRow> Drivers { get; } = new();
    public ObservableCollection<PortRow> Ports { get; } = new();
    public LocalInventorySnapshot? LocalInventory { get; private set; }

    private void InitializeLocalPrinters()
    {
        RefreshLocalCommand = new RelayCommand(RefreshLocalAsync, () => !IsBusy);
        RemoveQueueCommand = new RelayCommand(RemoveQueueAsync, () => !IsBusy && SelectedQueue is { IsManaged: true });
        TestPageCommand = new RelayCommand(TestPageAsync, () => !IsBusy && SelectedQueue is not null);
        ExportLocalCsvCommand = new RelayCommand(() => ExportLocal(csv: true), () => LocalInventory is not null);
        ExportLocalJsonCommand = new RelayCommand(() => ExportLocal(csv: false), () => LocalInventory is not null);
        IdentifyCommand = new RelayCommand(IdentifyAsync, () => !IsBusy && AddTarget.Trim().Length > 0);
        VerifyDriverCommand = new RelayCommand(VerifyDriverAsync, () => !IsBusy && _plan?.Driver is not null);
        InstallPrinterCommand = new RelayCommand(InstallPrinterAsync, () => !IsBusy && _plan?.Printer is not null && SelectedDriverOption is not null && AddName.Trim().Length > 0);
        CleanupCommand = new RelayCommand(CleanupAsync, () => !IsBusy && CleanupPlan is { IsEmpty: false });
    }

    private int _localTab;
    public int LocalTab { get => _localTab; set => Set(ref _localTab, value); }

    private QueueRow? _selectedQueue;
    public QueueRow? SelectedQueue { get => _selectedQueue; set => Set(ref _selectedQueue, value); }

    public RelayCommand RefreshLocalCommand { get; private set; } = null!;
    public RelayCommand RemoveQueueCommand { get; private set; } = null!;
    public RelayCommand TestPageCommand { get; private set; } = null!;
    public RelayCommand ExportLocalCsvCommand { get; private set; } = null!;
    public RelayCommand ExportLocalJsonCommand { get; private set; } = null!;

    private string _localSummary = "";
    public string LocalSummary { get => _localSummary; private set => Set(ref _localSummary, value); }

    /// <summary>Relit les files, pilotes et ports (WMI, lecture seule).</summary>
    public async Task RefreshLocalAsync()
    {
        var snapshot = await Task.Run(SpokaPrint.Engine.Inventory.LocalInventory.Read);
        LocalInventory = snapshot;
        Queues.Clear();
        foreach (var q in snapshot.Queues) Queues.Add(new QueueRow(q));
        Drivers.Clear();
        foreach (var d in snapshot.Drivers.OrderByDescending(d => d.IsUnused && !d.IsInbox).ThenBy(d => d.IsInbox)) Drivers.Add(new DriverRow(d));
        Ports.Clear();
        foreach (var p in snapshot.Ports) Ports.Add(new PortRow(p));
        CleanupPlan = SpokaPrint.Engine.Inventory.CleanupPlan.From(snapshot);
        LocalSummary = Loc.F("{0} file(s) d'impression, {1} pilote(s), {2} port(s) TCP/IP — {3:T}", snapshot.Queues.Count, snapshot.Drivers.Count, snapshot.Ports.Count, snapshot.Date);
        OnPropertyChanged(nameof(LocalInventory));
        UpdateHomeTiles();
    }

    private async Task RemoveQueueAsync()
    {
        if (SelectedQueue is not { } q) return;
        if (!EnsureAdmin("Le retrait d'une imprimante")) return;
        var inventory = LocalInventory!.Raw;
        var port = q.Queue.Printer.PortKind == InstalledPortKind.TcpIp && inventory.IsPortUnused(q.Queue.Printer.PortName, q.Name)
            ? Loc.F("\n\nLe port « {0} » sera aussi retiré (aucune autre imprimante ne l'utilise). Le pilote reste installé.", q.Queue.Printer.PortName)
            : Loc.T("\n\nLe pilote reste installé.");
        if (!Confirm(Loc.F("Retirer l'imprimante « {0} » ({1}) ?", q.Name, q.Target) + port + (q.IsDefault ? Loc.T("\n\nC'est l'imprimante par défaut.") : ""), System.Windows.MessageBoxImage.Warning)) return;
        await RunBusyAsync(Loc.F("Retrait de « {0} »...", q.Name), async ct =>
        {
            var (_, message) = await PrinterProfileDeployer.RemoveAsync(q.Name, ct);
            Status = message;
            await RefreshLocalAsync();
        });
    }

    private async Task TestPageAsync()
    {
        if (SelectedQueue is not { } q) return;
        if (!Confirm(Loc.F("Imprimer une page de test sur « {0} » ?", q.Name))) return;
        await RunBusyAsync(Loc.T("Impression de la page de test..."), async ct =>
        {
            var (_, message) = await PrinterSetup.PrintTestPageAsync(q.Name, ct);
            Status = Loc.T(message);
        });
    }

    private Task ExportLocal(bool csv)
    {
        if (LocalInventory is null) return Task.CompletedTask;
        var dialog = new SaveFileDialog
        {
            Title = Loc.T("Exporter l'inventaire des imprimantes"),
            FileName = $"inventaire-{LocalInventory.ComputerName}-{DateTime.Now:yyyyMMdd}{(csv ? ".csv" : ".json")}",
            Filter = csv ? Loc.T("Fichier CSV (*.csv)|*.csv") : Loc.T("Fichier JSON (*.json)|*.json"),
        };
        if (dialog.ShowDialog() != true) return Task.CompletedTask;
        if (csv) InventoryExport.WriteCsv(dialog.FileName, LocalInventory, PrintSettings.Delimiter);
        else InventoryExport.WriteJson(dialog.FileName, LocalInventory);
        Status = Loc.F("Inventaire exporté : {0}", dialog.FileName);
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ ajout d'une imprimante

    private InstallPlan? _plan;
    private string _addTarget = "", _addName = "", _addLocation = "", _addResult = "", _identified = "";
    public string AddTarget { get => _addTarget; set { if (Set(ref _addTarget, value)) { _plan = null; HasPlan = false; } } }
    public string AddName { get => _addName; set => Set(ref _addName, value); }
    public string AddLocation { get => _addLocation; set => Set(ref _addLocation, value); }
    public string AddResult { get => _addResult; private set => Set(ref _addResult, value); }
    public string IdentifiedPrinter { get => _identified; private set => Set(ref _identified, value); }

    private bool _hasPlan;
    public bool HasPlan { get => _hasPlan; private set => Set(ref _hasPlan, value); }

    public string[] ConnectionModes { get; } = new[] { "Automatique (meilleur pilote vérifié)", "TCP/IP (pilote exact ou universel)", "IPP (pilote IPP de Windows)" }.Select(Loc.T).ToArray();
    private int _addMode;
    public int AddMode { get => _addMode; set { if (Set(ref _addMode, value)) ReselectDriver(); } }
    private bool _addDefault, _addShare, _addTestPage;
    public bool AddDefault { get => _addDefault; set => Set(ref _addDefault, value); }
    public bool AddShare { get => _addShare; set => Set(ref _addShare, value); }
    public bool AddTestPage { get => _addTestPage; set => Set(ref _addTestPage, value); }

    public ObservableCollection<PrinterDriverOption> DriverOptions { get; } = new();
    private PrinterDriverOption? _selectedDriverOption;
    public PrinterDriverOption? SelectedDriverOption { get => _selectedDriverOption; set { if (Set(ref _selectedDriverOption, value) && _plan is not null) _plan.Driver = value; } }

    public RelayCommand IdentifyCommand { get; private set; } = null!;
    public RelayCommand VerifyDriverCommand { get; private set; } = null!;
    public RelayCommand InstallPrinterCommand { get; private set; } = null!;

    private InstallRequest BuildRequest() => new()
    {
        Target = AddTarget.Trim(),
        Name = AddName.Trim().Length > 0 ? AddName.Trim() : null,
        Location = AddLocation.Trim().Length > 0 ? AddLocation.Trim() : null,
        Mode = AddMode switch { 1 => ConnectionMode.TcpIp, 2 => ConnectionMode.Ipp, _ => ConnectionMode.Auto },
        SetDefault = AddDefault,
        Shared = AddShare,
        PrintTestPage = AddTestPage,
    };

    /// <summary>Identifie l'imprimante et cherche les pilotes vérifiés (aucune modification du poste).</summary>
    private async Task IdentifyAsync()
    {
        await RunBusyAsync(Loc.F("Identification de {0}...", AddTarget.Trim()), async ct =>
        {
            AddResult = "";
            var plan = await PrinterSetup.PlanAsync(BuildRequest(), Settings, PrintSettings, StatusProgress(), ct);
            _plan = plan;
            DriverOptions.Clear();
            if (plan.Error is not null)
            {
                HasPlan = false;
                IdentifiedPrinter = "";
                AddResult = "✗ " + plan.Error;
                Status = plan.Error;
                return;
            }
            foreach (var o in plan.Options.Where(o => o.Kind != PrinterDriverOptionKind.VendorPage)) DriverOptions.Add(o);
            SelectedDriverOption = plan.Driver;
            var p = plan.Printer!;
            IdentifiedPrinter = $"{p.DisplayName} · {p.Address}" + (p.SerialNumber is null ? "" : $" · S/N {p.SerialNumber}") +
                                (p.IdentifiedBy.Count > 0 ? $" · {string.Join("+", p.IdentifiedBy)}" : "");
            if (AddName.Trim().Length == 0) AddName = plan.Name;
            if (AddLocation.Trim().Length == 0 && p.Location is not null) AddLocation = p.Location;
            HasPlan = true;
            var vendor = plan.Options.FirstOrDefault(o => o.Kind == PrinterDriverOptionKind.VendorPage);
            AddResult = string.Join("\n", plan.Notes.Select(n => "⚠ " + n).Concat(vendor is null ? Array.Empty<string>() : new[] { Loc.F("Site du constructeur : {0}", vendor.Url) }));
            Status = Loc.F("{0} identifiée : {1} pilote(s) vérifié(s) possible(s).", p.DisplayName, DriverOptions.Count);
        });
    }

    private void ReselectDriver()
    {
        if (_plan?.Printer is null) return;
        var notes = new List<string>();
        SelectedDriverOption = PrinterSetup.Choose(_plan.Options, BuildRequest(), _plan.Printer, notes);
        if (notes.Count > 0) AddResult = string.Join("\n", notes.Select(n => "⚠ " + n));
    }

    private async Task VerifyDriverAsync()
    {
        if (_plan is null) return;
        await RunBusyAsync(Loc.T("Téléchargement et contrôle du pilote (rien n'est installé)..."), async ct =>
        {
            var (ok, message) = await PrinterSetup.VerifyAsync(_plan, Settings, StatusProgress(), ct);
            AddResult = (ok ? "✓ " : "✗ ") + message;
            Status = message;
        });
    }

    private async Task InstallPrinterAsync()
    {
        if (_plan is null || SelectedDriverOption is null) return;
        if (!EnsureAdmin("L'ajout d'une imprimante")) return;
        if (!PrinterProfileRules.IsValidPrinterName(AddName)) { AddResult = Loc.T("✗ Nom invalide (220 caractères maximum, ni « \\ » ni « , »)."); return; }
        var request = BuildRequest();
        var plan = new InstallPlan { Request = request, Printer = _plan.Printer, Options = _plan.Options, Driver = SelectedDriverOption, Name = AddName.Trim() };
        if (!Confirm(Loc.F("Installer « {0} » sur ce poste ?\n\n{1}\nPilote : {2}", plan.Name, plan.ConnectionLabel, SelectedDriverOption.Label))) return;
        await RunBusyAsync(Loc.F("Installation de « {0} »...", plan.Name), async ct =>
        {
            var result = await PrinterSetup.InstallAsync(plan, Settings, StatusProgress(), ct);
            AddResult = (result.Success ? "✓ " : "✗ ") + result.Message;
            Status = result.Message;
            await RefreshLocalAsync();
        });
    }

    // ------------------------------------------------------------------ nettoyage

    private CleanupPlan? _cleanupPlan;
    public CleanupPlan? CleanupPlan
    {
        get => _cleanupPlan;
        private set { Set(ref _cleanupPlan, value); OnPropertyChanged(nameof(CleanupSummary)); }
    }
    public string CleanupSummary => CleanupPlan is null ? "" : CleanupPlan.IsEmpty
        ? Loc.T("Aucun port ni pilote orphelin : rien à nettoyer.")
        : Loc.F("{0} port(s) et {1} pilote(s) inutilisé(s).", CleanupPlan.Ports.Count, CleanupPlan.Drivers.Count) + " " + Loc.T("Les éléments orphelins sont en tête de liste.");

    private bool _cleanupBackup = true;
    public bool CleanupBackup { get => _cleanupBackup; set => Set(ref _cleanupBackup, value); }
    private string _cleanupResult = "";
    public string CleanupResult { get => _cleanupResult; private set => Set(ref _cleanupResult, value); }
    public RelayCommand CleanupCommand { get; private set; } = null!;

    private async Task CleanupAsync()
    {
        if (CleanupPlan is not { IsEmpty: false } plan) return;
        if (!EnsureAdmin("Le nettoyage des ports et pilotes")) return;
        var list = string.Join("\n", plan.Ports.Select(p => "• " + Loc.T("port") + " " + p.Name).Concat(plan.Drivers.Select(d => "• " + Loc.T("pilote") + " " + d.Name)).Take(20));
        if (!Confirm(Loc.F("Retirer ces éléments inutilisés ?\n\n{0}\n\n{1}", list,
                CleanupBackup ? Loc.T("Une sauvegarde est faite avant (restaurer.ps1). Les paquets de pilotes restent dans le magasin de Windows.")
                              : Loc.T("AUCUNE sauvegarde ne sera faite.")), System.Windows.MessageBoxImage.Warning)) return;
        await RunBusyAsync(Loc.T("Nettoyage des ports et pilotes inutilisés..."), async ct =>
        {
            var result = await OrphanCleanup.ApplyAsync(plan, CleanupBackup, StatusProgress(), ct);
            CleanupResult = string.Join("\n", result.Items.Select(i => $"{(i.Ok ? "✓" : "✗")} {Loc.T(i.Kind)} {i.Name} — {Loc.T(i.Message)}")) +
                            (result.BackupFolder is null ? "" : "\n" + Loc.F("Sauvegarde : {0}", result.BackupFolder));
            Status = result.HasFailures ? Loc.T("Nettoyage terminé avec des échecs.") : Loc.T("Nettoyage terminé.");
            await RefreshLocalAsync();
        });
    }
}
