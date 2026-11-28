using System.Collections.ObjectModel;
using SpokaPilote.Core.Printers;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Install;
using SpokaPrint.Engine.Inventory;

namespace SpokaPrint.App.ViewModels;

/// <summary>
/// Assistant « Ajouter une imprimante », en trois étapes :
/// 1. Choisir — recherche automatique sur le réseau dès l'ouverture, cartes des imprimantes trouvées, ou adresse saisie ;
/// 2. Vérifier — nom proposé, imprimante par défaut, page de test ; pilote choisi automatiquement (détails repliés) ;
/// 3. Installer — progression en mots simples, résultat clair et quoi faire en cas d'échec.
/// Sans droits administrateur, SpokaPrint se relance en administrateur au moment d'installer et reprend l'assistant.
/// </summary>
public sealed partial class MainViewModel
{
    public const int WizardChoose = 0, WizardConfirm = 1, WizardInstall = 2;

    public ObservableCollection<WizardStepVM> WizardSteps { get; } = new();
    public ObservableCollection<FoundPrinterVM> FoundPrinters { get; } = new();
    public ObservableCollection<PrinterDriverOption> DriverOptions { get; } = new();
    public string[] ConnectionModes { get; } = new[] { "Automatique (recommandé)", "Port TCP/IP (pilote du constructeur)", "IPP (pilote universel de Windows)" }.Select(Loc.T).ToArray();

    private bool _wizardOpening;
    private CancellationTokenSource? _demoSearchCts;
    private InstallPlan? _plan;
    private DiscoveredPrinter? _wizardPrinter;

    private void InitializeWizard()
    {
        foreach (var (n, title) in new[] { (1, "Choisir l'imprimante"), (2, "Vérifier"), (3, "Installer") })
            WizardSteps.Add(new WizardStepVM(n, Loc.T(title)));
        AddPrinterCommand = new RelayCommand(() => { if (SelectedPage == AddPage) StartWizard(); else SelectedPage = AddPage; });
        WizardSearchCommand = new RelayCommand(WizardSearchAsync, () => !IsBusy && !IsSearching);
        WizardStopSearchCommand = new RelayCommand(() => { _demoSearchCts?.Cancel(); _cts?.Cancel(); }, () => IsSearching);
        ChooseFoundCommand = new RelayCommand(p => p is FoundPrinterVM f ? PrepareAsync(f.Printer.ToDiscovered()) : Task.CompletedTask, p => !IsBusy && p is FoundPrinterVM);
        ShowManualCommand = new RelayCommand(() => { ShowManual = true; ManualFocusRequested?.Invoke(); });
        IdentifyManualCommand = new RelayCommand(IdentifyManualAsync, () => ManualTarget.Trim().Length > 0 && !IsPreparing);
        WizardBackCommand = new RelayCommand(WizardBack, () => !IsBusy);
        WizardInstallCommand = new RelayCommand(WizardInstallAsync, () => !IsBusy && CanInstall);
        WizardFinishCommand = new RelayCommand(() => { SelectedPage = HomePage; });
        WizardAddAnotherCommand = new RelayCommand(StartWizard);
        VerifyDriverCommand = new RelayCommand(VerifyDriverAsync, () => !IsBusy && _plan?.Driver is not null);
        UpdateWizardSteps();
    }

    public RelayCommand AddPrinterCommand { get; private set; } = null!;
    public RelayCommand WizardSearchCommand { get; private set; } = null!;
    public RelayCommand WizardStopSearchCommand { get; private set; } = null!;
    public RelayCommand ChooseFoundCommand { get; private set; } = null!;
    public RelayCommand ShowManualCommand { get; private set; } = null!;
    public RelayCommand IdentifyManualCommand { get; private set; } = null!;
    public RelayCommand WizardBackCommand { get; private set; } = null!;
    public RelayCommand WizardInstallCommand { get; private set; } = null!;
    public RelayCommand WizardFinishCommand { get; private set; } = null!;
    public RelayCommand WizardAddAnotherCommand { get; private set; } = null!;
    public RelayCommand VerifyDriverCommand { get; private set; } = null!;

    /// <summary>La vue place le curseur dans la zone « adresse » quand elle s'affiche.</summary>
    public event Action? ManualFocusRequested;

