using System.Text.Json;
using SpokaPilote.Core.Infrastructure;
using SpokaPilote.Core.Online;
using SpokaPrint.Engine;

namespace SpokaPrint.Tests;

/// <summary>SpokaPrint a ses propres données, son journal, ses tâches et ses mises à jour (jamais celles de SpokaPilote).</summary>
public class IdentityTests
{
    [Fact]
    public void Engine_runs_with_the_SpokaPrint_identity()
    {
        Assert.Same(SpokaPrintProduct.Identity, AppIdentity.Current);
        Assert.Equal("SpokaPrint", AppIdentity.Current.ProductName);
        Assert.Equal(@"\SpokaPrint", AppIdentity.Current.TaskFolder);
        Assert.Null(AppIdentity.Current.PortableMarkerFileName);
    }

    [Fact]
    public void Data_never_goes_to_the_SpokaPilote_folder()
    {
        // Les tests redirigent les données (SPOKAPRINT_HOME) : jamais %ProgramData%\SpokaPilote.
        Assert.Equal(DataLocationMode.Override, AppPaths.Layout.Mode);
        Assert.Equal(Environment.GetEnvironmentVariable(SpokaPrintProduct.HomeVariable), AppPaths.Root);
        Assert.DoesNotContain("SpokaPilote", AppPaths.Root, StringComparison.OrdinalIgnoreCase);

        var installed = AppPaths.Resolve(SpokaPrintProduct.Identity, null, @"C:\Program Files\SpokaPrint", @"C:\ProgramData", @"C:\Users\u\AppData\Local", "PC01", null, _ => false);
        Assert.Equal(@"C:\ProgramData\SpokaPrint", installed.Root);
        Assert.Equal(@"C:\Users\u\AppData\Local\SpokaPrint\ui.json", installed.UiPreferencesFile);
    }

    [Fact]
    public void Log_files_are_named_after_SpokaPrint()
    {
        Log.Info("Essai du journal SpokaPrint");
        Assert.NotEmpty(Directory.GetFiles(AppPaths.Logs, "spokaprint-*.log"));
        Assert.Empty(Directory.GetFiles(AppPaths.Logs, "spokapilote-*.log"));
    }

    [Fact]
    public void Updates_come_from_the_SpokaPrint_repository()
    {
        Assert.Equal("Spokator/SpokaPrint", UpdateChecker.CurrentRepository);
        Assert.Equal("https://github.com/Spokator/SpokaPrint/releases/latest", UpdateChecker.ReleasesPage);
    }

    private static JsonElement Release(string tag) => JsonDocument.Parse($$"""
        {
          "tag_name": "{{tag}}", "draft": false, "prerelease": false, "html_url": "https://github.com/Spokator/SpokaPrint/releases/tag/{{tag}}",
          "assets": [
            { "name": "SpokaPrint-Installer-1.1.0-arm64.exe", "size": 10, "browser_download_url": "https://github.com/Spokator/SpokaPrint/releases/download/v1.1.0/SpokaPrint-Installer-1.1.0-arm64.exe" },
            { "name": "SpokaPrint-Setup-1.1.0.exe", "size": 12, "digest": "sha256:{{new string('a', 64)}}", "browser_download_url": "https://github.com/Spokator/SpokaPrint/releases/download/v1.1.0/SpokaPrint-Setup-1.1.0.exe" }
          ]
        }
        """).RootElement;

    [Fact]
    public void Release_assets_follow_the_installer_naming_contract()
    {
        var x64 = UpdateChecker.Parse(Release("v1.1.0"), new Version(1, 0, 0), "x64")!;
        Assert.EndsWith("SpokaPrint-Setup-1.1.0.exe", x64.DownloadUrl);
        Assert.Equal(new string('a', 64), x64.Sha256);
        var arm = UpdateChecker.Parse(Release("v1.1.0"), new Version(1, 0, 0), "arm64")!;
        Assert.EndsWith("SpokaPrint-Installer-1.1.0-arm64.exe", arm.DownloadUrl);
        Assert.Null(UpdateChecker.Parse(Release("v1.0.0"), new Version(1, 0, 0), "x64"));
    }

    [Fact]
    public async Task An_installer_from_another_product_is_refused()
    {
        var update = new UpdateInfo(new Version(9, 0, 0), "v9.0.0",
            "https://github.com/Spokator/SpokaPilote/releases/download/v9.0.0/SpokaPilote-Setup-9.0.0.exe", "https://github.com/Spokator/SpokaPilote", "");
        await Assert.ThrowsAsync<UpdateIntegrityException>(() => UpdateChecker.DownloadAsync(update, null));
    }

    [Fact]
    public void Initialize_is_idempotent()
    {
        SpokaPrintProduct.Initialize();
        SpokaPrintProduct.Initialize();
        Assert.Same(SpokaPrintProduct.Identity, AppIdentity.Current);
    }
}
