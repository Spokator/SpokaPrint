using System.Text;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Sources;
using SpokaPrint.Engine;
using CoreLogLevel = SpokaPilote.Core.Infrastructure.LogLevel;

namespace SpokaPrint.Cli;

internal static partial class Program
{
    private static readonly HashSet<string> KnownFlags = new(StringComparer.OrdinalIgnoreCase)
    {
        "yes", "dry-run", "verbose", "quiet", "help", "no-status", "drivers", "ipp", "tcp", "default", "share", "test-page", "verify",
        "remove-unlisted", "scheduled", "dns", "ports", "at-startup", "at-logon", "no-backup", "check", "no-color",
    };

    private static StreamWriter? _runLog;

    private static async Task<int> Main(string[] args)
    {
        // Identité de SpokaPrint avant tout accès aux données, au journal ou au réseau.
        SpokaPrintProduct.Initialize();
        // Moteur 4.0.1 : en administrateur, %ProgramData%\SpokaPrint n'est modifiable que par les administrateurs (dossiers
        // de travail privés, éléments déposés par d'autres comptes refusés). Sans effet hors élévation.
        DataProtection.OnStartup();
        Console.OutputEncoding = Encoding.UTF8;
        var a = new Args(args, KnownFlags);
        Log.MinimumLevel = a.Flag("verbose") ? CoreLogLevel.Debug : CoreLogLevel.Info;
        Log.Subscribe(e =>
        {
            _runLog?.WriteLine($"{e.Timestamp:HH:mm:ss} [{e.Level.ToString().ToUpperInvariant()}] {e.Message}");
            if (e.Level == CoreLogLevel.Info && !a.Flag("verbose")) return; // étapes déjà affichées par la CLI
            if (e.Level == CoreLogLevel.Debug && !a.Flag("verbose")) return;
            if (a.Flag("quiet") && e.Level < CoreLogLevel.Error) return;
            var color = e.Level switch { CoreLogLevel.Error => ConsoleColor.Red, CoreLogLevel.Warning => ConsoleColor.Yellow, _ => ConsoleColor.DarkGray };
            WriteConsole($"  {e.Message}", color);
        });

        // Usage automatisé : mieux vaut attendre quelques minutes que rendre un résultat partiel.
        MicrosoftCatalogClient.WaitWhenRateLimited = true;
        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); WriteLine("Annulation demandée...", ConsoleColor.Yellow); };

        if (a.Command is "help" or null) return a.Positional(0) is { } topic ? HelpFor(topic) : Help();
        if (a.Flag("help")) return HelpFor(a.Command);
        if (a.Command is "version") return Version();
        if (a.Unknown.Count > 0 || a.MissingValue.Count > 0)
        {
            foreach (var u in a.Unknown) WriteLine($"Option inconnue : {u}", ConsoleColor.Red);
            foreach (var m in a.MissingValue) WriteLine($"Valeur manquante après {m}", ConsoleColor.Red);
            return Usage(a.Command);
        }

        try
        {
            if (a.Flag("scheduled") || a.Value("log") is not null) OpenRunLog(a);
            var code = a.Command switch
            {
                "discover" or "decouvrir" or "découvrir" or "scan" => await DiscoverAsync(a, cts.Token),
                "install" or "installer" => await InstallAsync(a, cts.Token),
                "find-driver" or "pilote" => await FindDriverAsync(a, cts.Token),
                "deploy" or "deployer" or "déployer" => await DeployAsync(a, cts.Token),
                "remove" or "retirer" => await RemoveAsync(a, cts.Token),
                "inventory" or "inventaire" => await InventoryAsync(a, cts.Token),
                "cleanup" or "nettoyer" => await CleanupAsync(a, cts.Token),
                "profile" or "profil" => await ProfileAsync(a, cts.Token),
                "report" or "rapport" => Report(a),
                "schedule" or "planification" => await ScheduleAsync(a, cts.Token),
                "config" => Config(a),
                "self-update" or "mise-a-jour" => await SelfUpdateAsync(a, cts.Token),
                _ => Help(a.Command),
            };
            _runLog?.WriteLine($"Code de sortie : {code} ({ExitCodes.Describe(code)})");
            return code;
        }
        catch (OperationCanceledException)
        {
            WriteLine("Opération annulée.", ConsoleColor.Yellow);
            return ExitCodes.Error;
        }
        catch (ArgumentException ex)
        {
            WriteLine(ex.Message, ConsoleColor.Red);
            return ExitCodes.Usage;
        }
        catch (Exception ex)
        {
            WriteLine($"Erreur : {ex.Message}", ConsoleColor.Red);
            Log.Error("Erreur fatale", ex);
            return ExitCodes.Error;
        }
        finally
        {
            _runLog?.Dispose();
        }
    }

    /// <summary>Journal complet d'une exécution (tâche planifiée, ou --log fichier).</summary>
    private static void OpenRunLog(Args a)
    {
        var path = a.Value("log") ?? Engine.Automation.DeployScheduler.NewRunLogPath();
        try
        {
            var full = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            _runLog = new StreamWriter(full, append: true, new UTF8Encoding(true)) { AutoFlush = true };
            _runLog.WriteLine($"=== {SpokaPrintProduct.VersionLabel} ({StoreEdition.EditionLabel}{(StoreEdition.IsStoreEdition && !StoreEdition.HasPackageIdentity ? ", hors du contexte du paquet" : "")}) — {DateTime.Now:yyyy-MM-dd HH:mm:ss} — {Environment.MachineName} ({Environment.UserName}) ===");
            _runLog.WriteLine($"Commande : spokaprint {string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            WriteLine($"Journal d'exécution impossible ({path}) : {ex.Message}", ConsoleColor.Yellow);
        }
    }

    private static Settings LoadSettings(Args a)
    {
        var settings = Settings.Load();
        foreach (var repo in a.Values("repo"))
            if (!settings.RepositoryPaths.Contains(repo, StringComparer.OrdinalIgnoreCase)) settings.RepositoryPaths.Add(repo);
        return settings;
    }

    private static PrintSettings LoadPrintSettings(Args a)
    {
        var s = PrintSettings.Load();
        if (a.Value("community") is { } c) s.SnmpCommunity = c;
        if (a.IntValue("parallel", 1, 256) is { } p) s.ScanParallelism = p;
        if (a.IntValue("timeout", 100, 10_000) is { } t) s.ConnectTimeoutMs = t;
        if (a.Flag("no-status")) s.ReadStatusDuringDiscovery = false;
        return s;
    }

    // ------------------------------------------------------------------ utilitaires console

    private static void Banner()
    {
        WriteLine($"{SpokaPrintProduct.VersionLabel} — déploiement d'imprimantes d'entreprise", ConsoleColor.Cyan);
        if (!Elevation.IsAdministrator()) WriteLine("(console non administrateur : lecture et simulation seulement)", ConsoleColor.DarkGray);
    }

    private static int Version()
    {
        Console.WriteLine(SpokaPrintProduct.Version.ToString(3));
        return ExitCodes.Ok;
    }

    private static bool Confirm(string question)
    {
        if (Console.IsInputRedirected) return false;
        Console.Write($"{question} [o/N] ");
        var answer = Console.ReadLine()?.Trim().ToLowerInvariant();
        return answer is "o" or "oui" or "y" or "yes";
    }

    /// <summary>Demande confirmation (sauf --yes) ; sans console interactive et sans --yes : refus explicite.</summary>
    private static bool ConfirmOrYes(Args a, string question)
    {
        if (a.Flag("yes")) return true;
        if (Console.IsInputRedirected)
        {
            WriteLine("Confirmation impossible sans console interactive : ajoutez --yes.", ConsoleColor.Yellow);
            return false;
        }
        return Confirm(question);
    }

    private static readonly object ConsoleLock = new();

    private static void WriteLine(string text, ConsoleColor color)
    {
        _runLog?.WriteLine(text);
        WriteConsole(text, color);
    }

    private static void WriteConsole(string text, ConsoleColor color)
    {
        lock (ConsoleLock)
        {
            var previous = Console.ForegroundColor;
            if (!Console.IsOutputRedirected) Console.ForegroundColor = color;
            Console.WriteLine(text);
            if (!Console.IsOutputRedirected) Console.ForegroundColor = previous;
        }
    }

    private static IProgress<string> Steps() => new SyncProgress(m => WriteLine($"› {m}", ConsoleColor.DarkGray));

    /// <summary>Progression synchrone (Progress&lt;T&gt; publierait sur le pool de threads, dans le désordre).</summary>
    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
