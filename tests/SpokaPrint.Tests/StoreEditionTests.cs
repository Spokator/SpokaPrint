using System.Text.Json;
using SpokaPrint.Engine;
using SpokaPrint.Engine.Automation;

namespace SpokaPrint.Tests;

/// <summary>Édition Microsoft Store : détection du paquet, mises à jour par le Store, pas de tâche planifiée SYSTEM.</summary>
[Collection(Collection)]
public class StoreEditionTests
{
    public const string Collection = "Édition (état statique)";

    [Fact]
    public void Tests_do_not_run_from_a_package()
    {
        // dotnet test n'a pas d'identité de paquet : GetCurrentPackageFullName répond APPMODEL_ERROR_NO_PACKAGE.
        StoreEdition.OverrideForTests(null);
        Assert.False(StoreEdition.IsStoreEdition);
        Assert.Null(StoreEdition.PackageFullName);
        Assert.True(DeployScheduler.IsAvailable);
    }

    [Fact]
    public void Store_page_link_uses_the_reserved_product_id()
    {
        Assert.Equal("ms-windows-store://pdp/?productid=9MZ175L5G06F", StoreEdition.StoreLink);
        Assert.EndsWith("/releases/latest", StoreEdition.ClassicInstallerUrl);
        Assert.Contains(StoreEdition.ClassicInstallerUrl, StoreEdition.ScheduleRefusal);
    }

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Spokator.SpokaPrint_1.2.1.0_x64__yys3fqva6g0jc\spokaprint.exe", true)]
    [InlineData(@"D:\WindowsApps\Spokator.SpokaPrint_1.2.1.0_x64__yys3fqva6g0jc\spokaprint.exe", true)]
    [InlineData(@"C:\Program Files\SpokaPrint\spokaprint.exe", false)]
    [InlineData(@"C:\Users\tech\AppData\Local\Microsoft\WindowsAppsCache\spokaprint.exe", false)]
    [InlineData(null, false)]
    public void Package_folders_are_recognised(string? path, bool packaged) => Assert.Equal(packaged, StoreEdition.IsPackagedPath(path));

    [Theory]
    [InlineData(@"C:\Program Files\WindowsApps\Spokator.SpokaPrint_1.2.1.0_x64__yys3fqva6g0jc\", "Spokator.SpokaPrint_1.2.1.0_x64__yys3fqva6g0jc")]
    [InlineData(@"C:\Program Files\WindowsApps\Spokator.SpokaPrint_1.2.1.0_arm64__yys3fqva6g0jc\spokaprint.exe", "Spokator.SpokaPrint_1.2.1.0_arm64__yys3fqva6g0jc")]
    [InlineData(@"C:\Program Files\WindowsApps\", null)]
    [InlineData(@"C:\Program Files\SpokaPrint\", null)]
    public void Package_full_name_is_read_from_the_install_folder(string path, string? expected) =>
        Assert.Equal(expected, StoreEdition.PackageFullNameFromPath(path));

    [Fact]
    public void Package_local_folder_is_under_the_package_family()
    {
        StoreEdition.OverrideForTests(true);
        try
        {
            Assert.Equal("Spokator.SpokaPrint_test", StoreEdition.PackageFamilyName);
            Assert.Equal(@"C:\Users\tech\AppData\Local\Packages\Spokator.SpokaPrint_test\LocalCache\Local\SpokaPrint",
                StoreEdition.PackageLocalDataFolder(@"C:\Users\tech\AppData\Local"));
        }
        finally
        {
            StoreEdition.OverrideForTests(null);
        }
        Assert.Null(StoreEdition.PackageLocalDataFolder(@"C:\Users\tech\AppData\Local"));
    }

    [Fact]
    public void Scheduled_task_never_targets_a_package_executable()
    {
        StoreEdition.OverrideForTests(null);
        var packaged = @"C:\Program Files\WindowsApps\Spokator.SpokaPrint_1.2.1.0_x64__yys3fqva6g0jc\spokaprint.exe";
        // Sous Program Files, mais versionné : refusé même par l'édition classique.
        Assert.Equal(StoreEdition.ScheduleRefusal, DeployScheduler.ValidateExecutable(packaged));
    }

    [Fact]
    public async Task Store_edition_refuses_the_system_task_before_anything_else()
    {
        StoreEdition.OverrideForTests(true);
        try
        {
            Assert.True(StoreEdition.IsStoreEdition);
            Assert.False(DeployScheduler.IsAvailable);
            var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            Assert.Equal(StoreEdition.ScheduleRefusal, DeployScheduler.ValidateExecutable(Path.Combine(pf, "SpokaPrint", "spokaprint.exe")));
            // Options valables, exécutable classique : le motif reste l'édition (et rien n'est créé).
            var (ok, message) = await DeployScheduler.EnableAsync(new DeployScheduleOptions { ProfileSource = @"\\srv\deploiement\imprimantes.json" },
                Path.Combine(pf, "SpokaPrint", "spokaprint.exe"));
            Assert.False(ok);
            Assert.Equal(StoreEdition.ScheduleRefusal, message);
        }
        finally
        {
            StoreEdition.OverrideForTests(null);
        }
    }

    [Fact]
    public void Store_messages_are_translated_in_the_interface()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SpokaPrint.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var json = File.ReadAllText(Path.Combine(dir.FullName, "src", "SpokaPrint.App", "Localization", "en.json"));
        var english = JsonSerializer.Deserialize<Dictionary<string, string>>(json,
            new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!;
        Assert.Contains(StoreEdition.UpdateMessage, english.Keys);
        Assert.Contains(StoreEdition.ScheduleRefusal, english.Keys);
        Assert.Contains(StoreEdition.ClassicInstallerUrl, english[StoreEdition.ScheduleRefusal]);
    }
}
