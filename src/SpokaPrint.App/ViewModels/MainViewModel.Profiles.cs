using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using Microsoft.Win32;
using SpokaPilote.Core.Install;
using SpokaPilote.Core.Printers;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Automation;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Profiles;

namespace SpokaPrint.App.ViewModels;

/// <summary>
/// Page « Déployer sur plusieurs postes » : un profil est une liste d'imprimantes à installer sur plusieurs postes.
/// Une seule page, en trois sections : 1. préparer la liste (départ guidé puis éditeur), 2. vérifier et appliquer sur
/// ce poste (simulation, test pour un autre poste), 3. automatiser (tâche planifiée, commande pour tout le parc).
/// </summary>
public sealed partial class MainViewModel
{
    public ObservableCollection<ProfileGroupVM> Groups { get; } = new();
    public ObservableCollection<string> ValidationMessages { get; } = new();
    public ObservableCollection<DeployRow> DeployResults { get; } = new();
    public string[] ConnectionChoices { get; } = ProfileEntryVM.ConnectionChoices.Select(Loc.T).ToArray();
    public string[] SharedChoices { get; } = ProfileEntryVM.SharedChoices.Select(Loc.T).ToArray();

    private PrinterProfile _loaded = new();
    private bool _loading;

    private void InitializeProfiles()
    {
        NewProfileCommand = new RelayCommand(() => { if (ConfirmDiscard()) LoadDocument(new PrinterProfile { Name = Loc.T("Nouveau profil") }, null); return Task.CompletedTask; }, () => !IsBusy);
        OpenProfileCommand = new RelayCommand(OpenProfile, () => !IsBusy);
        SaveProfileCommand = new RelayCommand(() => SaveProfile(saveAs: false), () => !IsBusy);
        SaveProfileAsCommand = new RelayCommand(() => SaveProfile(saveAs: true), () => !IsBusy);
        ProfileFromThisPcCommand = new RelayCommand(ProfileFromThisPcAsync, () => !IsBusy);
        ProfileFromNetworkCommand = new RelayCommand(ProfileFromNetwork, () => !IsBusy);
        StartEmptyProfileCommand = new RelayCommand(() => { if (SelectedGroup is null) SelectedGroup = Groups[0]; return AddEntry(); }, () => !IsBusy);
        AddGroupCommand = new RelayCommand(AddGroup, () => !IsBusy);
        RemoveGroupCommand = new RelayCommand(RemoveGroup, () => !IsBusy && SelectedGroup is { IsCommon: false });
        AddEntryCommand = new RelayCommand(AddEntry, () => !IsBusy && SelectedGroup is not null);
        RemoveEntryCommand = new RelayCommand(RemoveEntry, () => !IsBusy && SelectedEntry is not null);
        SimulateCommand = new RelayCommand(() => DeployProfileAsync(dryRun: true), () => !IsBusy);
        ApplyCommand = new RelayCommand(() => DeployProfileAsync(dryRun: false), () => !IsBusy);
        TestContextCommand = new RelayCommand(TestContext, () => !IsBusy);
        BrowseSourceCommand = new RelayCommand(() => { if (BrowseProfile() is { } f) DeploySource = f; return Task.CompletedTask; });
        BrowseScheduleSourceCommand = new RelayCommand(() => { if (BrowseProfile() is { } f) ScheduleSource = f; return Task.CompletedTask; });
        EnableScheduleCommand = new RelayCommand(EnableScheduleAsync, () => !IsBusy && DeployScheduler.IsAvailable);
        DisableScheduleCommand = new RelayCommand(DisableScheduleAsync, () => !IsBusy && ScheduleExists);
        RunScheduleCommand = new RelayCommand(RunScheduleAsync, () => !IsBusy && ScheduleExists);

        if (IsDemo) LoadDocument(DemoProfile(), null);
        else LoadDocument(new PrinterProfile { Name = Loc.T("Nouveau profil") }, null);
        TestComputer = Context.ComputerName;
        TestAddresses = ComputerAddresses;
        TestSite = Context.AdSite ?? "";
        TestOu = Context.ComputerDistinguishedName ?? "";
    }