    private int _wizardStep;
    public int WizardStep
    {
        get => _wizardStep;
        set { if (Set(ref _wizardStep, value)) { UpdateWizardSteps(); OnPropertyChanged(nameof(WizardStepLabel)); RaiseWizardButtons(); } }
    }
    public string WizardStepLabel => Loc.F("Étape {0} sur 3", WizardStep + 1);

    // Boutons du bas de l'assistant, selon l'étape et l'état.
    public bool ShowWizardBack => (WizardStep == WizardConfirm && !IsPreparing) || (WizardStep == WizardInstall && InstallOk == false);
    public bool ShowWizardInstall => WizardStep == WizardConfirm && IsPlanReady;
    public bool ShowWizardDone => WizardStep == WizardInstall && InstallOk == true;
    public bool ShowWizardRetry => WizardStep == WizardInstall && InstallOk == false;
    public bool ShowWizardCancel => !(WizardStep == WizardInstall && (InstallOk == true || IsInstalling));

    private void RaiseWizardButtons()
    {
        foreach (var name in new[] { nameof(ShowWizardBack), nameof(ShowWizardInstall), nameof(ShowWizardDone), nameof(ShowWizardRetry), nameof(ShowWizardCancel), nameof(IsPlanReady), nameof(CanInstall) })
            OnPropertyChanged(name);
    }

    private void UpdateWizardSteps()
    {
        for (var i = 0; i < WizardSteps.Count; i++)
            WizardSteps[i].State = i < WizardStep || (i == WizardInstall && InstallOk == true) ? 2 : i == WizardStep ? 1 : 0;
    }

    /// <summary>Ouvre l'assistant à la première étape et lance la recherche sur le réseau, sans clic.</summary>
    public void StartWizard()
    {
        WizardStep = WizardChoose;
        ShowManual = false;
        ManualTarget = "";
        ManualError = "";
        WizardProblem = "";
        InstallOk = null;
        UpdateWizardSteps();
        // Mode capture sans --demo : aucune recherche sur le réseau (lecture seule, contrôle automatique).
        if (App.IsScreenshotMode && !IsDemo) { SearchMessage = Loc.T("Cliquez sur « Rechercher à nouveau » pour trouver les imprimantes de votre réseau."); return; }
        if (WizardSearchCommand.CanExecute(null)) WizardSearchCommand.Execute(null);
    }

    // ------------------------------------------------------------------ étape 1 : choisir

    private bool _isSearching, _showManual, _searchDone;
    public bool IsSearching { get => _isSearching; private set { if (Set(ref _isSearching, value)) OnPropertyChanged(nameof(ShowFoundEmpty)); } }
    public bool SearchDone { get => _searchDone; private set { if (Set(ref _searchDone, value)) OnPropertyChanged(nameof(ShowFoundEmpty)); } }
    public bool ShowManual { get => _showManual; set => Set(ref _showManual, value); }
    /// <summary>Recherche terminée sans résultat : message « que faire ».</summary>
    public bool ShowFoundEmpty => SearchDone && !IsSearching && FoundPrinters.Count == 0;

    private string _searchMessage = "", _manualTarget = "", _manualError = "";
    public string SearchMessage { get => _searchMessage; private set => Set(ref _searchMessage, value); }
    public string ManualTarget { get => _manualTarget; set { if (Set(ref _manualTarget, value)) ManualError = ""; } }
    public string ManualError { get => _manualError; private set => Set(ref _manualError, value); }
    public string SearchNetworksLabel => LocalNetworksLabel.Length > 0 ? Loc.F("Réseau de ce poste : {0}", LocalNetworksLabel) : "";

