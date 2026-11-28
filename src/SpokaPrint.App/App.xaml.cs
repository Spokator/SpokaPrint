using System.Windows;
using System.Windows.Threading;
using SpokaPilote.Core.Infrastructure;
using SpokaPrint.Engine;

namespace SpokaPrint.App;

public partial class App : Application
{
    /// <summary>Arguments de démarrage : --screenshot &lt;dossier&gt;, --lang fr|en, --theme light|dark, --demo.</summary>
    public static string? Argument(string name)
    {
        var args = Environment.GetCommandLineArgs();
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static bool HasFlag(string name) => Environment.GetCommandLineArgs().Contains(name);

    public static bool IsScreenshotMode => HasFlag("--screenshot");

    protected override void OnStartup(StartupEventArgs e)
    {
        // Identité de SpokaPrint avant tout accès aux données, au journal ou au réseau.
        SpokaPrintProduct.Initialize();
        // Moteur 4.0.1 : dossier de données protégé quand l'interface est lancée en administrateur.
        if (!IsScreenshotMode) DataProtection.OnStartup();
        var prefs = UiPreferences.Load();
        Localization.Loc.Initialize(Argument("--lang") ?? prefs.Language);
        ApplyTheme(Argument("--theme") ?? prefs.Theme);
        DispatcherUnhandledException += OnUnhandled;
        base.OnStartup(e);
    }

    /// <summary>Thème clair, sombre ou celui de Windows (Fluent).</summary>
    public static void ApplyTheme(string? theme)
    {
        Current.ThemeMode = theme switch
        {
            "light" => ThemeMode.Light,
            "dark" => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
    }

    private static void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Erreur inattendue de l'interface", e.Exception);
        Log.Debug(e.Exception.ToString());
        if (IsScreenshotMode)
        {
            // Mode capture / contrôle automatique : pas de fenêtre bloquante, code 3 pour le script.
            e.Handled = true;
            Current.Shutdown(3);
            return;
        }
        MessageBox.Show(Localization.Loc.F("Une erreur inattendue est survenue :\n\n{0}\n\nLe détail est dans le journal.", e.Exception.Message),
            "SpokaPrint", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