    // ------------------------------------------------------------------ document

    private string? _profilePath;
    public string? ProfilePath { get => _profilePath; private set { Set(ref _profilePath, value); OnPropertyChanged(nameof(ProfileFileLabel)); } }
    public string ProfileFileLabel => ProfilePath ?? Loc.T("profil non enregistré");

    private string _profileName = "";
    public string ProfileName { get => _profileName; set { if (Set(ref _profileName, value)) MarkDirty(); } }
    private bool _removeUnlisted;
    public bool RemoveUnlisted { get => _removeUnlisted; set { if (Set(ref _removeUnlisted, value)) MarkDirty(); } }

    private bool _dirty;
    public bool IsDirty { get => _dirty; private set { Set(ref _dirty, value); OnPropertyChanged(nameof(ProfileStateLabel)); } }
    private bool _isValid = true;
    public bool IsProfileValid { get => _isValid; private set { Set(ref _isValid, value); OnPropertyChanged(nameof(ProfileStateLabel)); } }
    public string ProfileStateLabel => (IsProfileValid ? Loc.T("✓ Profil valide") : Loc.T("✗ Profil invalide")) + (IsDirty ? " · " + Loc.T("modifications non enregistrées") : "");
    public string ProfileCountLabel => Loc.F("{0} imprimante(s) dans {1} groupe(s)", Groups.Sum(g => g.Entries.Count), Groups.Count - 1);