    private async Task WizardSearchAsync()
    {
        FoundPrinters.Clear();
        SearchDone = false;
        IsSearching = true;
        SearchMessage = Loc.T("Recherche des imprimantes sur votre réseau…");
        try
        {
            if (IsDemo)
            {
                using (_demoSearchCts = new CancellationTokenSource())
                {
                    try { await Task.Delay(App.IsScreenshotMode ? 1500 : 1200, _demoSearchCts.Token); }
                    catch (OperationCanceledException) { SearchMessage = Loc.T("Recherche arrêtée. Relancez-la, ou indiquez l'adresse de l'imprimante."); return; }
                    finally { _demoSearchCts = null; }
                }
                LoadFound(LastDiscovery?.Printers ?? new());
                return;
            }
            ScanPlan plan;
            try { plan = DiscoveryTargets.LocalSubnets(); }
            catch (Exception ex) when (ex is System.Net.NetworkInformation.NetworkInformationException or FormatException) { plan = DiscoveryTargets.Parse(Array.Empty<string>()); }
            if (plan.Count == 0)
            {
                SearchMessage = Loc.T("Ce poste ne semble relié à aucun réseau. Indiquez l'adresse de l'imprimante ci-dessous.");
                ShowManual = true;
                SearchDone = true;
                return;
            }
            DiscoveryResult? found = null;
            await RunBusyAsync(Loc.T("Recherche des imprimantes sur votre réseau…"), async ct =>
            {
                found = await NetworkScanner.ScanAsync(plan, PrintSettings, StatusProgress(), ct);
                found.SaveAsLast();
                ShowDiscovery(found);
                Status = Loc.F("{0} imprimante(s) trouvée(s) en {1:0} s.", found.Printers.Count, found.Duration.TotalSeconds);
            });
            if (found is null) { SearchMessage = Loc.T("Recherche arrêtée. Relancez-la, ou indiquez l'adresse de l'imprimante."); return; }
            LoadFound(found.Printers);
        }
        finally
        {
            IsSearching = false;
            SearchDone = true;
        }
    }

    private void LoadFound(IEnumerable<NetworkPrinter> printers)
    {
        FoundPrinters.Clear();
        foreach (var p in printers.OrderBy(p => p.IsInstalled)) FoundPrinters.Add(new FoundPrinterVM(p));
        SearchMessage = FoundPrinters.Count == 0
            ? Loc.T("Aucune imprimante n'a répondu sur votre réseau.")
            : Loc.F("{0} imprimante(s) trouvée(s). Cliquez sur celle à installer.", FoundPrinters.Count);
        if (FoundPrinters.Count == 0) ShowManual = true;
        OnPropertyChanged(nameof(ShowFoundEmpty));
    }

    /// <summary>« Je connais son adresse » : identifie l'imprimante à cette adresse, puis passe à l'étape 2.</summary>
    private async Task IdentifyManualAsync()
    {
        var target = ManualTarget.Trim();
        if (!PrinterProfileRules.IsValidHost(target))
        {
            ManualError = Loc.F("« {0} » n'est pas une adresse valide. Exemples : 192.168.1.50 ou imp-accueil.entreprise.local", target);
            return;
        }
        await StopSearchAsync();
        await PrepareAsync(null, target);
    }

    /// <summary>Arrête une recherche en cours (l'utilisateur a choisi de saisir l'adresse).</summary>
    private async Task StopSearchAsync()
    {
        _demoSearchCts?.Cancel();
        if (!IsBusy) return;
        _cts?.Cancel();
        for (var i = 0; i < 50 && IsBusy; i++) await Task.Delay(100);
    }

    // ------------------------------------------------------------------ étape 2 : vérifier

    private bool _isPreparing, _isDetailsExpanded;
    public bool IsPreparing { get => _isPreparing; private set { if (Set(ref _isPreparing, value)) RaiseWizardButtons(); } }
    public bool IsPlanReady => !IsPreparing && _plan?.Printer is not null && WizardProblemBlocks == false;
    public bool IsDetailsExpanded { get => _isDetailsExpanded; set => Set(ref _isDetailsExpanded, value); }

    private string _prepareMessage = "", _wizardTitle = "", _wizardSubtitle = "", _wizardNotes = "", _wizardProblem = "", _driverSummary = "", _connectionSummary = "", _driverCheck = "";
    public string PrepareMessage { get => _prepareMessage; private set => Set(ref _prepareMessage, value); }
    public string WizardPrinterTitle { get => _wizardTitle; private set => Set(ref _wizardTitle, value); }
    public string WizardPrinterSubtitle { get => _wizardSubtitle; private set => Set(ref _wizardSubtitle, value); }
    /// <summary>Informations (déjà installée, nom existant…).</summary>
    public string WizardNotes { get => _wizardNotes; private set => Set(ref _wizardNotes, value); }
    /// <summary>Problème qui empêche d'installer, avec ce qu'il faut faire.</summary>
    public string WizardProblem { get => _wizardProblem; private set { if (Set(ref _wizardProblem, value)) RaiseWizardButtons(); } }
    private bool WizardProblemBlocks => _plan?.Driver is null;
    public string DriverSummary { get => _driverSummary; private set => Set(ref _driverSummary, value); }
    public string ConnectionSummary { get => _connectionSummary; private set => Set(ref _connectionSummary, value); }
    public string DriverCheckResult { get => _driverCheck; private set => Set(ref _driverCheck, value); }

