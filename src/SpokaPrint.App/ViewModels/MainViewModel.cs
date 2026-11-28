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
/// Chaque page a son fichier (MainViewModel.Home.cs, .Discovery.cs, .LocalPrinters.cs, .Profiles.cs, .Settings.cs).
/// </summary>
public sealed partial class MainViewModel : ObservableObject
{
    public const int HomePage = 0, DiscoveryPage = 1, LocalPage = 2, ProfilesPage = 3, SettingsPage = 4;

    private CancellationTokenSource? _cts;

    public MainViewModel()
    {
        Settings = SpokaPilote.Core.Infrastructure.Settings.Load();
        PrintSettings = Engine.PrintSettings.Load();
        IsAdmin = Elevation.IsAdministrator();
        IsDemo = App.HasFlag("--demo");
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        RelaunchAsAdminCommand = new RelayCommand(RelaunchAsAdmin, () => !IsAdmin);
        NavigateCommand = new RelayCommand(p => { if (int.TryParse(p?.ToString(), out var i)) SelectedPage = i; return Task.CompletedTask; });
        OpenUrlCommand = new RelayCommand(p => { if (p is string url) OpenPath(url); return Task.CompletedTask; });
        InitializeHome();
        InitializeDiscovery();
        InitializeLocalPrinters();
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
    public string AdminLabel => IsAdmin ? Loc.T("Administrateur") : Loc.T("Lecture et simulation");
    public ObservableCollection<string> Warnings { get; } = new();

    // ------------------------------------------------------------------ navigation

    private int _selectedPage;
    public int SelectedPage
    {
        get => _selectedPage;
        set
        {
            if (!Set(ref _selectedPage, value)) return;
            PageChanged(value);
        }
    }

    public RelayCommand NavigateCommand { get; }
    public RelayCommand OpenUrlCommand { get; }

    private void PageChanged(int page)
    {
        if (page == LocalPage && LocalInventory is null && !IsBusy) _ = RefreshLocalAsync();
        if (page == ProfilesPage && !_scheduleLoaded) _ = RefreshScheduleAsync();
    }

    /// <summary>F5 : actualise la page affichée.</summary>
    public void RefreshCurrentPage()
    {
        switch (SelectedPage)
        {
            case HomePage: _ = RefreshHomeAsync(); break;
            case DiscoveryPage: if (DiscoverCommand.CanExecute(null)) DiscoverCommand.Execute(null); break;
            case LocalPage: if (RefreshLocalCommand.CanExecute(null)) RefreshLocalCommand.Execute(null); break;
            case ProfilesPage: _ = RefreshScheduleAsync(); break;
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

    /// <summary>Action réservée aux administrateurs : propose de relancer SpokaPrint avec élévation.</summary>
    private bool EnsureAdmin(string action)
    {
        if (IsAdmin) return true;
        if (App.IsScreenshotMode) return false;
        if (MessageBox.Show(Loc.F("{0} nécessite les droits administrateur.\n\nRelancer SpokaPrint en administrateur ?", Loc.T(action)),
                "SpokaPrint", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
            RelaunchAsAdmin();
        return false;
    }

    private static bool Confirm(string message, MessageBoxImage image = MessageBoxImage.Question) =>
        !App.IsScreenshotMode && MessageBox.Show(message, "SpokaPrint", MessageBoxButton.YesNo, image, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void RelaunchAsAdmin()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // élévation refusée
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
    public string UpdateLabel => AvailableUpdate is null ? "" : Loc.F("SpokaPrint {0} est disponible.", AvailableUpdate.Version.ToString(3));

    private string _updateStatus = "";
    public string UpdateStatus { get => _updateStatus; private set => Set(ref _updateStatus, value); }

    /// <summary>Vérification discrète au démarrage (Releases de github.com/Spokator/SpokaPrint uniquement).</summary>
    public async Task CheckForUpdateAsync(bool manual = false)
    {
        try
        {
            AvailableUpdate = await UpdateChecker.CheckAsync(SpokaPrintProduct.Version, SpokaPrintProduct.Repository);
            UpdateStatus = AvailableUpdate is null ? Loc.T("SpokaPrint est à jour.") : UpdateLabel;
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
        if (AvailableUpdate is not { } update) return;
        if (!EnsureAdmin("La mise à jour de SpokaPrint")) return;
        await RunBusyAsync(Loc.F("Téléchargement de SpokaPrint {0}...", update.Version.ToString(3)), async ct =>
        {
            var file = await UpdateChecker.DownloadAsync(update, null, ct);
            Status = Loc.T("Installation de la mise à jour...");
            UpdateChecker.LaunchInstaller(update, file, relaunch: true);
        });
    }
}
