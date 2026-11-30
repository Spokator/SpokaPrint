using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SpokaPilote.Core.Infrastructure;
using SpokaPrint.App.Localization;
using SpokaPrint.App.ViewModels;

namespace SpokaPrint.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;

    public MainWindow()
    {
        InitializeComponent();
        try
        {
            Loc.Translate(this);
        }
        catch (Exception ex)
        {
            // La traduction ne doit jamais empêcher l'application de s'ouvrir.
            Log.Error("Traduction de l'interface", ex);
        }
        _vm = new MainViewModel();
        if (_vm.IsDemo) Title += " · " + Loc.T("démonstration");
        DataContext = _vm;
        _vm.SectionRequested += ShowSection;
        PreviewKeyDown += OnPreviewKeyDown;
        ContentRendered += OnContentRendered;
        Closing += (_, _) => { if (!App.IsScreenshotMode) _vm.SaveUiState(); };
    }

    private void ShowSection(string section)
    {
        if (section.StartsWith("Deploy", StringComparison.Ordinal)) DeployView.ScrollToSection(section);
        else if (section.StartsWith("Settings", StringComparison.Ordinal)) SettingsView.ScrollToSection(section);
    }

    /// <summary>Ctrl+1..5 : pages ; F5 : actualiser ; F1 : guide ; Ctrl+S : enregistrer le profil.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.F5) { _vm.RefreshCurrentPage(); e.Handled = true; }
        else if (e.Key == Key.F1) { MainViewModel.OpenPath(Engine.SpokaPrintProduct.DocumentationUrl); e.Handled = true; }
        else if (ctrl && e.Key == Key.S && _vm.SelectedPage == MainViewModel.DeployPage && _vm.SaveProfileCommand.CanExecute(null))
        {
            _vm.SaveProfileCommand.Execute(null);
            e.Handled = true;
        }
        else if (ctrl && e.Key is >= Key.D1 and <= Key.D5)
        {
            _vm.SelectedPage = e.Key - Key.D1;
            e.Handled = true;
        }
    }

    private async void OnContentRendered(object? sender, EventArgs e)
    {
        var folder = App.Argument("--screenshot");
        if (folder is not null)
        {
            await CaptureAllAsync(folder);
            return;
        }
        await _vm.RefreshHomeAsync();
        if (App.Argument("--add-printer") is { Length: > 0 } target)
        {
            // Relancé en administrateur depuis l'assistant : reprise à l'étape « Vérifier ».
            await _vm.ResumeWizardAsync(target);
        }
        else
        {
            // L'accueil est la page de départ ; seules les pages d'outils du parc sont rouvertes.
            var prefs = UiPreferences.Load();
            if (prefs.LastPage is MainViewModel.NetworkPage or MainViewModel.DeployPage or MainViewModel.SettingsPage) _vm.SelectedPage = prefs.LastPage;
        }
        await _vm.CheckForUpdateAsync();
    }

    /// <summary>
    /// Mode capture (contrôle automatique et visuels) : SpokaPrint.App.exe --screenshot &lt;dossier&gt; [--lang en]
    /// [--theme dark] [--demo] — une image PNG de chaque page et de chaque section, puis fermeture (code 3 si erreur).
    /// Avec --demo, les étapes de l'assistant « Ajouter une imprimante » sont aussi capturées (installation simulée).
    /// Lecture seule : aucune recherche sur le réseau sans --demo, aucune installation, préférences non modifiées.
    /// </summary>
    private async Task CaptureAllAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        await _vm.RefreshHomeAsync();

        await ShotAsync(folder, "1-accueil", MainViewModel.HomePage);

        // Assistant « Ajouter une imprimante » (recherche automatique à l'ouverture).
        await ShotAsync(folder, "2a-ajouter-recherche", MainViewModel.AddPage, 450);
        if (_vm.IsDemo)
        {
            await WaitForAsync(() => !_vm.IsSearching);
            await ShotAsync(folder, "2b-ajouter-trouvees");
            _vm.ShowManualCommand.Execute(null);
            _vm.ManualTarget = "192.0.2.99";
            _vm.IdentifyManualCommand.Execute(null);
            await WaitForAsync(() => !_vm.IsPreparing && _vm.WizardStep == MainViewModel.WizardChoose, 400);
            await ShotAsync(folder, "2c-ajouter-adresse");
            var first = _vm.FoundPrinters.FirstOrDefault(f => !f.IsInstalled) ?? _vm.FoundPrinters.FirstOrDefault();
            if (first is not null)
            {
                _vm.ChooseFoundCommand.Execute(first);
                await WaitForAsync(() => _vm.IsPlanReady, 300);
                await ShotAsync(folder, "2d-ajouter-verifier");
                _vm.IsDetailsExpanded = true;
                await Task.Delay(300);
                AddView.ScrollConfirmToEnd();
                await ShotAsync(folder, "2e-ajouter-details");
                _vm.IsDetailsExpanded = false;
                _vm.WizardInstallCommand.Execute(null);
                await ShotAsync(folder, "2f-ajouter-installation", delay: 700);
                await WaitForAsync(() => _vm.InstallOk is not null);
                await ShotAsync(folder, "2g-ajouter-termine");
            }
        }
        else
        {
            await ShotAsync(folder, "2b-ajouter-adresse", action: () => _vm.ShowManualCommand.Execute(null));
        }

        await ShotAsync(folder, "3-reseau", MainViewModel.NetworkPage);

        _vm.PrepareCaptureProfile(empty: true);
        await ShotAsync(folder, "4a-deployer-depart", MainViewModel.DeployPage);
        _vm.PrepareCaptureProfile(empty: false);
        await ShotAsync(folder, "4b-deployer-liste");
        if (_vm.TestContextCommand.CanExecute(null)) _vm.TestContextCommand.Execute(null);
        await ShotAsync(folder, "4c-deployer-verifier", action: () => DeployView.ScrollToSection("DeployVerify"));
        await ShotAsync(folder, "4d-deployer-automatiser", action: () => DeployView.ScrollToSection("DeployAutomate"));

        await ShotAsync(folder, "5a-parametres", MainViewModel.SettingsPage);
        await ShotAsync(folder, "5b-parametres-poste", action: () => SettingsView.ScrollToSection("SettingsComputer"));
        await ShotAsync(folder, "5c-parametres-nettoyage", action: () => SettingsView.ScrollToSection("SettingsCleanup"));
        // À propos : version, édition (classique ou Microsoft Store) et mises à jour.
        await ShotAsync(folder, "5d-parametres-a-propos", action: () => SettingsView.ScrollToSection("SettingsAbout"));

        if (Loc.IsEnglish)
        {
            lock (Loc.Missing) File.WriteAllLines(Path.Combine(folder, "missing-translations.txt"), Loc.Missing);
        }
        Application.Current.Shutdown();
    }

    private async Task ShotAsync(string folder, string name, int? page = null, int delay = 600, Action? action = null)
    {
        if (page is { } p) _vm.SelectedPage = p;
        action?.Invoke();
        await Task.Delay(delay);
        Capture(Path.Combine(folder, name + ".png"));
    }

    private static async Task WaitForAsync(Func<bool> condition, int settle = 300, int timeoutMs = 15000)
    {
        for (var waited = 0; waited < timeoutMs && !condition(); waited += 100) await Task.Delay(100);
        await Task.Delay(settle);
    }

    private void Capture(string path)
    {
        var root = (FrameworkElement)Content;
        root.UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        var bmp = new RenderTargetBitmap(
            (int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Fenêtre Fluent : fond transparent (Mica dessiné par Windows) ; la capture utilise le fond uni du thème.
            var background = TryFindResource("SolidBackgroundFillColorBaseBrush") as Brush ?? Background ?? SystemColors.WindowBrush;
            dc.DrawRectangle(background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
            // Cadre exact de la fenêtre : un contenu qui déborde (zone défilante) ne doit pas réduire l'image.
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle(new VisualBrush(root)
            {
                Viewbox = area, ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top,
            }, null, area);
        }
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