    private string _addName = "", _addLocation = "", _nameError = "";
    public string AddName
    {
        get => _addName;
        set
        {
            if (!Set(ref _addName, value)) return;
            NameError = value.Trim().Length == 0 ? Loc.T("Donnez un nom à l'imprimante.")
                : PrinterProfileRules.IsValidPrinterName(value) ? "" : Loc.T("Le nom ne peut contenir ni « \\ » ni « , » (220 caractères au plus).");
        }
    }
    public string NameError { get => _nameError; private set { if (Set(ref _nameError, value)) OnPropertyChanged(nameof(CanInstall)); } }
    public string AddLocation { get => _addLocation; set => Set(ref _addLocation, value); }

    private int _addMode;
    public int AddMode { get => _addMode; set { if (Set(ref _addMode, value)) ReselectDriver(); } }
    private bool _addDefault, _addShare, _addTestPage = true;
    public bool AddDefault { get => _addDefault; set => Set(ref _addDefault, value); }
    public bool AddShare { get => _addShare; set => Set(ref _addShare, value); }
    public bool AddTestPage { get => _addTestPage; set => Set(ref _addTestPage, value); }

    private PrinterDriverOption? _selectedDriverOption;
    public PrinterDriverOption? SelectedDriverOption
    {
        get => _selectedDriverOption;
        set
        {
            if (!Set(ref _selectedDriverOption, value)) return;
            if (_plan is not null) _plan.Driver = value;
            DriverSummary = DescribeDriver(value);
            ConnectionSummary = DescribeConnection();
            DriverCheckResult = "";
            OnPropertyChanged(nameof(CanInstall));
        }
    }

    public bool CanInstall => _plan?.Printer is not null && SelectedDriverOption is not null && NameError.Length == 0 && AddName.Trim().Length > 0 && !IsPreparing;
    /// <summary>Installer demandera l'autorisation administrateur (SpokaPrint se relance et reprend ici).</summary>
    public bool NeedsElevation => !IsAdmin && !IsDemo;
    public string InstallButtonLabel => NeedsElevation ? Loc.T("Installer (autorisation administrateur)") : Loc.T("Installer");

    private InstallRequest BuildRequest(string target) => new()
    {
        Target = target,
        Name = AddName.Trim().Length > 0 ? AddName.Trim() : null,
        Location = AddLocation.Trim().Length > 0 ? AddLocation.Trim() : null,
        Mode = AddMode switch { 1 => ConnectionMode.TcpIp, 2 => ConnectionMode.Ipp, _ => ConnectionMode.Auto },
        SetDefault = AddDefault,
        Shared = AddShare,
        // La page de test est envoyée à part, après l'installation : résultat distinct pour l'utilisateur.
        PrintTestPage = false,
    };

