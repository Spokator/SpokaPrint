using System.Runtime.CompilerServices;
using SpokaPrint.Engine;

namespace SpokaPrint.Tests;

/// <summary>
/// Isole les tests des données réelles du poste : identité SpokaPrint déclarée et données redirigées vers un dossier
/// temporaire (SPOKAPRINT_HOME), avant tout test et avant le premier calcul des emplacements.
/// </summary>
internal static class TestEnvironment
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(SpokaPrintProduct.HomeVariable)))
        {
            var home = Path.Combine(Path.GetTempPath(), "SpokaPrint.Tests", Environment.ProcessId.ToString());
            Directory.CreateDirectory(home);
            Environment.SetEnvironmentVariable(SpokaPrintProduct.HomeVariable, home);
        }
        SpokaPrintProduct.Initialize();
    }
}
