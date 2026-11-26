using System.IO;
using System.Text.Json;

namespace SpokaPrint.App;

/// <summary>
/// Préférences d'interface de l'utilisateur Windows (langue, thème, dernière page, dernier profil), dans
/// %LocalAppData%\SpokaPrint\ui.json — distinctes des réglages du poste (%ProgramData%\SpokaPrint), déployables.
/// </summary>
public sealed class UiPreferences
{
    /// <summary>« fr », « en » ou null (langue de Windows).</summary>
    public string? Language { get; set; }
    /// <summary>« light », « dark » ou null (thème de Windows).</summary>
    public string? Theme { get; set; }
    public int LastPage { get; set; }
    public string? LastProfile { get; set; }

    private static string FilePath => SpokaPilote.Core.Infrastructure.AppPaths.UiPreferencesFile;

    public static UiPreferences Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<UiPreferences>(File.ReadAllText(FilePath)) ?? new UiPreferences();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // préférences illisibles : valeurs par défaut
        }
        return new UiPreferences();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // non bloquant
        }
    }
}