    /// <summary>
    /// Étape 2 : prépare l'installation (choix du pilote vérifié) d'une imprimante trouvée, ou de celle qui répond à
    /// l'adresse saisie. Rien n'est modifié sur le poste.
    /// </summary>
    private async Task PrepareAsync(DiscoveredPrinter? printer, string? target = null, bool keepName = false)
    {
        _plan = null;
        if (!keepName)
        {
            _addName = "";
            _addLocation = "";
            OnPropertyChanged(nameof(AddName));
            OnPropertyChanged(nameof(AddLocation));
        }
        _wizardPrinter = printer;
        WizardStep = WizardConfirm;
        IsPreparing = true;
        IsDetailsExpanded = false;
        WizardProblem = "";
        WizardNotes = "";
        DriverCheckResult = "";
        DriverOptions.Clear();
        _selectedDriverOption = null;
        _addMode = 0;
        OnPropertyChanged(nameof(AddMode));
        AddShare = false;
        AddTestPage = true;
        AddDefault = SuggestDefault();
        WizardPrinterTitle = printer?.DisplayName ?? target ?? "";
        WizardPrinterSubtitle = printer is null ? "" : string.Join(" · ", new[] { printer.Location, printer.Address }.Where(s => !string.IsNullOrWhiteSpace(s)));
        PrepareMessage = printer is null
            ? Loc.F("Recherche de l'imprimante à l'adresse « {0} »…", target)
            : Loc.F("Recherche du meilleur pilote pour {0}…", printer.DisplayName);
        InstallPlan? plan = null;
        try
        {
            if (IsDemo)
            {
                await Task.Delay(700);
                printer ??= LastDiscovery?.Printers.FirstOrDefault(p => p.Address == target || p.HostName == target)?.ToDiscovered();
                plan = printer is null
                    ? new InstallPlan { Request = BuildRequest(target!), Error = $"Aucune imprimante ne répond sur {target} (ports 9100, 631 et 515 fermés ou filtrés)." }
                    : DemoPlan(printer);
            }
            else
            {
                await RunBusyAsync(PrepareMessage, async ct =>
                {
                    plan = printer is null
                        ? await PrinterSetup.PlanAsync(BuildRequest(target!), Settings, PrintSettings, StatusProgress(), ct)
                        : await PrinterSetup.PlanForAsync(printer, BuildRequest(printer.Address), Settings, StatusProgress(), ct);
                });
            }
        }
        finally
        {
            IsPreparing = false;
        }

        if (plan is null)
        {
            WizardStep = WizardChoose;
            ManualError = Status.Length > 0 ? Status : Loc.T("La préparation a été interrompue.");
            return;
        }
        if (plan.Error is not null || plan.Printer is null)
        {
            // Retour à l'étape 1, avec une explication et quoi faire.
            WizardStep = WizardChoose;
            ShowManual = true;
            ManualTarget = target ?? printer?.Address ?? "";
            ManualError = FriendlyPlanError(plan.Error ?? "", ManualTarget);
            return;
        }
        ApplyPlan(plan);
    }

