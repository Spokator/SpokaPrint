using System.Net;
using SpokaPilote.Core.Printers;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine.Automation;
using SpokaPrint.Engine.Discovery;

namespace SpokaPrint.App.ViewModels;

/// <summary>
/// Accueil « Que voulez-vous faire ? » : ajouter une imprimante (action principale), mes imprimantes (cartes), accès
/// aux outils du parc (imprimantes du réseau, déploiement sur plusieurs postes).
/// </summary>
public sealed partial class MainViewModel
{
    private void InitializeHome()
    {
        var last = IsDemo ? null : DiscoveryResult.LoadLast();
        if (last is not null) LastDiscovery = last;
        if (IsDemo) Context = DemoContext;
    }

    private DiscoveryResult? _lastDiscovery;
    public DiscoveryResult? LastDiscovery
    {
        get => _lastDiscovery;
        private set
        {
            Set(ref _lastDiscovery, value);
            OnPropertyChanged(nameof(NetworkCardDetail));
        }
    }

    /// <summary>Carte « Imprimantes du réseau » de l'accueil : dernière recherche.</summary>
    public string NetworkCardDetail => LastDiscovery is null
        ? Loc.T("Inventaire, niveaux de toner et compteurs de pages, export pour un tableur.")
        : Loc.F("Dernière recherche : {0} imprimante(s) le {1:g}.", LastDiscovery.Printers.Count, LastDiscovery.StartedAt);

    /// <summary>Carte « Déployer sur plusieurs postes » de l'accueil : état du déploiement automatique.</summary>
    private string _deployCardDetail = Loc.T("Une même liste d'imprimantes pour tout un site ou tout le parc.");
    public string DeployCardDetail { get => _deployCardDetail; private set => Set(ref _deployCardDetail, value); }

    public string DefaultPrinterValue => LocalInventory?.Default?.Name ?? (LocalInventory is null ? "…" : Loc.T("aucune"));

    private string _scheduleValue = "…", _scheduleDetail = "";
    public string ScheduleValue { get => _scheduleValue; private set => Set(ref _scheduleValue, value); }
    public string ScheduleDetail { get => _scheduleDetail; private set => Set(ref _scheduleDetail, value); }

    /// <summary>Chargement de l'accueil : imprimantes du poste et état de la tâche planifiée (lecture seule).</summary>
    public async Task RefreshHomeAsync()
    {
        Context = IsDemo ? DemoContext : PrinterProfileContext.Current();
        OnPropertyChanged(nameof(Context));
        OnPropertyChanged(nameof(ComputerName));
        OnPropertyChanged(nameof(ComputerAddresses));
        OnPropertyChanged(nameof(AdSiteLabel));
        OnPropertyChanged(nameof(OuLabel));
        await RefreshLocalAsync();
        await RefreshScheduleAsync();
    }

    private void UpdateHomeTiles() => OnPropertyChanged(nameof(DefaultPrinterValue));

    private void UpdateScheduleTile(SpokaPilote.Core.Install.MaintenanceStatus? s)
    {
        if (s is null || !s.Exists)
        {
            ScheduleValue = Loc.T("Inactif");
            ScheduleDetail = DeployScheduler.IsAvailable ? Loc.T("aucune tâche de déploiement sur ce poste") : Loc.T("édition classique uniquement");
            DeployCardDetail = Loc.T("Une même liste d'imprimantes pour tout un site ou tout le parc.") + " " + Loc.T("Déploiement automatique : inactif sur ce poste.");
            return;
        }
        ScheduleValue = Loc.T("Actif");
        ScheduleDetail = s.NextRun is { } next ? Loc.F("prochaine exécution : {0:g}", next) : Loc.T(s.TriggerSummary ?? "");
        DeployCardDetail = Loc.T("Une même liste d'imprimantes pour tout un site ou tout le parc.") + " " + Loc.F("Déploiement automatique : actif ({0}).", ScheduleDetail);
    }

    public string ScheduleTaskName => DeployScheduler.TaskName;

    /// <summary>Poste fictif du mode démonstration (adresses de documentation).</summary>
    private static PrinterProfileContext DemoContext => new()
    {
        ComputerName = "PC-DEMO-01",
        Addresses = new List<IPAddress> { IPAddress.Parse("192.0.2.50") },
        AdSite = "PARIS",
        ComputerDistinguishedName = "CN=PC-DEMO-01,OU=Postes,OU=Paris,DC=demo,DC=example",
    };
}
