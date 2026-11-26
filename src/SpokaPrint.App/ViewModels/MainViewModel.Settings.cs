using System.Collections.ObjectModel;
using Microsoft.Win32;
using SpokaPrint.App.Localization;
using SpokaPrint.Engine;

namespace SpokaPrint.App.ViewModels;

/// <summary>Page « Paramètres » : interface, découverte, sources de pilotes, console centrale, à propos.</summary>
public sealed partial class MainViewModel
{
    public string[] LanguageChoices { get; } = new[] { "Langue de Windows", "Français", "English" }.Select(Loc.T).ToArray();
    public string[] ThemeChoices { get; } = new[] { "Thème de Windows", "Clair", "Sombre" }.Select(Loc.T).ToArray();
    public string[] DelimiterChoices { get; } = { ";", ",", "tab" };
    public ObservableCollection<string> RepositoryPaths { get; } = new();

    private UiPreferences _prefs = new();

    private void InitializeSettings()
    {
        _prefs = UiPreferences.Load();
        _language = _prefs.Language switch { "fr" => 1, "en" => 2, _ => 0 };
        _theme = _prefs.Theme switch { "light" => 1, "dark" => 2, _ => 0 };
        foreach (var r in Settings.RepositoryPaths) RepositoryPaths.Add(r);
        SaveSettingsCommand = new RelayCommand(SaveSettings, () => !IsBusy);
        AddRepositoryCommand = new RelayCommand(AddRepository, () => !IsBusy);
        RemoveRepositoryCommand = new RelayCommand(() => { if (SelectedRepository is { } r) RepositoryPaths.Remove(r); return Task.CompletedTask; }, () => SelectedRepository is not null);
        OpenDataFolderCommand = new RelayCommand(() => { OpenPath(SpokaPilote.Core.Infrastructure.AppPaths.Root); return Task.CompletedTask; });
        OpenLogsCommand = new RelayCommand(() => { OpenPath(SpokaPilote.Core.Infrastructure.AppPaths.Logs); return Task.CompletedTask; });
    }

    private int _language, _theme;
    public int LanguageIndex { get => _language; set { if (Set(ref _language, value)) SettingsNote = Loc.T("La langue s'applique au prochain démarrage de SpokaPrint."); } }
    public int ThemeIndex
    {
        get => _theme;
        set
        {
            if (!Set(ref _theme, value)) return;
            App.ApplyTheme(value switch { 1 => "light", 2 => "dark", _ => null });
        }
    }

    public string SnmpCommunity { get => PrintSettings.SnmpCommunity; set { PrintSettings.SnmpCommunity = value; OnPropertyChanged(); } }
    public string ScanParallelism { get => PrintSettings.ScanParallelism.ToString(); set { if (int.TryParse(value, out var v)) PrintSettings.ScanParallelism = v; OnPropertyChanged(); } }
    public string ConnectTimeout { get => PrintSettings.ConnectTimeoutMs.ToString(); set { if (int.TryParse(value, out var v)) PrintSettings.ConnectTimeoutMs = v; OnPropertyChanged(); } }
    public int DelimiterIndex
    {
        get => Array.IndexOf(DelimiterChoices, PrintSettings.CsvDelimiter) is var i and >= 0 ? i : 0;
        set { PrintSettings.CsvDelimiter = DelimiterChoices[Math.Clamp(value, 0, 2)]; OnPropertyChanged(); }
    }
    public bool UseMicrosoftCatalog { get => Settings.UseMicrosoftCatalog; set { Settings.UseMicrosoftCatalog = value; OnPropertyChanged(); } }
    public string PrinterCatalogUrl { get => Settings.PrinterCatalogUrl ?? ""; set { Settings.PrinterCatalogUrl = value.Trim().Length == 0 ? null : value.Trim(); OnPropertyChanged(); } }
    public string ServerUrl { get => Settings.ServerUrl ?? ""; set { Settings.ServerUrl = value.Trim().Length == 0 ? null : value.Trim(); OnPropertyChanged(); } }
    public string ServerToken { get => Settings.ServerToken ?? ""; set { Settings.ServerToken = value.Trim().Length == 0 ? null : value.Trim(); OnPropertyChanged(); } }

    private string? _selectedRepository;
    public string? SelectedRepository { get => _selectedRepository; set => Set(ref _selectedRepository, value); }

    private string _settingsNote = "";
    public string SettingsNote { get => _settingsNote; private set => Set(ref _settingsNote, value); }

    public RelayCommand SaveSettingsCommand { get; private set; } = null!;
    public RelayCommand AddRepositoryCommand { get; private set; } = null!;
    public RelayCommand RemoveRepositoryCommand { get; private set; } = null!;
    public RelayCommand OpenDataFolderCommand { get; private set; } = null!;
    public RelayCommand OpenLogsCommand { get; private set; } = null!;

    private Task AddRepository()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Dépôt de pilotes d'impression (ex. \\\\serveur\\pilotes)") };
        if (dialog.ShowDialog() == true && !RepositoryPaths.Contains(dialog.FolderName, StringComparer.OrdinalIgnoreCase))
            RepositoryPaths.Add(dialog.FolderName);
        return Task.CompletedTask;
    }

    private Task SaveSettings()
    {
        var problems = new List<string>();
        if (PrintSettings.ScanParallelism is < 1 or > 256) problems.Add(Loc.T("Adresses en parallèle : de 1 à 256."));
        if (PrintSettings.ConnectTimeoutMs is < 100 or > 10_000) problems.Add(Loc.T("Délai de connexion : de 100 à 10 000 ms."));
        if (Settings.PrinterCatalogUrl is { } url && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) problems.Add(Loc.T("Catalogue de l'organisation : URL HTTPS obligatoire."));
        if (Settings.ServerUrl is { } server && !Uri.TryCreate(server, UriKind.Absolute, out _)) problems.Add(Loc.T("Adresse de la console invalide."));
        if (problems.Count > 0) { SettingsNote = "✗ " + string.Join(" ", problems); return Task.CompletedTask; }

        Settings.RepositoryPaths = RepositoryPaths.ToList();
        var savedMachine = TrySave(() => { Settings.Save(); return true; }) && PrintSettings.Save();
        _prefs = UiPreferences.Load();
        _prefs.Language = LanguageIndex switch { 1 => "fr", 2 => "en", _ => null };
        _prefs.Theme = ThemeIndex switch { 1 => "light", 2 => "dark", _ => null };
        _prefs.Save();
        SettingsNote = savedMachine
            ? Loc.T("✓ Paramètres enregistrés.")
            : Loc.T("Préférences enregistrées ; les réglages du poste (%ProgramData%\\SpokaPrint) demandent les droits administrateur.");
        Status = SettingsNote;
        return Task.CompletedTask;

        static bool TrySave(Func<bool> save)
        {
            try { return save(); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { return false; }
        }
    }

    /// <summary>Préférences d'interface (dernière page) enregistrées à la fermeture.</summary>
    public void SaveUiState()
    {
        var prefs = UiPreferences.Load();
        prefs.LastPage = SelectedPage;
        prefs.LastProfile = ProfilePath ?? prefs.LastProfile;
        prefs.Save();
    }
}
