using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Input;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Online;
using SpokaPilote.Core.Printers;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine;

namespace SpokaPrint.App.ViewModels;

/// <summary>
/// Fenêtre principale : navigation, état global (occupé, progression, annulation), droits, mise à jour.
/// Chaque page a son fichier : MainViewModel.Home.cs (accueil, mes imprimantes), .AddWizard.cs (assistant « Ajouter
/// une imprimante »), .Discovery.cs (imprimantes du réseau), .Profiles.cs (déployer sur plusieurs postes),
/// .LocalPrinters.cs et .Settings.cs (paramètres, informations sur ce poste, nettoyage).
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>Pages, dans l'ordre de la navigation (Ctrl+1 à Ctrl+5).</summary>
    public const int HomePage = 0, AddPage = 1, NetworkPage = 2, DeployPage = 3, SettingsPage = 4;

    private CancellationTokenSource? _cts;

    public MainViewModel()
    {
        Settings = SpokaPilote.Core.Infrastructure.Settings.Load();
        PrintSettings = Engine.PrintSettings.Load();
        IsAdmin = Elevation.IsAdministrator();
        IsDemo = App.HasFlag("--demo");
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        RelaunchAsAdminCommand = new RelayCommand(() => RelaunchAsAdmin(), () => !IsAdmin);
        NavigateCommand = new RelayCommand(p => { if (int.TryParse(p?.ToString(), out var i)) SelectedPage = i; return Task.CompletedTask; });
        OpenUrlCommand = new RelayCommand(p => { if (p is string url) OpenPath(url); return Task.CompletedTask; });
        OpenHelpCommand = new RelayCommand(() => OpenPath(SpokaPrintProduct.DocumentationUrl));
        // « 4:SettingsCleanup » : page 4, section SettingsCleanup.
        ShowSectionCommand = new RelayCommand(p =>
        {
            var parts = (p?.ToString() ?? "").Split(':', 2);
            if (parts.Length == 2 && int.TryParse(parts[0], out var page)) ShowSection(page, parts[1]);
            return Task.CompletedTask;
        });
        InitializeHome();
        InitializeDiscovery();
        InitializeLocalPrinters();
        InitializeWizard();
        InitializeProfiles();
        InitializeSettings();
        Log.Subscribe(e =>
        {
            if (e.Level < SpokaPilote.Core.Infrastructure.LogLevel.Warning) return;
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                Warnings.Insert(0, $"{e.Timestamp:HH:mm:ss} {e.Message}");
                while (Warnings.Count > 50) Warnings.RemoveAt(Warnings.Count - 1);
            });
        });
    }

    public Settings Settings { get; }
    public PrintSettings PrintSettings { get; }
    public bool IsAdmin { get; }
    public bool IsNotAdmin => !IsAdmin;
    /// <summary>Mode démonstration (--demo) : données d'exemple fictives, pour les captures et la formation.</summary>
    public bool IsDemo { get; }
    public string VersionLabel => SpokaPrintProduct.VersionLabel;
    public string AdminLabel => IsAdmin ? Loc.T("Administrateur") : Loc.T("Sans droits administrateur");
    public ObservableCollection<string> Warnings { get; } = new();

    // ------------------------------------------------------------------ navigation

    private int _selectedPage;
    public int SelectedPage
    {
        get => _selectedPage;
        set
        {
            var previous = _selectedPage;
            if (!Set(ref _selectedPage, value)) return;
            PageChanged(previous, value);
        }
    }

    public RelayCommand NavigateCommand { get; }
    public RelayCommand OpenUrlCommand { get; }
    public RelayCommand OpenHelpCommand { get; }
    public RelayCommand ShowSectionCommand { get; }

    /// <summary>Demande à la vue d'afficher une section d'une page (nom de l'élément : « DeployVerify »…).</summary>
    public event Action<string>? SectionRequested;
    public void ShowSection(int page, string section)
    {
        SelectedPage = page;
        SectionRequested?.Invoke(section);
    }

    private void PageChanged(int previous, int page)
    {
        if (page == DeployPage && !_scheduleLoaded) _ = RefreshScheduleAsync();
        // L'assistant démarre seul (recherche automatique) quand on y arrive depuis une autre page.
        if (page == AddPage && previous != AddPage && !_wizardOpening) StartWizard();
    }

    /// <summary>F5 : actualise la page affichée.</summary>
    public void RefreshCurrentPage()
    {
        switch (SelectedPage)
        {
            case HomePage: _ = RefreshHomeAsync(); break;
            case AddPage: if (WizardStep == 0 && WizardSearchCommand.CanExecute(null)) WizardSearchCommand.Execute(null); break;
            case NetworkPage: if (DiscoverCommand.CanExecute(null)) DiscoverCommand.Execute(null); break;
            case DeployPage: _ = RefreshScheduleAsync(); break;
            case SettingsPage: if (RefreshLocalCommand.CanExecute(null)) RefreshLocalCommand.Execute(null); break;
        }
    }

    // ------------------------------------------------------------------ état global

    private bool _isBusy;
    public bool IsBusy { get => _isBusy; private set { if (Set(ref _isBusy, value)) OnPropertyChanged(nameof(IsIdle)); } }
    public bool IsIdle => !IsBusy;

    private string _status = Loc.T("Prêt.");
    public string Status { get => _status; set => Set(ref _status, value); }

    public RelayCommand CancelCommand { get; }
    public RelayCommand RelaunchAsAdminCommand { get; }

    /// <summary>Exécute une opération longue : état occupé, annulation, erreurs affichées dans la barre d'état.</summary>
    private async Task RunBusyAsync(string message, Func<CancellationToken, Task> work)
    {
        if (IsBusy) return;
        IsBusy = true;
        Status = message;
        _cts = new CancellationTokenSource();
        try
        {
            await work(_cts.Token);
        }
        catch (OperationCanceledException)
        {
            Status = Loc.T("Opération annulée.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Error("Opération de l'interface échouée", ex);
            Status = Loc.T("Erreur : ") + ex.Message;
        }
        finally
        {
            IsBusy = false;
            _cts.Dispose();
            _cts = null;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private IProgress<string> StatusProgress() => new Progress<string>(m => Status = m);

    /// <summary>
    /// Action réservée aux administrateurs : explique pourquoi et propose de relancer SpokaPrint avec élévation.
    /// En mode démonstration, aucune action ne modifie le poste (même en administrateur) : false, avec un message ;
    /// les actions simulées en démonstration le font avant d'appeler cette méthode.
    /// </summary>
    private bool EnsureAdmin(string action)
    {
        if (IsDemo) { Status = DemoNotice; return false; }
        if (IsAdmin) return true;
        if (App.IsScreenshotMode) return false;
        if (MessageBox.Show(Loc.F("{0} demande les droits administrateur.\n\nSpokaPrint va se relancer et Windows vous demandera l'autorisation. Continuer ?", Loc.T(action)),
                "SpokaPrint", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            RelaunchAsAdmin();
        return false;
    }

    private static bool Confirm(string message, MessageBoxImage image = MessageBoxImage.Question) =>
        !App.IsScreenshotMode && MessageBox.Show(message, "SpokaPrint", MessageBoxButton.YesNo, image, MessageBoxResult.No) == MessageBoxResult.Yes;

    /// <summary>Message affiché à la place d'une modification du poste en mode démonstration.</summary>
    private string DemoNotice => Loc.T("Mode démonstration : rien n'a été modifié sur ce poste.");

    /// <summary>
    /// Relance SpokaPrint en administrateur (Windows demande l'autorisation). <paramref name="arguments"/> permet de
    /// reprendre là où l'utilisateur en était (assistant « Ajouter une imprimante »). false si l'élévation est refusée.
    /// </summary>
    private bool RelaunchAsAdmin(IEnumerable<string>? arguments = null)
    {
        if (App.IsScreenshotMode) return false;
        try
        {
            var args = (arguments ?? Enumerable.Empty<string>()).ToList();
            if (Loc.Language is { } lang && App.Argument("--lang") is not null) { args.Add("--lang"); args.Add(lang); }
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = SpokaPilote.Core.Install.MaintenanceScheduler.JoinArguments(args),
            });
            Application.Current.Shutdown();
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // élévation refusée par l'utilisateur
            Status = Loc.T("Autorisation administrateur refusée : rien n'a été modifié.");
            return false;
        }
    }

    public static void OpenPath(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            Log.Warn($"Ouverture impossible : {path} ({ex.Message})");
        }
    }

    // ------------------------------------------------------------------ poste

    public string ComputerName => Context.ComputerName;
    public PrinterProfileContext Context { get; private set; } = PrinterProfileContext.Current();
    public string ComputerAddresses => string.Join(", ", Context.Addresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork));
    public string AdSiteLabel => Context.AdSite ?? Loc.T("non renseigné (poste hors domaine ?)");
    public string OuLabel => Context.ComputerDistinguishedName ?? Loc.T("non renseignée");
    public string DataLocation => AppPaths.Layout.Mode == DataLocationMode.Override
        ? $"{AppPaths.Root} ({SpokaPrintProduct.HomeVariable})"
        : AppPaths.Root;

    // ------------------------------------------------------------------ mise à jour de SpokaPrint

    private UpdateInfo? _update;
    public UpdateInfo? AvailableUpdate
    {
        get => _update;
        private set { Set(ref _update, value); OnPropertyChanged(nameof(HasUpdate)); OnPropertyChanged(nameof(UpdateLabel)); }
    }
    public bool HasUpdate => AvailableUpdate is not null;

    /// <summary>Édition Microsoft Store (paquet MSIX) : mises à jour par le Store, pas de tâche planifiée SYSTEM.</summary>
    public bool IsStoreEdition => StoreEdition.IsStoreEdition;
    public bool IsClassicEdition => !IsStoreEdition;
    public string EditionLabel => IsStoreEdition ? Loc.T("Édition Microsoft Store") : Loc.T("Édition classique");
    public string StoreUpdateMessage => Loc.T(StoreEdition.UpdateMessage);
    public string StoreScheduleMessage => Loc.T(StoreEdition.ScheduleUnavailable);

    private RelayCommand? _openStore, _openClassicInstaller;
    public RelayCommand OpenStoreCommand => _openStore ??= new RelayCommand(() => OpenPath(StoreEdition.StoreLink));
    public RelayCommand OpenClassicInstallerCommand => _openClassicInstaller ??= new RelayCommand(() => OpenPath(StoreEdition.ClassicInstallerUrl));
    public string UpdateLabel => AvailableUpdate is null ? "" : Loc.F("SpokaPrint {0} est disponible.", AvailableUpdate.Version.ToString(3));

    private string _updateStatus = "";
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }

    /// <summary>Vérification discrète au démarrage (Releases de github.com/Spokator/SpokaPrint uniquement).</summary>
    public async Task CheckForUpdateAsync(bool manual = false)
    {
        if (IsStoreEdition)
        {
            // Le Microsoft Store met SpokaPrint à jour : aucune requête vers GitHub, aucun installeur téléchargé.
            AvailableUpdate = null;
            UpdateStatus = StoreUpdateMessage;
            return;
        }
        try
        {
            // Moteur 4.2 : source configurée (GitHub, console ou partage interne), intervalle et étalement respectés au
            // démarrage (pas de requête GitHub à chaque lancement sur un grand parc), empreinte vérifiable exigée.
            var result = await UpdateChecker.CheckForUpdatesAsync(SpokaPrintProduct.Version, automatic: !manual);
            AvailableUpdate = result.Blocked ? null : result.Update;
            UpdateStatus = AvailableUpdate is not null ? UpdateLabel
                : result.Status == UpdateCheckStatus.UpToDate ? Loc.T("SpokaPrint est à jour.")
                : manual ? result.Message : UpdateStatus;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or IOException)
        {
            if (manual) UpdateStatus = Loc.T("Vérification impossible : ") + ex.Message;
            Log.Debug($"Vérification des mises à jour impossible : {ex.Message}");
        }
    }

    private RelayCommand? _checkUpdate, _installUpdate;
    public RelayCommand CheckUpdateCommand => _checkUpdate ??= new RelayCommand(() => CheckForUpdateAsync(manual: true), () => !IsBusy);
    public RelayCommand InstallUpdateCommand => _installUpdate ??= new RelayCommand(InstallUpdateAsync, () => !IsBusy && HasUpdate);

    private async Task InstallUpdateAsync()
    {
        if (IsStoreEdition || AvailableUpdate is not { } update) return;
        if (!EnsureAdmin("La mise à jour de SpokaPrint")) return;
        await RunBusyAsync(Loc.F("Téléchargement de SpokaPrint {0}...", update.Version.ToString(3)), async ct =>
        {
            var file = await UpdateChecker.DownloadAsync(update, null, ct);
            Status = Loc.T("Installation de la mise à jour...");
            UpdateChecker.LaunchInstaller(update, file, relaunch: true);
        });
    }
}
