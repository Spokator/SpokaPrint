using System.Collections.ObjectModel;
using Microsoft.Win32;
using SpokaPilote.Core.Printers;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Export;
using SpokaPrint.Engine.Install;
using SpokaPrint.Engine.Inventory;

namespace SpokaPrint.App.ViewModels;

/// <summary>
/// Imprimantes installées sur ce poste : cartes « Mes imprimantes » de l'accueil (page de test, imprimante par défaut,
/// retrait), liste détaillée et export (Paramètres → Informations sur ce poste), nettoyage des pilotes et ports.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Toutes les imprimantes du poste (liste détaillée des Paramètres).</summary>
    public ObservableCollection<QueueRow> Queues { get; } = new();
    /// <summary>Imprimantes réseau, partagées ou branchées sur le poste (cartes de l'accueil).</summary>
    public ObservableCollection<QueueRow> MyPrinters { get; } = new();
    /// <summary>Imprimantes virtuelles (PDF, XPS, OneNote, Fax…), repliées sous les cartes.</summary>
    public ObservableCollection<QueueRow> OtherPrinters { get; } = new();
    public ObservableCollection<DriverRow> Drivers { get; } = new();
    public ObservableCollection<PortRow> Ports { get; } = new();
    public LocalInventorySnapshot? LocalInventory { get; private set; }

    private void InitializeLocalPrinters()
    {
        RefreshLocalCommand = new RelayCommand(RefreshLocalAsync, () => !IsBusy);
        RemovePrinterCommand = new RelayCommand(p => RemovePrinterAsync(p as QueueRow), p => !IsBusy && p is QueueRow { IsManaged: true });
        TestPageCommand = new RelayCommand(p => TestPageAsync(p as QueueRow), p => !IsBusy && p is QueueRow);
        SetDefaultCommand = new RelayCommand(p => SetDefaultAsync(p as QueueRow), p => !IsBusy && p is QueueRow { IsDefault: false });
        ExportLocalCsvCommand = new RelayCommand(() => ExportLocal(csv: true), () => LocalInventory is not null);
        ExportLocalJsonCommand = new RelayCommand(() => ExportLocal(csv: false), () => LocalInventory is not null);
        CleanupCommand = new RelayCommand(CleanupAsync, () => !IsBusy && CleanupPlan is { IsEmpty: false });
    }

    public RelayCommand RefreshLocalCommand { get; private set; } = null!;
    public RelayCommand RemovePrinterCommand { get; private set; } = null!;
    public RelayCommand TestPageCommand { get; private set; } = null!;
    public RelayCommand SetDefaultCommand { get; private set; } = null!;
    public RelayCommand ExportLocalCsvCommand { get; private set; } = null!;
    public RelayCommand ExportLocalJsonCommand { get; private set; } = null!;

    private string _localSummary = "";
    public string LocalSummary { get => _localSummary; private set => Set(ref _localSummary, value); }

    public bool HasMyPrinters => MyPrinters.Count > 0;
    public string MyPrintersSummary => LocalInventory is null ? Loc.T("Lecture des imprimantes de ce poste…")
        : MyPrinters.Count == 0 ? Loc.T("Aucune imprimante installée pour l'instant.")
        : Loc.F("{0} imprimante(s) installée(s) sur ce poste.", MyPrinters.Count);
    public string OtherPrintersHeader => Loc.F("Imprimantes virtuelles de Windows (PDF, OneNote…) : {0}", OtherPrinters.Count);

    /// <summary>Relit les imprimantes, pilotes et ports (WMI, lecture seule ; données fictives en démonstration).</summary>
    public async Task RefreshLocalAsync()
    {
        var snapshot = IsDemo ? _demoInventory ??= DemoInventory() : await Task.Run(SpokaPrint.Engine.Inventory.LocalInventory.Read);
        ShowInventory(snapshot);
    }

    private void ShowInventory(LocalInventorySnapshot snapshot)
    {
        LocalInventory = snapshot;
        Queues.Clear();
        MyPrinters.Clear();
        OtherPrinters.Clear();
        foreach (var q in snapshot.Queues)
        {
            var seen = FindOnNetwork(q.Printer);
            var row = new QueueRow(q, seen, seen is null ? null : LastDiscovery?.StartedAt);
            Queues.Add(row);
            (row.IsVirtual ? OtherPrinters : MyPrinters).Add(row);
        }
        Drivers.Clear();
        foreach (var d in snapshot.Drivers.OrderByDescending(d => d.IsUnused && !d.IsInbox).ThenBy(d => d.IsInbox)) Drivers.Add(new DriverRow(d));
        Ports.Clear();
        foreach (var p in snapshot.Ports) Ports.Add(new PortRow(p));
        CleanupPlan = SpokaPrint.Engine.Inventory.CleanupPlan.From(snapshot);
        LocalSummary = Loc.F("{0} imprimante(s), {1} pilote(s), {2} connexion(s) réseau (ports TCP/IP) — lu à {3:T}", snapshot.Queues.Count, snapshot.Drivers.Count, snapshot.Ports.Count, snapshot.Date);
        OnPropertyChanged(nameof(LocalInventory));
        OnPropertyChanged(nameof(HasMyPrinters));
        OnPropertyChanged(nameof(MyPrintersSummary));
        OnPropertyChanged(nameof(OtherPrintersHeader));
        UpdateHomeTiles();
    }

    /// <summary>Imprimante du réseau (dernière recherche) vers laquelle pointe cette imprimante : niveaux de toner.</summary>
    private NetworkPrinter? FindOnNetwork(InstalledPrinter p)
    {
        if (LastDiscovery is null || !p.IsNetwork) return null;
        var host = p.Host ?? "";
        return LastDiscovery.Printers.FirstOrDefault(n =>
            string.Equals(n.InstalledAs, p.Name, StringComparison.OrdinalIgnoreCase) ||
            (host.Length > 0 && (string.Equals(n.Address, host, StringComparison.OrdinalIgnoreCase) || string.Equals(n.HostName, host, StringComparison.OrdinalIgnoreCase))));
    }

    private async Task RemovePrinterAsync(QueueRow? q)
    {
        if (q is null || !q.IsManaged) return;
        var inventory = LocalInventory!.Raw;
        var details = q.Queue.Printer.PortKind == InstalledPortKind.TcpIp && inventory.IsPortUnused(q.Queue.Printer.PortName, q.Name)
            ? Loc.T("Sa connexion réseau (port TCP/IP) est aussi retirée ; le pilote reste installé.")
            : Loc.T("Le pilote reste installé.");
        if (!Confirm(Loc.F("Retirer l'imprimante « {0} » de ce poste ?", q.Name) + "\n\n" +
                     (q.IsDefault ? Loc.T("C'est l'imprimante par défaut : Windows en choisira une autre.") + "\n\n" : "") +
                     Loc.T("Vous pourrez la réinstaller à tout moment avec « Ajouter une imprimante ».") + "\n(" + details + ")",
                System.Windows.MessageBoxImage.Warning)) return;
        if (IsDemo)
        {
            _demoInventory!.Queues.RemoveAll(x => x.Name == q.Name);
            ShowInventory(_demoInventory);
            Status = Loc.F("« {0} » a été retirée.", q.Name) + " " + DemoNotice;
            return;
        }
        if (!EnsureAdmin("Le retrait d'une imprimante")) return;
        await RunBusyAsync(Loc.F("Retrait de « {0} »...", q.Name), async ct =>
        {
            var (ok, message) = await PrinterProfileDeployer.RemoveAsync(q.Name, ct);
            Status = ok ? Loc.F("« {0} » a été retirée de ce poste.", q.Name) : Loc.T("Le retrait n'a pas abouti : ") + message;
            await RefreshLocalAsync();
        });
    }

    private async Task TestPageAsync(QueueRow? q)
    {
        if (q is null) return;
        if (IsDemo) { Status = Loc.F("Page de test envoyée à « {0} ».", q.Name) + " " + DemoNotice; return; }
        await RunBusyAsync(Loc.F("Envoi d'une page de test à « {0} »...", q.Name), async ct =>
        {
            var (ok, message) = await PrinterSetup.PrintTestPageAsync(q.Name, ct);
            Status = ok
                ? Loc.F("Page de test envoyée à « {0} » : vérifiez qu'elle sort de l'imprimante.", q.Name)
                : Loc.T(message) + " " + Loc.T("Vérifiez que l'imprimante est allumée et reliée au réseau.");
        });
    }

    private async Task SetDefaultAsync(QueueRow? q)
    {
        if (q is null || q.IsDefault) return;
        if (IsDemo)
        {
            var queues = _demoInventory!.Queues;
            for (var i = 0; i < queues.Count; i++)
                queues[i] = queues[i] with { Printer = queues[i].Printer with { IsDefault = queues[i].Name == q.Name } };
            ShowInventory(_demoInventory);
            Status = Loc.F("« {0} » est maintenant l'imprimante par défaut.", q.Name) + " " + DemoNotice;
            return;
        }
        await RunBusyAsync(Loc.F("« {0} » devient l'imprimante par défaut...", q.Name), async ct =>
        {
            var (ok, message) = await PrinterSetup.SetDefaultAsync(q.Name, ct);
            Status = ok ? Loc.F("« {0} » est maintenant l'imprimante par défaut.", q.Name) : message;
            await RefreshLocalAsync();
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

    // ------------------------------------------------------------------ nettoyage

    private CleanupPlan? _cleanupPlan;
    public CleanupPlan? CleanupPlan
    {
        get => _cleanupPlan;
        private set { Set(ref _cleanupPlan, value); OnPropertyChanged(nameof(CleanupSummary)); }
    }
    public string CleanupSummary => CleanupPlan is null ? "" : CleanupPlan.IsEmpty
        ? Loc.T("Rien à nettoyer : tous les pilotes et connexions réseau servent à une imprimante.")
        : Loc.F("{0} connexion(s) réseau (ports) et {1} pilote(s) ne servent plus à aucune imprimante.", CleanupPlan.Ports.Count, CleanupPlan.Drivers.Count);

    private bool _cleanupBackup = true;
    public bool CleanupBackup { get => _cleanupBackup; set => Set(ref _cleanupBackup, value); }
    private string _cleanupResult = "";
    public string CleanupResult { get => _cleanupResult; private set => Set(ref _cleanupResult, value); }
    public RelayCommand CleanupCommand { get; private set; } = null!;

    private async Task CleanupAsync()
    {
        if (CleanupPlan is not { IsEmpty: false } plan) return;
        if (!EnsureAdmin("Le nettoyage des pilotes et ports")) return;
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

    // ------------------------------------------------------------------ démonstration (--demo)

    private LocalInventorySnapshot? _demoInventory;

    /// <summary>Imprimantes fictives de ce poste (adresses de documentation) : rien n'est lu ni modifié sur le poste.</summary>
    private static LocalInventorySnapshot DemoInventory()
    {
        static InstalledPrinter Net(string name, string ip, string driver, string? location, bool isDefault = false) => new()
        {
            Name = name, DriverName = driver, PortName = ip, Location = location, IsDefault = isDefault,
            PortKind = InstalledPortKind.TcpIp, Host = ip, Protocol = "raw", PortNumber = 9100,
        };
        static InstalledPrinter Local(string name, string driver, string port) => new() { Name = name, DriverName = driver, PortName = port, PortKind = InstalledPortKind.Local };
        var raw = new PrinterInventory();
        var printers = new[]
        {
            Net("Paris - Accueil", "192.0.2.21", "Kyocera TASKalfa 3253ci KX", "Paris — RDC, accueil", isDefault: true),
            Net("Paris - Compta", "192.0.2.22", "HP Universal Printing PCL 6", "Paris — 1er étage, compta"),
            new InstalledPrinter { Name = @"\\srv-impression\Direction", DriverName = "Brother HL-L8360CDW series", PortName = "Direction", PortKind = InstalledPortKind.Connection },
            Local("Microsoft Print to PDF", "Microsoft Print To PDF", "PORTPROMPT:"),
            Local("OneNote (Desktop)", "Send to Microsoft OneNote 16 Driver", "nul:"),
            Local("Fax", "Microsoft Shared Fax Driver", "SHRFAX:"),
        };
        raw.Printers.AddRange(printers);
        raw.TcpPorts.Add(new InstalledPort("192.0.2.21", "192.0.2.21", "raw", 9100, null));
        raw.TcpPorts.Add(new InstalledPort("192.0.2.22", "192.0.2.22", "raw", 9100, null));
        raw.TcpPorts.Add(new InstalledPort("IP_192.0.2.99", "192.0.2.99", "raw", 9100, null));
        return new LocalInventorySnapshot
        {
            ComputerName = "PC-DEMO-01",
            Raw = raw,
            Queues = new()
            {
                new QueueInfo(printers[0], "prête", 0),
                new QueueInfo(printers[1], "prête", 2),
                new QueueInfo(printers[2], "hors ligne", 0),
                new QueueInfo(printers[3], "prête", 0),
                new QueueInfo(printers[4], "prête", 0),
                new QueueInfo(printers[5], "prête", 0),
            },
            Ports = raw.TcpPorts.Select(p => new PortInfo(p, raw.Printers.Where(x => x.PortName == p.Name).Select(x => x.Name).ToList())).ToList(),
            Drivers = new()
            {
                new DriverInfo("Kyocera TASKalfa 3253ci KX", "Windows x64", 4, null, "Kyocera", new[] { "Paris - Accueil" }),
                new DriverInfo("HP Universal Printing PCL 6", "Windows x64", 3, null, "HP", new[] { "Paris - Compta" }),
                new DriverInfo("Canon Generic Plus UFR II", "Windows x64", 3, null, "Canon", Array.Empty<string>()),
                new DriverInfo("Microsoft Print To PDF", "Windows x64", 4, null, "Microsoft", new[] { "Microsoft Print to PDF" }),
                new DriverInfo("Microsoft IPP Class Driver", "Windows x64", 4, null, "Microsoft", Array.Empty<string>()),
            },
        };
    }
}
