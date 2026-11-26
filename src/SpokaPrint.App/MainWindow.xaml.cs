using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        PreviewKeyDown += OnPreviewKeyDown;
        ContentRendered += OnContentRendered;
        Closing += (_, _) => { if (!App.IsScreenshotMode) _vm.SaveUiState(); };
    }

    /// <summary>Ctrl+1..5 : pages ; F5 : actualiser ; F1 : guide ; Ctrl+S : enregistrer le profil.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.F5) { _vm.RefreshCurrentPage(); e.Handled = true; }
        else if (e.Key == Key.F1) { MainViewModel.OpenPath(Engine.SpokaPrintProduct.DocumentationUrl); e.Handled = true; }
        else if (ctrl && e.Key == Key.S && _vm.SelectedPage == MainViewModel.ProfilesPage && _vm.SaveProfileCommand.CanExecute(null))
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

    private void OnDiscoveredSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        _vm.SelectedDiscoveredRows = ((DataGrid)sender).SelectedItems.OfType<DiscoveredRow>().ToList();

    private void OnAddPrinterClick(object sender, RoutedEventArgs e)
    {
        _vm.SelectedPage = MainViewModel.LocalPage;
        _vm.LocalTab = 1;
    }

    private async void OnContentRendered(object? sender, EventArgs e)
    {
        var folder = App.Argument("--screenshot");
        if (folder is null)
        {
            var prefs = UiPreferences.Load();
            if (prefs.LastPage is > 0 and <= MainViewModel.SettingsPage) _vm.SelectedPage = prefs.LastPage;
            await _vm.RefreshHomeAsync();
            await _vm.CheckForUpdateAsync();
            return;
        }
        await CaptureAllAsync(folder);
    }

    /// <summary>
    /// Mode capture (contrôle automatique et visuels) : SpokaPrint.App.exe --screenshot &lt;dossier&gt; [--lang en]
    /// [--theme dark] [--demo] — une image PNG de chaque page et de chaque onglet, puis fermeture (code 3 si erreur).
    /// Lecture seule : aucune découverte, aucune installation, préférences non modifiées.
    /// </summary>
    private async Task CaptureAllAsync(string folder)
    {
        Directory.CreateDirectory(folder);
        await _vm.RefreshHomeAsync();
        var shots = new (int Page, int Tab, string Name)[]
        {
            (MainViewModel.HomePage, -1, "1-accueil"),
            (MainViewModel.DiscoveryPage, -1, "2-decouverte"),
            (MainViewModel.LocalPage, 0, "3a-files"),
            (MainViewModel.LocalPage, 1, "3b-ajouter"),
            (MainViewModel.LocalPage, 2, "3c-pilotes-ports"),
            (MainViewModel.ProfilesPage, 0, "4a-editeur"),
            (MainViewModel.ProfilesPage, 1, "4b-simulation"),
            (MainViewModel.ProfilesPage, 2, "4c-automatisation"),
            (MainViewModel.SettingsPage, -1, "5-parametres"),
        };
        foreach (var (page, tab, name) in shots)
        {
            _vm.SelectedPage = page;
            if (page == MainViewModel.LocalPage) _vm.LocalTab = tab;
            if (page == MainViewModel.ProfilesPage) _vm.ProfileTab = tab;
            await Task.Delay(600);
            Capture(Path.Combine(folder, name + ".png"));
        }
        if (Loc.IsEnglish)
        {
            lock (Loc.Missing) File.WriteAllLines(Path.Combine(folder, "missing-translations.txt"), Loc.Missing);
        }
        Application.Current.Shutdown();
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
            dc.DrawRectangle(new VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight));
        }
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
