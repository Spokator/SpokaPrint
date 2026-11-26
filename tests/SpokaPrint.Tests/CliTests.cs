using SpokaPilote.Core.Infrastructure;
using SpokaPrint.Cli;
using SpokaPrint.Engine;

namespace SpokaPrint.Tests;

public class CliTests
{
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase) { "yes", "dry-run", "help", "verbose" };

    [Fact]
    public void Arguments_are_parsed_into_command_positionals_flags_and_values()
    {
        var a = new Args(new[] { "deploy", @"\\srv\profil.json", "--dry-run", "--report-dir", @"\\srv\rapports", "--log=C:\\temp\\d.log" }, Known);
        Assert.Equal("deploy", a.Command);
        Assert.Equal(@"\\srv\profil.json", a.Positional(0));
        Assert.True(a.Flag("dry-run"));
        Assert.Equal(@"\\srv\rapports", a.Value("report-dir"));
        Assert.Equal(@"C:\temp\d.log", a.Value("log"));
        Assert.Empty(a.Unknown);
        Assert.Empty(a.MissingValue);
    }

    [Fact]
    public void Typos_and_missing_values_are_reported()
    {
        var a = new Args(new[] { "deploy", "--dryrun", "--csv" }, Known);
        Assert.Equal(new[] { "--dryrun" }, a.Unknown);
        Assert.Equal(new[] { "--csv" }, a.MissingValue);
    }

    [Theory]
    [InlineData("--version", "version")]
    [InlineData("-v", "version")]
    [InlineData("--help", "help")]
    [InlineData("/?", "help")]
    [InlineData("DISCOVER", "discover")]
    public void Conventional_switches(string arg, string command) => Assert.Equal(command, new Args(new[] { arg }, Known).Command);

    [Fact]
    public void Per_command_help_flag()
    {
        var a = new Args(new[] { "schedule", "--help" }, Known);
        Assert.Equal("schedule", a.Command);
        Assert.True(a.Flag("help"));
    }

    [Fact]
    public void Integer_options_are_validated()
    {
        Assert.Equal(32, new Args(new[] { "discover", "--parallel", "32" }, Known).IntValue("parallel", 1, 256));
        Assert.Throws<ArgumentException>(() => new Args(new[] { "discover", "--parallel", "1000" }, Known).IntValue("parallel", 1, 256));
        Assert.Null(new Args(new[] { "discover" }, Known).IntValue("parallel", 1, 256));
    }

    [Fact]
    public void Configuration_keys_are_validated()
    {
        var settings = new Settings();
        var print = new PrintSettings();
        Assert.True(Program.SetValue(settings, print, "SnmpCommunity", "lecture-seule"));
        Assert.Equal("lecture-seule", print.SnmpCommunity);
        Assert.True(Program.SetValue(settings, print, "scanparallelism", "16"));
        Assert.Equal(16, print.ScanParallelism);
        Assert.False(Program.SetValue(settings, print, "ScanParallelism", "0"));
        Assert.False(Program.SetValue(settings, print, "PrinterCatalogUrl", "http://pas-https.example/catalogue.json"));
        Assert.True(Program.SetValue(settings, print, "UseMicrosoftCatalog", "non"));
        Assert.False(settings.UseMicrosoftCatalog);
        Assert.True(Program.SetValue(settings, print, "ServerUrl", "aucun"));
        Assert.Null(settings.ServerUrl);
        Assert.False(Program.SetValue(settings, print, "CleInconnue", "x"));
    }

    [Fact]
    public void Exit_codes_are_the_documented_ones()
    {
        Assert.Equal((0, 1, 2, 64, 3010), (ExitCodes.Ok, ExitCodes.Error, ExitCodes.Partial, ExitCodes.Usage, ExitCodes.RebootRequired));
        Assert.Equal("succès, redémarrage requis", ExitCodes.Describe(3010));
    }

    [Fact]
    public void Print_settings_round_trip_and_clamp_discovery_options()
    {
        var s = new PrintSettings { ScanParallelism = 5000, ConnectTimeoutMs = 5, SnmpCommunity = "  " };
        var o = s.ToDiscoveryOptions();
        Assert.Equal(256, o.MaxParallelism);
        Assert.Equal(100, o.ConnectTimeoutMs);
        Assert.Equal("public", o.SnmpCommunity);
        s.RememberRange("10.1.0.0/24");
        s.RememberRange("10.2.0.0/24");
        s.RememberRange("10.1.0.0/24");
        Assert.Equal(new[] { "10.1.0.0/24", "10.2.0.0/24" }, s.RecentRanges);
        Assert.True(new PrintSettings { SnmpCommunity = "corp" }.Save());
        Assert.Equal("corp", PrintSettings.Load().SnmpCommunity);
        Assert.StartsWith(AppPaths.Root, PrintSettings.FilePath);
    }
}