    private void ApplyPlan(InstallPlan plan)
    {
        _plan = plan;
        _wizardPrinter = plan.Printer;
        var p = plan.Printer!;
        WizardPrinterTitle = p.DisplayName;
        WizardPrinterSubtitle = string.Join(" · ", new[] { p.Location, p.Address, p.SerialNumber is null ? null : Loc.F("n° de série {0}", p.SerialNumber) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        if (AddName.Trim().Length == 0) AddName = PrinterSetup.SuggestName(p);
        if (AddLocation.Trim().Length == 0) AddLocation = p.Location ?? "";
        DriverOptions.Clear();
        foreach (var o in plan.Options.Where(o => o.Kind != PrinterDriverOptionKind.VendorPage)) DriverOptions.Add(o);
        SelectedDriverOption = plan.Driver;
        DriverSummary = DescribeDriver(plan.Driver);
        ConnectionSummary = DescribeConnection();

        var notes = new List<string>();
        if (p.InstalledAs is { } installed)
            notes.Add(Loc.F("Cette imprimante est déjà installée sur ce poste (« {0} »). Continuer la réinstalle avec le pilote choisi.", installed));
        notes.AddRange(plan.Notes.Where(n => !n.StartsWith("Déjà installée", StringComparison.Ordinal)).Select(Loc.T));
        WizardNotes = string.Join("\n", notes);

        if (plan.Driver is null)
        {
            var vendor = plan.Options.FirstOrDefault(o => o.Kind == PrinterDriverOptionKind.VendorPage);
            WizardProblem = Loc.F("Aucun pilote vérifié n'a été trouvé automatiquement pour {0}.", p.DisplayName) + "\n" +
                            Loc.T("Que faire : demandez le pilote au service informatique pour l'ajouter au dépôt de pilotes de l'entreprise (Paramètres → Sources de pilotes), puis recommencez.") +
                            (vendor?.Url is { } url ? "\n" + Loc.F("Site du constructeur : {0}", url) : "");
        }
        RaiseWizardButtons();
        OnPropertyChanged(nameof(NeedsElevation));
        OnPropertyChanged(nameof(InstallButtonLabel));
    }

    /// <summary>Proposer « par défaut » si le poste n'a pas encore de vraie imprimante par défaut (PDF, OneNote…).</summary>
    private bool SuggestDefault() => LocalInventory?.Default is not { } d || QueueRow.IsVirtualPrinter(d.Printer);

    private static string FriendlyPlanError(string error, string target)
    {
        if (error.Contains("introuvable dans le DNS", StringComparison.Ordinal))
            return Loc.F("Le nom « {0} » est inconnu sur le réseau. Vérifiez l'orthographe, ou saisissez l'adresse IP de l'imprimante.", target);
        if (error.StartsWith("Aucune imprimante ne répond", StringComparison.Ordinal))
            return Loc.F("Aucune imprimante ne répond à l'adresse « {0} ».", target) + " " +
                   Loc.T("Vérifiez qu'elle est allumée et branchée au réseau, et que l'adresse est la bonne (elle figure sur la page de configuration de l'imprimante, souvent imprimable depuis son panneau de commande).");
        if (error.Contains("invalide", StringComparison.Ordinal))
            return Loc.F("« {0} » n'est pas une adresse valide. Exemples : 192.168.1.50 ou imp-accueil.entreprise.local", target);
        return error;
    }

    private static string DescribeDriver(PrinterDriverOption? o) => o is null ? Loc.T("Aucun pilote disponible") : o.Kind switch
    {
        PrinterDriverOptionKind.Installed => Loc.F("{0} — déjà présent sur ce poste", o.Label),
        PrinterDriverOptionKind.LocalRepository => Loc.F("{0} — dépôt de pilotes de l'entreprise, vérifié", o.Label),
        PrinterDriverOptionKind.MicrosoftCatalog => Loc.F("{0} — téléchargé chez Microsoft, signé et vérifié", o.Label),
        PrinterDriverOptionKind.IppClass => Loc.F("{0} — pilote universel intégré à Windows", o.Label),
        _ => o.Label,
    };

    private string DescribeConnection()
    {
        if (_plan?.Printer is null) return "";
        var temp = new InstallPlan { Request = _plan.Request, Printer = _plan.Printer, Options = _plan.Options, Driver = SelectedDriverOption };
        return temp.ConnectionLabel;
    }

    private void ReselectDriver()
    {
        if (_plan?.Printer is null) return;
        var notes = new List<string>();
        SelectedDriverOption = PrinterSetup.Choose(_plan.Options, BuildRequest(_plan.Printer.Address), _plan.Printer, notes);
        DriverCheckResult = string.Join("\n", notes.Select(n => "⚠ " + Loc.T(n)));
    }

    private async Task VerifyDriverAsync()
    {
        if (_plan is null) return;
        if (IsDemo) { DriverCheckResult = "✓ " + Loc.T("Pilote vérifié (paquet signé, modèle correspondant).") + " " + DemoNotice; return; }
        await RunBusyAsync(Loc.T("Téléchargement et contrôle du pilote (rien n'est installé)..."), async ct =>
        {
            var (ok, message) = await PrinterSetup.VerifyAsync(_plan, Settings, StatusProgress(), ct);
            DriverCheckResult = (ok ? "✓ " : "✗ ") + message;
            Status = message;
        });
    }

    private Task WizardBack()
    {
        WizardProblem = "";
        WizardStep = WizardStep == WizardInstall && InstallOk == false ? WizardConfirm : WizardChoose;
        if (WizardStep == WizardChoose && FoundPrinters.Count == 0 && !SearchDone && WizardSearchCommand.CanExecute(null)) WizardSearchCommand.Execute(null);
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ étape 3 : installer

    private bool _isInstalling;
    private bool? _installOk;
    private string _installTitle = "", _installDetail = "", _installAdvice = "", _installProgress = "";
    public bool IsInstalling { get => _isInstalling; private set { if (Set(ref _isInstalling, value)) RaiseWizardButtons(); } }
    /// <summary>null pendant l'installation, true réussie, false échouée.</summary>
    public bool? InstallOk
    {
        get => _installOk;
        private set { if (Set(ref _installOk, value)) { OnPropertyChanged(nameof(InstallSucceeded)); OnPropertyChanged(nameof(InstallFailed)); UpdateWizardSteps(); RaiseWizardButtons(); } }
    }
    public bool InstallSucceeded => InstallOk == true;
    public bool InstallFailed => InstallOk == false;
    public string InstallTitle { get => _installTitle; private set => Set(ref _installTitle, value); }
    public string InstallDetail { get => _installDetail; private set => Set(ref _installDetail, value); }
    public string InstallAdvice { get => _installAdvice; private set => Set(ref _installAdvice, value); }
    public string InstallProgress { get => _installProgress; private set => Set(ref _installProgress, value); }

    private async Task WizardInstallAsync()
    {
        if (_plan?.Printer is not { } printer || SelectedDriverOption is null || !CanInstall) return;
        var name = AddName.Trim();
        if (NeedsElevation)
        {
            // SpokaPrint se relance en administrateur et rouvre l'assistant sur cette imprimante, réglages compris.
            var args = new List<string> { "--add-printer", printer.Address, "--add-name", name };
            if (AddLocation.Trim().Length > 0) { args.Add("--add-location"); args.Add(AddLocation.Trim()); }
            if (AddDefault) args.Add("--add-default");
            if (!AddTestPage) args.Add("--add-no-test-page");
            if (AddShare) args.Add("--add-share");
            if (AddMode > 0) { args.Add("--add-mode"); args.Add(AddMode == 2 ? "ipp" : "tcp"); }
            if (!RelaunchAsAdmin(args))
                WizardProblem = Loc.T("L'autorisation administrateur a été refusée : l'imprimante n'a pas été installée. Cliquez à nouveau sur « Installer » et acceptez la demande de Windows, ou demandez à un administrateur.");
            return;
        }

        WizardStep = WizardInstall;
        InstallOk = null;
        IsInstalling = true;
        InstallTitle = Loc.F("Installation de « {0} »…", name);
        InstallDetail = "";
        InstallAdvice = "";
        InstallProgress = Loc.T("Préparation…");
        var request = BuildRequest(printer.Address);
        var plan = new InstallPlan { Request = request, Printer = printer, Options = _plan.Options, Driver = SelectedDriverOption, Name = name };
        var progress = new Progress<string>(m => { InstallProgress = Loc.T(m); Status = m; });
        PrinterInstallResult? result = null;
        var testPage = "";
        var testPageOk = true;
        try
        {
            if (IsDemo) result = await DemoInstallAsync(plan, progress);
            else
            {
                await RunBusyAsync(InstallTitle, async ct =>
                {
                    result = await PrinterSetup.InstallAsync(plan, Settings, progress, ct);
                    if (result.Success && AddTestPage)
                    {
                        ((IProgress<string>)progress).Report(Loc.T("Envoi de la page de test..."));
                        (testPageOk, testPage) = await PrinterSetup.PrintTestPageAsync(result.PrinterName ?? name, ct);
                    }
                });
            }
        }
        finally
        {
            IsInstalling = false;
        }

        if (result is { Success: true })
        {
            var installedName = result.PrinterName ?? name;
            InstallTitle = Loc.F("L'imprimante « {0} » est prête.", installedName);
            var lines = new List<string>
            {
                Loc.F("Vous pouvez imprimer dessus depuis n'importe quelle application ({0}).", printer.DisplayName),
                Loc.T("Elle apparaît aussi dans « Mes imprimantes », sur l'accueil."),
            };
            if (AddDefault) lines.Add(Loc.T("C'est maintenant votre imprimante par défaut."));
            if (AddTestPage)
                lines.Add(testPageOk
                    ? Loc.T("Une page de test a été envoyée : vérifiez qu'elle sort de l'imprimante.")
                    : Loc.T("La page de test n'a pas pu être envoyée") + (testPage.Length > 0 ? " (" + Loc.T(testPage) + ")" : "") + ". " + Loc.T("L'imprimante est installée ; réessayez la page de test depuis l'accueil."));
            InstallDetail = string.Join("\n", lines);
            Status = InstallTitle;
            InstallOk = true;
        }
        else
        {
            InstallTitle = Loc.T("L'imprimante n'a pas pu être installée.");
            InstallDetail = result?.Message is { Length: > 0 } m ? Loc.T(m) : Status;
            InstallAdvice = Loc.T("Que faire : vérifiez que l'imprimante est allumée et joignable, puis cliquez sur « Réessayer ». Si le problème vient du pilote, revenez en arrière et choisissez un autre pilote dans « Détails techniques » (par exemple le pilote universel de Windows, IPP). Le détail complet est dans le journal (Paramètres → À propos → Journaux).");
            InstallOk = false;
        }
        await RefreshLocalAsync();
    }

    // ------------------------------------------------------------------ reprise après élévation

    /// <summary>
    /// SpokaPrint relancé en administrateur depuis l'assistant (--add-printer …) : l'imprimante est identifiée à
    /// nouveau et l'assistant rouvert à l'étape « Vérifier », avec les réglages choisis.
    /// </summary>
    public async Task ResumeWizardAsync(string target)
    {
        _wizardOpening = true;
        try
        {
            SelectedPage = AddPage;
            ShowManual = true;
            ManualTarget = target;
            _addName = App.Argument("--add-name") ?? "";
            OnPropertyChanged(nameof(AddName));
            AddLocation = App.Argument("--add-location") ?? "";
            await PrepareAsync(null, target, keepName: true);
            AddDefault = App.HasFlag("--add-default");
            AddTestPage = !App.HasFlag("--add-no-test-page");
            AddShare = App.HasFlag("--add-share");
            if (App.Argument("--add-mode") is { } mode) AddMode = mode == "ipp" ? 2 : mode == "tcp" ? 1 : 0;
            if (WizardStep == WizardConfirm)
                WizardNotes = (Loc.T("SpokaPrint a été relancé en administrateur : vérifiez puis cliquez sur « Installer ».") + "\n" + WizardNotes).Trim();
        }
        finally
        {
            _wizardOpening = false;
        }
    }

    // ------------------------------------------------------------------ démonstration

    private static InstallPlan DemoPlan(DiscoveredPrinter printer)
    {
        var options = new List<PrinterDriverOption>
        {
            new() { Kind = PrinterDriverOptionKind.MicrosoftCatalog, Label = $"{printer.DisplayName} PCL6 (WHQL)", DriverName = $"{printer.DisplayName} PCL6", Score = 250 },
            new() { Kind = PrinterDriverOptionKind.IppClass, Label = "Microsoft IPP Class Driver", DriverName = "Microsoft IPP Class Driver", Score = 100 },
        };
        var plan = new InstallPlan { Request = new InstallRequest { Target = printer.Address }, Printer = printer, Options = options, Name = PrinterInstaller.DefaultName(printer) };
        plan.Driver = options[0];
        if (printer.InstalledAs is not null) plan.Notes.Add($"Déjà installée sur ce poste sous « {printer.InstalledAs} ».");
        return plan;
    }

    /// <summary>Installation simulée (démonstration, captures) : aucune modification du poste.</summary>
    private async Task<PrinterInstallResult> DemoInstallAsync(InstallPlan plan, IProgress<string> progress)
    {
        foreach (var step in new[] { "Téléchargement du pilote vérifié...", "Création de l'imprimante...", "Envoi de la page de test..." })
        {
            progress.Report(step);
            await Task.Delay(App.IsScreenshotMode ? 900 : 700);
        }
        var printer = plan.Printer!;
        _demoInventory ??= DemoInventory();
        _demoInventory.Queues.RemoveAll(q => q.Name.Equals(plan.Name, StringComparison.OrdinalIgnoreCase));
        if (plan.Request.SetDefault)
            for (var i = 0; i < _demoInventory.Queues.Count; i++)
                _demoInventory.Queues[i] = _demoInventory.Queues[i] with { Printer = _demoInventory.Queues[i].Printer with { IsDefault = false } };
        _demoInventory.Queues.Insert(0, new QueueInfo(new InstalledPrinter
        {
            Name = plan.Name, DriverName = plan.Driver!.DriverName ?? plan.Driver.Label, PortName = printer.Address, Location = plan.Request.Location,
            IsDefault = plan.Request.SetDefault, PortKind = InstalledPortKind.TcpIp, Host = printer.Address, Protocol = "raw", PortNumber = 9100,
        }, "prête", 0));
        return new PrinterInstallResult(true, "Imprimante installée. " + DemoNotice, plan.Name, plan.Driver.DriverName);
    }
}
