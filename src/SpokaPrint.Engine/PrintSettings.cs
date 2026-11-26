using System.Text.Json;
using System.Text.Json.Serialization;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Printers;

namespace SpokaPrint.Engine;

/// <summary>
/// Réglages propres à SpokaPrint (%ProgramData%\SpokaPrint\spokaprint.json, déployables par GPO/Intune). Les réglages
/// du moteur (dépôts de pilotes, catalogue Microsoft, console centrale) restent dans settings.json.
/// </summary>
public sealed class PrintSettings
{
    public const string FileName = "spokaprint.json";

    /// <summary>Communauté SNMP en lecture seule (souvent « public »).</summary>
    public string SnmpCommunity { get; set; } = "public";
    /// <summary>Adresses sondées en même temps : 64 par défaut, pour un balayage discret.</summary>
    public int ScanParallelism { get; set; } = 64;
    /// <summary>Délai de connexion par port d'impression (ms).</summary>
    public int ConnectTimeoutMs { get; set; } = 800;
    /// <summary>Lit les compteurs et consommables (SNMP) des imprimantes trouvées.</summary>
    public bool ReadStatusDuringDiscovery { get; set; } = true;
    /// <summary>Séparateur des exports CSV (« ; » : Excel en français).</summary>
    public string CsvDelimiter { get; set; } = ";";
    /// <summary>Plages saisies récemment (interface).</summary>
    public List<string> RecentRanges { get; set; } = new();

    [JsonIgnore]
    public static string FilePath => Path.Combine(AppPaths.Ensure(AppPaths.Root), FileName);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public PrinterDiscoveryOptions ToDiscoveryOptions() => new()
    {
        MaxParallelism = Math.Clamp(ScanParallelism, 1, 256),
        ConnectTimeoutMs = Math.Clamp(ConnectTimeoutMs, 100, 10_000),
        SnmpCommunity = string.IsNullOrWhiteSpace(SnmpCommunity) ? "public" : SnmpCommunity.Trim(),
    };

    /// <summary>Séparateur effectif (un seul caractère : « ; », « , » ou tabulation).</summary>
    [JsonIgnore]
    public char Delimiter => CsvDelimiter switch { "," => ',', "\\t" or "\t" or "tab" => '\t', _ => ';' };

    public static PrintSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<PrintSettings>(File.ReadAllText(FilePath), JsonOptions) ?? new PrintSettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Réglages SpokaPrint illisibles ({FilePath}), valeurs par défaut utilisées : {ex.Message}");
        }
        return new PrintSettings();
    }

    public bool Save()
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOptions));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Impossible d'enregistrer les réglages SpokaPrint : {ex.Message}");
            return false;
        }
    }

    /// <summary>Mémorise une plage saisie (10 dernières, sans doublon).</summary>
    public void RememberRange(string range)
    {
        if (string.IsNullOrWhiteSpace(range)) return;
        RecentRanges.RemoveAll(r => r.Equals(range.Trim(), StringComparison.OrdinalIgnoreCase));
        RecentRanges.Insert(0, range.Trim());
        if (RecentRanges.Count > 10) RecentRanges.RemoveRange(10, RecentRanges.Count - 10);
    }
}