    private ProfileGroupVM? _selectedGroup;
    public ProfileGroupVM? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (!Set(ref _selectedGroup, value)) return;
            OnPropertyChanged(nameof(IsGroupEditable));
            SelectedEntry = value?.Entries.FirstOrDefault();
        }
    }
    public bool IsGroupEditable => SelectedGroup is { IsCommon: false };

    private ProfileEntryVM? _selectedEntry;
    public ProfileEntryVM? SelectedEntry { get => _selectedEntry; set { Set(ref _selectedEntry, value); OnPropertyChanged(nameof(HasSelectedEntry)); } }
    public bool HasSelectedEntry => SelectedEntry is not null;

    public RelayCommand NewProfileCommand { get; private set; } = null!;
    public RelayCommand OpenProfileCommand { get; private set; } = null!;
    public RelayCommand SaveProfileCommand { get; private set; } = null!;
    public RelayCommand SaveProfileAsCommand { get; private set; } = null!;
    public RelayCommand ProfileFromThisPcCommand { get; private set; } = null!;
    public RelayCommand ProfileFromNetworkCommand { get; private set; } = null!;
    public RelayCommand StartEmptyProfileCommand { get; private set; } = null!;

    /// <summary>Le profil contient au moins une imprimante (sinon : départ guidé « Comment voulez-vous commencer ? »).</summary>
    public bool HasProfileEntries => Groups.Any(g => g.Entries.Count > 0);
    public RelayCommand AddGroupCommand { get; private set; } = null!;
    public RelayCommand RemoveGroupCommand { get; private set; } = null!;
    public RelayCommand AddEntryCommand { get; private set; } = null!;
    public RelayCommand RemoveEntryCommand { get; private set; } = null!;

    private void LoadDocument(PrinterProfile profile, string? path)
    {
        _loading = true;
        _loaded = profile;
        Groups.Clear();
        var common = new ProfileGroupVM { IsCommon = true };
        foreach (var e in profile.Printers) common.Entries.Add(ProfileEntryVM.From(e));
        Groups.Add(common);
        foreach (var g in profile.Groups) Groups.Add(ProfileGroupVM.From(g));
        foreach (var g in Groups) Hook(g);
        ProfileName = profile.Name ?? "";
        RemoveUnlisted = profile.RemoveUnlisted;
        ProfilePath = path;
        SelectedGroup = Groups.FirstOrDefault(g => g.Entries.Count > 0) ?? common;
        _loading = false;
        IsDirty = false;
        Revalidate();
    }

    private void Hook(ProfileGroupVM g)
    {
        g.OnChanged = MarkDirty;
        foreach (var e in g.Entries) e.OnChanged = MarkDirty;
        g.Entries.CollectionChanged += (_, args) =>
        {
            foreach (var e in args.NewItems?.OfType<ProfileEntryVM>() ?? Enumerable.Empty<ProfileEntryVM>()) e.OnChanged = MarkDirty;
        };
    }

    private void MarkDirty()
    {
        if (_loading) return;
        IsDirty = true;
        Revalidate();
    }

    /// <summary>Profil reconstruit depuis l'éditeur (champs inconnus de l'éditeur conservés : description, origine).</summary>
    public PrinterProfile BuildProfile()
    {
        var p = new PrinterProfile
        {
            Version = _loaded.Version,
            Name = ProfileName.Trim().Length > 0 ? ProfileName.Trim() : null,
            Description = _loaded.Description,
            RemoveUnlisted = RemoveUnlisted,
            ExportedFrom = _loaded.ExportedFrom,
            ExportedAt = _loaded.ExportedAt,
        };
        foreach (var g in Groups)
        {
            if (g.IsCommon) p.Printers.AddRange(g.Entries.Select(e => e.ToEntry()));
            else p.Groups.Add(new PrinterProfileGroup { Name = g.Name.Trim(), When = g.ToCondition(), Printers = g.Entries.Select(e => e.ToEntry()).ToList() });
        }
        ProfileBuilder.Normalize(p);
        return p;
    }

    private void Revalidate()
    {
        var profile = BuildProfile();
        var v = profile.Validate();
        ValidationMessages.Clear();
        foreach (var e in v.Errors) ValidationMessages.Add("✗ " + e);
        foreach (var w in v.Warnings) ValidationMessages.Add("⚠ " + w);
        if (profile.Version == 2) ValidationMessages.Add("ℹ " + Loc.T("Critères Active Directory utilisés : profil enregistré en version 2 (les versions de SpokaPilote qui ne les connaissent pas refusent ce profil au lieu de l'appliquer partout)."));
        IsProfileValid = v.IsValid;
        OnPropertyChanged(nameof(ProfileCountLabel));
        OnPropertyChanged(nameof(HasProfileEntries));
    }

    private bool ConfirmDiscard() =>
        !IsDirty || Confirm(Loc.T("Le profil a des modifications non enregistrées. Les abandonner ?"), System.Windows.MessageBoxImage.Warning);

    private static string? BrowseProfile()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Ouvrir un profil d'imprimantes"), Filter = Loc.T("Profil d'imprimantes (*.json)|*.json|Tous les fichiers|*.*") };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    private Task OpenProfile()
    {
        if (!ConfirmDiscard() || BrowseProfile() is not { } file) return Task.CompletedTask;
        try
        {
            LoadDocument(ProfileBuilder.Load(file), file);
            DeploySource = file;
            Status = Loc.F("Profil ouvert : {0}", file);
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Status = Loc.T("Profil illisible : ") + ex.Message;
        }
        return Task.CompletedTask;
    }

    private Task SaveProfile(bool saveAs)
    {
        var profile = BuildProfile();
        var v = profile.Validate();
        if (!v.IsValid)
        {
            Status = Loc.T("Profil invalide, non enregistré : corrigez les erreurs signalées.");
            return Task.CompletedTask;
        }
        var path = ProfilePath;
        if (saveAs || path is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = Loc.T("Enregistrer le profil d'imprimantes"),
                FileName = string.Join("_", (ProfileName.Trim().Length > 0 ? ProfileName.Trim() : "imprimantes").Split(Path.GetInvalidFileNameChars())) + ".json",
                Filter = Loc.T("Profil d'imprimantes (*.json)|*.json"),
            };
            if (dialog.ShowDialog() != true) return Task.CompletedTask;
            path = dialog.FileName;
        }
        try
        {
            ProfileBuilder.Save(profile, path);
            _loaded = profile;
            ProfilePath = path;
            IsDirty = false;
            DeploySource = path;
            Status = Loc.F("Profil enregistré : {0}", path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException)
        {
            Status = Loc.T("Enregistrement impossible : ") + ex.Message;
        }
        return Task.CompletedTask;
    }

    private async Task ProfileFromThisPcAsync()
    {
        if (!ConfirmDiscard()) return;
        await RunBusyAsync(Loc.T("Lecture des imprimantes de ce poste..."), async _ =>
        {
            var (profile, skipped) = await Task.Run(ProfileBuilder.FromThisPc);
            LoadDocument(profile, null);
            IsDirty = true;
            Status = Loc.F("{0} imprimante(s) réseau reprise(s) de ce poste ; {1} ignorée(s) (locales, virtuelles ou WSD).", profile.Printers.Count, skipped.Count);
        });
    }

    /// <summary>
    /// « À partir des imprimantes du réseau » : ajoute les imprimantes trouvées par la dernière recherche ; sans
    /// recherche, ouvre « Imprimantes du réseau » et la lance.
    /// </summary>
    private Task ProfileFromNetwork()
    {
        if (Discovered.Count > 0) return AddDiscoveredToProfile();
        SelectedPage = NetworkPage;
        Status = Loc.T("Recherchez d'abord les imprimantes, puis cliquez sur « Ajouter au profil ».");
        if (DiscoverCommand.CanExecute(null)) DiscoverCommand.Execute(null);
        return Task.CompletedTask;
    }

    /// <summary>Ajoute des imprimantes découvertes au groupe sélectionné (ou aux imprimantes communes).</summary>
    private (int Added, int Skipped) AddToProfile(IEnumerable<NetworkPrinter> printers)
    {
        var group = SelectedGroup ?? Groups[0];
        var temp = new PrinterProfile();
        foreach (var g in Groups) foreach (var e in g.Entries) temp.Printers.Add(e.ToEntry());
        var before = temp.Printers.Count;
        var (added, skipped) = ProfileBuilder.AddDiscovered(temp, printers);
        foreach (var e in temp.Printers.Skip(before)) group.Entries.Add(ProfileEntryVM.From(e));
        SelectedGroup = group;
        SelectedEntry = group.Entries.LastOrDefault();
        MarkDirty();
        return (added, skipped.Count);
    }

    private Task AddGroup()
    {
        var g = new ProfileGroupVM { Name = Loc.F("Site {0}", Groups.Count) };
        Hook(g);
        Groups.Add(g);
        SelectedGroup = g;
        MarkDirty();
        return Task.CompletedTask;
    }

    private Task RemoveGroup()
    {
        if (SelectedGroup is not { IsCommon: false } g) return Task.CompletedTask;
        if (g.Entries.Count > 0 && !Confirm(Loc.F("Supprimer le groupe « {0} » et ses {1} imprimante(s) ?", g.DisplayName, g.Entries.Count))) return Task.CompletedTask;
        Groups.Remove(g);
        SelectedGroup = Groups[0];
        MarkDirty();
        return Task.CompletedTask;
    }

    private Task AddEntry()
    {
        if (SelectedGroup is not { } g) return Task.CompletedTask;
        var e = new ProfileEntryVM { Name = Loc.T("Nouvelle imprimante"), OnChanged = MarkDirty };
        g.Entries.Add(e);
        SelectedEntry = e;
        MarkDirty();
        return Task.CompletedTask;
    }

    private Task RemoveEntry()
    {
        if (SelectedGroup is not { } g || SelectedEntry is not { } e) return Task.CompletedTask;
        var index = g.Entries.IndexOf(e);
        g.Entries.Remove(e);
        SelectedEntry = g.Entries.Count == 0 ? null : g.Entries[Math.Clamp(index, 0, g.Entries.Count - 1)];
        MarkDirty();
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ simulation, application, test

    private string _deploySource = "";
    /// <summary>Vide : profil ouvert dans l'éditeur ; sinon fichier, partage, URL HTTPS ou « console ».</summary>
    public string DeploySource { get => _deploySource; set => Set(ref _deploySource, value); }
    private bool _useEditorProfile = true;
    public bool UseEditorProfile { get => _useEditorProfile; set { if (Set(ref _useEditorProfile, value)) OnPropertyChanged(nameof(UseSourceProfile)); } }
    public bool UseSourceProfile { get => !UseEditorProfile; set => UseEditorProfile = !value; }
    private bool _deployRemoveUnlisted;
    public bool DeployRemoveUnlisted { get => _deployRemoveUnlisted; set => Set(ref _deployRemoveUnlisted, value); }
    private string _deploySummary = "";
    public string DeploySummary { get => _deploySummary; private set => Set(ref _deploySummary, value); }

    private string _testComputer = "", _testAddresses = "", _testSite = "", _testOu = "", _testResult = "";
    public string TestComputer { get => _testComputer; set => Set(ref _testComputer, value); }
    public string TestAddresses { get => _testAddresses; set => Set(ref _testAddresses, value); }
    public string TestSite { get => _testSite; set => Set(ref _testSite, value); }
    public string TestOu { get => _testOu; set => Set(ref _testOu, value); }
    public string TestResult { get => _testResult; private set => Set(ref _testResult, value); }

    public RelayCommand SimulateCommand { get; private set; } = null!;
    public RelayCommand ApplyCommand { get; private set; } = null!;
    public RelayCommand TestContextCommand { get; private set; } = null!;
    public RelayCommand BrowseSourceCommand { get; private set; } = null!;

    private async Task DeployProfileAsync(bool dryRun)
    {
        if (!dryRun && !EnsureAdmin("L'application d'un profil")) return;
        PrinterProfile? profile = null;
        if (UseEditorProfile)
        {
            profile = BuildProfile();
            if (!profile.Validate().IsValid) { DeploySummary = Loc.T("Profil invalide : corrigez les erreurs signalées dans la section 1."); ShowSection(DeployPage, "DeployPrepare"); return; }
        }
        else if (DeploySource.Trim().Length == 0 && string.IsNullOrWhiteSpace(Settings.ServerUrl))
        {
            DeploySummary = Loc.T("Indiquez un fichier, un partage ou une URL HTTPS (ou configurez la console centrale dans les paramètres).");
            return;
        }
        if (!dryRun && !Confirm(Loc.T("Appliquer le profil à ce poste ?\n\nLes imprimantes applicables sont créées ou corrigées") +
                                (DeployRemoveUnlisted || profile?.RemoveUnlisted == true ? Loc.T(", et les imprimantes réseau non listées sont RETIRÉES") : "") + ".",
                System.Windows.MessageBoxImage.Warning)) return;

        await RunBusyAsync(dryRun ? Loc.T("Simulation du déploiement...") : Loc.T("Déploiement du profil..."), async ct =>
        {
            var outcome = await DeploymentRunner.RunAsync(new DeploymentOptions
            {
                Profile = profile,
                Source = UseEditorProfile ? null : DeploySource.Trim(),
                DryRun = dryRun,
                RemoveUnlisted = DeployRemoveUnlisted,
            }, Settings, StatusProgress(), ct);
            DeployResults.Clear();
            foreach (var item in outcome.Report?.Items ?? new()) DeployResults.Add(new DeployRow(item));
            var errors = outcome.Validation is { IsValid: false } v ? "\n" + string.Join("\n", v.Errors.Select(e => "✗ " + e)) : "";
            DeploySummary = (dryRun ? Loc.T("SIMULATION — ") : "") + Summarize(outcome) + errors +
                            (outcome.RebootRequired ? "\n" + Loc.T("Windows demande un redémarrage.") : "");
            Status = outcome.ExitCode switch
            {
                ExitCodes.Ok or ExitCodes.RebootRequired => dryRun ? Loc.T("Simulation terminée.") : Loc.T("Profil appliqué."),
                ExitCodes.Partial => Loc.T("Profil appliqué avec des échecs."),
                _ => Loc.T("Déploiement impossible."),
            };
            if (!dryRun) await RefreshLocalAsync();
        });
    }

    /// <summary>Résumé traduit : « 2 créée · 5 à jour · 1 non applicable(s) ».</summary>
    private static string Summarize(DeploymentOutcome o)
    {
        if (o.Report is not { } r || o.Error is not null || o.NoProfile || o.Validation is { IsValid: false }) return o.Summary;
        if (r.Items.Count == 0) return Loc.F("Aucune imprimante applicable à ce poste ({0} non applicable(s)).", r.NotApplicable);
        var parts = r.Items.GroupBy(i => i.StatusLabel).Select(g => $"{g.Count()} {Loc.T(g.Key)}").ToList();
        if (r.NotApplicable > 0) parts.Add(Loc.F("{0} non applicable(s)", r.NotApplicable));
        return string.Join(" · ", parts);
    }

    /// <summary>Imprimantes qui s'appliqueraient à un poste décrit (nom, adresses, site AD, OU) : aucune action.</summary>
    private Task TestContext()
    {
        var profile = BuildProfile();
        var addresses = new List<IPAddress>();
        foreach (var part in TestAddresses.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (!IPAddress.TryParse(part.Trim(), out var ip)) { TestResult = Loc.F("Adresse « {0} » invalide.", part.Trim()); return Task.CompletedTask; }
            addresses.Add(ip);
        }
        var context = new PrinterProfileContext
        {
            ComputerName = TestComputer.Trim().Length > 0 ? TestComputer.Trim() : Context.ComputerName,
            Addresses = addresses,
            AdSite = TestSite.Trim().Length > 0 ? TestSite.Trim() : null,
            ComputerDistinguishedName = TestOu.Trim().Length > 0 ? TestOu.Trim() : null,
        };
        var applicable = profile.ApplicableEntries(context);
        var total = profile.AllEntries().Count();
        TestResult = Loc.F("{0} imprimante(s) sur {1} pour ce poste :", applicable.Count, total) + "\n" +
                     string.Join("\n", applicable.Select(e => $"✓ {e.EffectiveName} — {(e.IsConnection ? Loc.T("connexion partagée") : PrinterDeployPlanner.DescribeTarget(e))}{(e.SetDefault ? " ★" : "")}"));
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ automatisation (tâche planifiée)

    private bool _scheduleLoaded, _scheduleExists;
    public bool ScheduleExists { get => _scheduleExists; private set => Set(ref _scheduleExists, value); }
    private string _scheduleSource = "", _scheduleDaily = "07:30", _scheduleRandom = "30", _scheduleReports = "", _scheduleStatus = "";
    private bool _scheduleStartup = true, _scheduleLogon, _scheduleDailyEnabled, _scheduleRemove;
    public string ScheduleSource { get => _scheduleSource; set { if (Set(ref _scheduleSource, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public bool ScheduleAtStartup { get => _scheduleStartup; set { if (Set(ref _scheduleStartup, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public bool ScheduleAtLogon { get => _scheduleLogon; set { if (Set(ref _scheduleLogon, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public bool ScheduleDailyEnabled { get => _scheduleDailyEnabled; set { if (Set(ref _scheduleDailyEnabled, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public string ScheduleDaily { get => _scheduleDaily; set { if (Set(ref _scheduleDaily, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public string ScheduleRandomDelay { get => _scheduleRandom; set { if (Set(ref _scheduleRandom, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public bool ScheduleRemoveUnlisted { get => _scheduleRemove; set { if (Set(ref _scheduleRemove, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public string ScheduleReportFolder { get => _scheduleReports; set { if (Set(ref _scheduleReports, value)) OnPropertyChanged(nameof(ScheduleCommandLine)); } }
    public string ScheduleStatus { get => _scheduleStatus; private set => Set(ref _scheduleStatus, value); }

    public RelayCommand BrowseScheduleSourceCommand { get; private set; } = null!;
    public RelayCommand EnableScheduleCommand { get; private set; } = null!;
    public RelayCommand DisableScheduleCommand { get; private set; } = null!;
    public RelayCommand RunScheduleCommand { get; private set; } = null!;

    /// <summary>Commande équivalente, à déployer par GPO, Intune ou un outil RMM.</summary>
    public string ScheduleCommandLine
    {
        get
        {
            var args = new List<string> { "spokaprint", "schedule", "enable", "--profile", ScheduleSource.Trim().Length > 0 ? ScheduleSource.Trim() : "<profil>" };
            if (ScheduleAtStartup) args.Add("--at-startup");
            if (ScheduleAtLogon) args.Add("--at-logon");
            if (ScheduleDailyEnabled) { args.Add("--daily"); args.Add(ScheduleDaily.Trim()); args.Add("--random-delay"); args.Add(ScheduleRandomDelay.Trim()); }
            if (ScheduleRemoveUnlisted) args.Add("--remove-unlisted");
            if (ScheduleReportFolder.Trim().Length > 0) { args.Add("--report-dir"); args.Add(ScheduleReportFolder.Trim()); }
            return MaintenanceScheduler.JoinArguments(args);
        }
    }

    private DeployScheduleOptions? BuildScheduleOptions(out string? error)
    {
        error = null;
        TimeSpan? daily = null;
        if (ScheduleDailyEnabled)
        {
            daily = MaintenanceScheduler.ParseTime(ScheduleDaily);
            if (daily is null) { error = Loc.T("Heure invalide (format attendu : 07:30)."); return null; }
        }
        if (!int.TryParse(ScheduleRandomDelay, out var random) || random is < 0 or > 240) { error = Loc.T("Délai aléatoire : de 0 à 240 minutes."); return null; }
        var options = new DeployScheduleOptions
        {
            ProfileSource = ScheduleSource.Trim(),
            AtStartup = ScheduleAtStartup,
            AtLogon = ScheduleAtLogon,
            DailyAt = daily,
            RandomDelay = TimeSpan.FromMinutes(random),
            RemoveUnlisted = ScheduleRemoveUnlisted,
            ReportFolder = ScheduleReportFolder.Trim().Length > 0 ? ScheduleReportFolder.Trim() : null,
        };
        error = DeployScheduler.Validate(options);
        return error is null ? options : null;
    }

    private static string CliPath => Path.Combine(AppContext.BaseDirectory, SpokaPrintProduct.CliExecutable);

    public async Task RefreshScheduleAsync()
    {
        _scheduleLoaded = true;
        try
        {
            var s = await DeployScheduler.StatusAsync();
            ScheduleExists = s.Exists;
            UpdateScheduleTile(s);
            ScheduleStatus = !s.Exists
                ? (DeployScheduler.IsAvailable ? Loc.T("Déploiement automatique désactivé sur ce poste.") : Loc.T("Indisponible dans l'édition Microsoft Store."))
                : Loc.F("Actif — {0}", s.TriggerSummary) + "\n" +
                  Loc.F("Prochaine exécution : {0} · dernière : {1}",
                      s.NextRun is { } n ? n.ToString("g") : "—",
                      s.LastRun is { } l ? $"{l:g} ({Loc.T(MaintenanceScheduler.ResultLabel(s.LastResult))})" : Loc.T("jamais")) +
                  "\n" + s.Command + " " + s.Arguments;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ScheduleStatus = Loc.T("État indisponible : ") + ex.Message;
            UpdateScheduleTile(null);
        }
    }

    private async Task EnableScheduleAsync()
    {
        if (!DeployScheduler.IsAvailable) { ScheduleStatus = "✗ " + Loc.T(StoreEdition.ScheduleUnavailable); return; }
        var options = BuildScheduleOptions(out var error);
        if (options is null) { ScheduleStatus = "✗ " + Loc.T(error!); return; }
        if (DeployScheduler.ValidateExecutable(CliPath) is { } problem) { ScheduleStatus = "✗ " + problem; return; }
        if (!EnsureAdmin("La création de la tâche planifiée")) return;
        await RunBusyAsync(Loc.T("Création de la tâche planifiée..."), async ct =>
        {
            var (_, message) = await DeployScheduler.EnableAsync(options, CliPath, ct);
            Status = message;
            await RefreshScheduleAsync();
        });
    }

    private async Task DisableScheduleAsync()
    {
        if (!EnsureAdmin("La suppression de la tâche planifiée")) return;
        if (!Confirm(Loc.T("Supprimer la tâche de déploiement automatique de ce poste ?"))) return;
        await RunBusyAsync(Loc.T("Suppression de la tâche planifiée..."), async ct =>
        {
            var (_, message) = await DeployScheduler.DisableAsync(ct);
            Status = message;
            await RefreshScheduleAsync();
        });
    }

    private async Task RunScheduleAsync()
    {
        if (!EnsureAdmin("Le lancement de la tâche planifiée")) return;
        await RunBusyAsync(Loc.T("Lancement de la tâche planifiée..."), async ct =>
        {
            var (_, message) = await DeployScheduler.RunNowAsync(ct);
            Status = message;
            await RefreshScheduleAsync();
        });
    }

    // ------------------------------------------------------------------ démonstration

    /// <summary>Mode capture : profil vide (départ guidé), puis profil d'exemple (démonstration) ou liste commencée.</summary>
    public void PrepareCaptureProfile(bool empty)
    {
        if (empty) LoadDocument(new PrinterProfile { Name = Loc.T("Nouveau profil") }, null);
        else if (IsDemo) LoadDocument(DemoProfile(), null);
        else if (StartEmptyProfileCommand.CanExecute(null)) StartEmptyProfileCommand.Execute(null);
    }

    private static PrinterProfile DemoProfile() => new()
    {
        Name = "Imprimantes du groupe (démonstration)",
        Printers =
        {
            new PrinterProfileEntry { Name = "Direction", Address = "imp-direction.demo.example", DriverName = "HP Universal Printing PCL 6",
                When = new PrinterProfileCondition { ComputerNames = new() { "DIR-*" } } },
        },
        Groups =
        {
            new PrinterProfileGroup
            {
                Name = "Paris", When = new PrinterProfileCondition { Subnets = new() { "192.0.2.0/24" } },
                Printers =
                {
                    new PrinterProfileEntry { Name = "Paris - Accueil", Address = "192.0.2.21", Model = "KYOCERA TASKalfa 3253ci", Location = "Paris — RDC, accueil", SetDefault = true },
                    new PrinterProfileEntry { Name = "Paris - Compta", Address = "192.0.2.22", Model = "HP LaserJet Enterprise M507",
                        When = new PrinterProfileCondition { ComputerNames = new() { "COMPTA-*" } } },
                },
            },
            new PrinterProfileGroup
            {
                Name = "Lyon", When = new PrinterProfileCondition { AdSites = new() { "LYON*" } },
                Printers = { new PrinterProfileEntry { Name = "Lyon - Accueil", Address = "imp-lyon.demo.example", Model = "Xerox VersaLink C405" } },
            },
            new PrinterProfileGroup
            {
                Name = "Nantes", When = new PrinterProfileCondition { OrganizationalUnits = new() { "OU=Nantes,DC=demo,DC=example" } },
                Printers = { new PrinterProfileEntry { Name = "Nantes - Atelier", Address = "198.51.100.40", IppOnly = true } },
            },
        },
    };
}
