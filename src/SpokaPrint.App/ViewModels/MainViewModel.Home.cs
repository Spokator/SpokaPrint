using System.Globalization;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine.Automation;
using SpokaPrint.Engine.Discovery;

namespace SpokaPrint.App.ViewModels;

/// <summary>Page d'accueil : état du poste, dernière découverte, déploiement automatique, actions rapides.</summary>
public sealed partial class MainViewModel
{
    private void InitializeHome()
    {
        var last = IsDemo ? null : DiscoveryResult.LoadLast();
        if (last is not null) LastDiscovery = last;
    }

    private DiscoveryResult? _lastDiscovery;
    public DiscoveryResult? LastDiscovery
    {
        get => _lastDiscovery;
        private set
        {
            Set(ref _lastDiscovery, value);
            OnPropertyChanged(nameof(LastDiscoveryValue));
            OnPropertyChanged(nameof(LastDiscoveryDetail));
        }
    }
    public string LastDiscoveryValue => LastDiscovery is null ? "—" : LastDiscovery.Printers.Count.ToString(CultureInfo.CurrentCulture);
    public string LastDiscoveryDetail => LastDiscovery is null
        ? Loc.T("aucune découverte sur ce poste")
        : Loc.F("imprimante(s) le {0:g}", LastDiscovery.StartedAt);

    public string LocalCountValue => LocalInventory is null ? "…" : LocalInventory.Queues.Count.ToString(CultureInfo.CurrentCulture);
    public string LocalCountDetail => LocalInventory is null ? Loc.T("lecture en cours") : Loc.F("file(s) d'impression, dont {0} réseau", LocalInventory.NetworkCount);
    public string DefaultPrinterValue => LocalInventory?.Default?.Name ?? (LocalInventory is null ? "…" : Loc.T("aucune"));

    private string _scheduleValue = "…", _scheduleDetail = "";
    public string ScheduleValue { get => _scheduleValue; private set => Set(ref _scheduleValue, value); }
    public string ScheduleDetail { get => _scheduleDetail; private set => Set(ref _scheduleDetail, value); }

    /// <summary>Chargement de l'accueil : inventaire local et état de la tâche planifiée (lecture seule).</summary>
    public async Task RefreshHomeAsync()
    {
        Context = SpokaPilote.Core.Printers.PrinterProfileContext.Current();
        OnPropertyChanged(nameof(Context));
        OnPropertyChanged(nameof(ComputerAddresses));
        OnPropertyChanged(nameof(AdSiteLabel));
        OnPropertyChanged(nameof(OuLabel));
        await RefreshLocalAsync();
        await RefreshScheduleAsync();
    }

    private void UpdateHomeTiles()
    {
        OnPropertyChanged(nameof(LocalCountValue));
        OnPropertyChanged(nameof(LocalCountDetail));
        OnPropertyChanged(nameof(DefaultPrinterValue));
    }

    private void UpdateScheduleTile(SpokaPilote.Core.Install.MaintenanceStatus? s)
    {
        if (s is null || !s.Exists)
        {
            ScheduleValue = Loc.T("Inactif");
            ScheduleDetail = Loc.T("aucune tâche de déploiement sur ce poste");
            return;
        }
        ScheduleValue = Loc.T("Actif");
        ScheduleDetail = s.NextRun is { } next ? Loc.F("prochaine exécution : {0:g}", next) : Loc.T(s.TriggerSummary ?? "");
    }

    public string ScheduleTaskName => DeployScheduler.TaskName;
}
