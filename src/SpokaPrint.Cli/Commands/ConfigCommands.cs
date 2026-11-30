using System.Text.Json;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Online;
using SpokaPrint.Engine;

namespace SpokaPrint.Cli;

/// <summary>config, self-update.</summary>
internal static partial class Program
{
    private static int Config(Args a)
    {
        var settings = Settings.Load();
        var print = PrintSettings.Load();
        switch (a.Positional(0)?.ToLowerInvariant())
        {
            case null or "show":
                WriteLine($"{SpokaPrintProduct.VersionLabel} — {StoreEdition.EditionLabel}" +
                    (StoreEdition.PackageFullName is { } package ? $" (paquet {package}{(StoreEdition.HasPackageIdentity ? "" : ", exécuté hors du contexte du paquet")})" : ""), ConsoleColor.Gray);
                WriteLine(AppPaths.Describe(), ConsoleColor.Gray);
                WriteLine($"Moteur (pilotes, console) : {AppPaths.SettingsFile}", ConsoleColor.Gray);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    settings.RepositoryPaths, settings.UseMicrosoftCatalog, settings.PrinterCatalogUrl, settings.ServerUrl,
                    ServerToken = string.IsNullOrEmpty(settings.ServerToken) ? null : "********", settings.ExtraTrustedHosts,
                }, new JsonSerializerOptions { WriteIndented = true }));
                WriteLine($"SpokaPrint : {PrintSettings.FilePath}", ConsoleColor.Gray);
                Console.WriteLine(JsonSerializer.Serialize(print, new JsonSerializerOptions { WriteIndented = true }));
                return ExitCodes.Ok;

            case "set":
            {
                var key = a.Positional(1);
                var value = a.Positional(2);
                if (key is null || value is null) return Usage("config");
                if (!SetValue(settings, print, key, value)) throw new ArgumentException($"Clé inconnue ou valeur invalide : {key} = {value}");
                settings.Save();
                print.Save();
                WriteLine($"✓ {key} enregistré.", ConsoleColor.Green);
                return ExitCodes.Ok;
            }
            case "add-repo" or "remove-repo":
            {
                var path = a.Positional(1);
                if (path is null) return Usage("config");
                if (a.Positional(0)!.Equals("add-repo", StringComparison.OrdinalIgnoreCase))
                {
                    if (!settings.RepositoryPaths.Contains(path, StringComparer.OrdinalIgnoreCase)) settings.RepositoryPaths.Add(path);
                }
                else settings.RepositoryPaths.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
                settings.Save();
                WriteLine($"✓ Dépôts de pilotes : {(settings.RepositoryPaths.Count == 0 ? "aucun" : string.Join(", ", settings.RepositoryPaths))}", ConsoleColor.Green);
                return ExitCodes.Ok;
            }
            default:
                return Usage("config");
        }
    }

    /// <summary>Clés modifiables (insensibles à la casse) : réglages de SpokaPrint et du moteur.</summary>
    internal static bool SetValue(Settings settings, PrintSettings print, string key, string value)
    {
        static bool? Bool(string v) => v.ToLowerInvariant() switch { "true" or "oui" or "1" or "yes" => true, "false" or "non" or "0" or "no" => false, _ => null };
        static string? NullIfNone(string v) => v is "" or "-" or "none" or "aucun" ? null : v.Trim();
        switch (key.ToLowerInvariant())
        {
            case "snmpcommunity": if (value.Trim().Length is 0 or > 64) return false; print.SnmpCommunity = value.Trim(); return true;
            case "scanparallelism": if (!int.TryParse(value, out var p) || p is < 1 or > 256) return false; print.ScanParallelism = p; return true;
            case "connecttimeoutms": if (!int.TryParse(value, out var t) || t is < 100 or > 10_000) return false; print.ConnectTimeoutMs = t; return true;
            case "csvdelimiter": if (value is not (";" or "," or "tab")) return false; print.CsvDelimiter = value; return true;
            case "readstatusduringdiscovery": if (Bool(value) is not { } rs) return false; print.ReadStatusDuringDiscovery = rs; return true;
            case "usemicrosoftcatalog": if (Bool(value) is not { } mc) return false; settings.UseMicrosoftCatalog = mc; return true;
            case "printercatalogurl":
                var url = NullIfNone(value);
                if (url is not null && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
                settings.PrinterCatalogUrl = url; return true;
            case "serverurl":
                var server = NullIfNone(value);
                if (server is not null && !Uri.TryCreate(server, UriKind.Absolute, out _)) return false;
                settings.ServerUrl = server; return true;
            case "servertoken": settings.ServerToken = NullIfNone(value); return true;
            default: return false;
        }
    }

    private static async Task<int> SelfUpdateAsync(Args a, CancellationToken ct)
    {
        if (StoreEdition.IsStoreEdition)
        {
            // Le Store installe les mises à jour : aucune requête vers GitHub, aucun installeur téléchargé.
            WriteLine($"Version installée : {SpokaPrintProduct.Version.ToString(3)} ({StoreEdition.EditionLabel}).", ConsoleColor.White);
            WriteLine(StoreEdition.UpdateMessage, ConsoleColor.Yellow);
            WriteLine($"Page de SpokaPrint dans le Store : {StoreEdition.StoreLink}", ConsoleColor.Gray);
            return ExitCodes.Ok;
        }
        WriteLine($"Version installée : {SpokaPrintProduct.Version.ToString(3)} — recherche de la dernière version...", ConsoleColor.White);
        // Moteur 4.2 : source configurée (GitHub, console ou partage interne) ; une mise à jour dont l'empreinte ne peut
        // pas être vérifiée est signalée et jamais téléchargée.
        var result = await UpdateChecker.CheckForUpdatesAsync(SpokaPrintProduct.Version, automatic: false, ct);
        var update = result.Blocked ? null : result.Update;
        if (update is null)
        {
            WriteLine(result.Status == UpdateCheckStatus.UpToDate ? "SpokaPrint est à jour." : result.Message,
                result.Status == UpdateCheckStatus.UpToDate ? ConsoleColor.Green : ConsoleColor.Yellow);
            return result.Status == UpdateCheckStatus.UpToDate ? ExitCodes.Ok : ExitCodes.Error;
        }
        WriteLine($"Nouvelle version : {update.Version.ToString(3)} — {update.ReleaseUrl}", ConsoleColor.Cyan);
        if (a.Flag("check")) return ExitCodes.Ok;
        if (!Elevation.IsAdministrator()) { WriteLine("La mise à jour nécessite une console administrateur.", ConsoleColor.Red); return ExitCodes.Error; }
        if (!ConfirmOrYes(a, "Télécharger et installer cette version ?")) return ExitCodes.Ok;
        var file = await UpdateChecker.DownloadAsync(update, new Progress<double>(p => { }), ct);
        WriteLine($"Installeur vérifié (taille, SHA-256) : {file}", ConsoleColor.Green);
        UpdateChecker.LaunchInstaller(update, file, relaunch: false);
        WriteLine("Installation lancée en arrière-plan.", ConsoleColor.Green);
        return ExitCodes.Ok;
    }
}
