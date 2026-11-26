using System.Net;
using System.Text;
using SpokaPilote.Core.Printers;
using SpokaPrint.Engine.Discovery;
using SpokaPrint.Engine.Export;

namespace SpokaPrint.Tests;

public class DiscoveryTargetsTests
{
    private static IReadOnlyList<IPAddress> NoDns(string _) => Array.Empty<IPAddress>();

    [Fact]
    public void Cidr_ranges_and_single_addresses_are_expanded_without_duplicates()
    {
        var plan = DiscoveryTargets.Parse(new[] { "10.1.0.0/30", "10.1.0.2", "10.2.0.10-10.2.0.12", "10.3.0.250-252" }, NoDns);
        Assert.Equal(new[] { "10.1.0.1", "10.1.0.2", "10.2.0.10", "10.2.0.11", "10.2.0.12", "10.3.0.250", "10.3.0.251", "10.3.0.252" },
            plan.Addresses.Select(a => a.ToString()));
        Assert.Equal(4, plan.Ranges.Count);
        Assert.Empty(plan.Warnings);
    }

    [Fact]
    public void A_host_address_with_a_prefix_is_understood_as_its_subnet()
    {
        var plan = DiscoveryTargets.Parse(new[] { "192.168.5.77/24" }, NoDns);
        Assert.Equal(254, plan.Count);
        Assert.Equal("192.168.5.0/24", plan.Ranges.Single());
        Assert.Single(plan.Warnings);
    }

    [Fact]
    public void Too_large_or_invalid_ranges_are_refused_never_truncated()
    {
        var ex = Assert.Throws<FormatException>(() => DiscoveryTargets.Parse(new[] { "10.0.0.0/8", "10.1.0.300", "10.2.0.9-10.2.0.1", "2001:db8::1", "pas une plage!" }, NoDns));
        Assert.Contains("/8", ex.Message);
        Assert.Contains("10.2.0.9-10.2.0.1", ex.Message);
        Assert.Contains("IPv6", ex.Message);
        Assert.Contains("pas", ex.Message);
        Assert.Throws<FormatException>(() => DiscoveryTargets.Parse(new[] { "10.0.0.0/15" }, NoDns));
    }

    [Fact]
    public void Dns_names_are_resolved_and_unknown_names_reported()
    {
        var plan = DiscoveryTargets.Parse(new[] { "imp-lyon.corp.local" }, h => new[] { IPAddress.Parse("10.2.0.40") });
        Assert.Equal("10.2.0.40", plan.Addresses.Single().ToString());
        Assert.Contains("imp-lyon.corp.local", plan.Ranges.Single());
        Assert.Throws<FormatException>(() => DiscoveryTargets.Parse(new[] { "inconnu.corp.local" }, NoDns));
    }

    [Fact]
    public void Free_text_is_split_on_lines_commas_and_comments()
    {
        var specs = DiscoveryTargets.SplitSpecs("10.1.0.0/24, 10.2.0.0/24 # Lyon\n\n# Nantes\r\n10.3.0.15;10.3.0.16");
        Assert.Equal(new[] { "10.1.0.0/24", "10.2.0.0/24", "10.3.0.15", "10.3.0.16" }, specs);
    }

    [Theory]
    [InlineData("10.1.2.3", true)]
    [InlineData("10.1.2", false)]
    [InlineData("10.1.2.256", false)]
    [InlineData("10.1.2.3.4", false)]
    [InlineData(" 10.1.2.3 ", true)]
    public void Strict_ipv4_parsing(string text, bool ok) => Assert.Equal(ok, DiscoveryTargets.TryParseIPv4(text, out _));
}

public class PrinterStatusTests
{
    private static SnmpVarBind Str(string oid, string text) => new(oid, 0x04, Encoding.ASCII.GetBytes(text));
    private static SnmpVarBind Int(string oid, long value) => new(oid, 0x02, value is >= -128 and <= 127 ? new[] { unchecked((byte)value) } : BitConverter.GetBytes((int)value).Reverse().ToArray());

    [Fact]
    public void Supplies_page_count_state_alerts_and_mac_are_interpreted()
    {
        var scalars = new[]
        {
            new SnmpVarBind(SnmpClient.PrtMarkerLifeCount, 0x41, new byte[] { 0x02, 0xCF, 0xA9 }),          // 184 233
            Int(SnmpClient.HrPrinterStatus, 3),
            new SnmpVarBind(SnmpClient.HrPrinterDetectedErrorState, 0x04, new byte[] { 0x24, 0x00 }),     // bits 2 et 5 : toner bas, bourrage
        };
        string D(int i) => SnmpClient.PrtMarkerSuppliesDescription + ".1." + i;
        string M(int i) => SnmpClient.PrtMarkerSuppliesMaxCapacity + ".1." + i;
        string L(int i) => SnmpClient.PrtMarkerSuppliesLevel + ".1." + i;
        string T(int i) => SnmpClient.PrtMarkerSuppliesType + ".1." + i;
        string C(int i) => SnmpClient.PrtMarkerSuppliesClass + ".1." + i;
        var supplies = new[]
        {
            Str(D(1), "Black  Toner"), Int(M(1), 200), Int(L(1), 80), Int(T(1), 3), Int(C(1), 3),
            Str(D(2), "Waste Toner Box"), Int(M(2), 100), Int(L(2), 70), Int(T(2), 4), Int(C(2), 4),
            Str(D(10), "Drum Unit"), Int(M(10), -2), Int(L(10), -3), Int(T(10), 9), Int(C(10), 3),
        };
        var macs = new[] { new SnmpVarBind(SnmpClient.IfPhysAddress + ".1", 0x04, Array.Empty<byte>()), new SnmpVarBind(SnmpClient.IfPhysAddress + ".2", 0x04, new byte[] { 0x00, 0x17, 0xC8, 0x2A, 0x11, 0x21 }) };

        var s = PrinterStatusReader.Interpret(scalars, supplies, macs);
        Assert.Equal(184_233, s.PageCount);
        Assert.Equal("prête", s.State);
        Assert.Equal(new[] { "toner bas", "bourrage papier" }, s.Alerts);
        Assert.Equal("00:17:C8:2A:11:21", s.MacAddress);
        Assert.Equal(3, s.Supplies.Count);
        Assert.Equal(("Black Toner", SupplyKind.Toner, 40), (s.Supplies[0].Description, s.Supplies[0].Kind, s.Supplies[0].Percent!.Value));
        Assert.True(s.Supplies[1].IsReceptacle);
        Assert.Equal("Waste Toner Box 70 % libre", s.Supplies[1].Label);
        Assert.Equal(SupplyKind.Drum, s.Supplies[2].Kind);                // index 10 après 2 (ordre numérique)
        Assert.True(s.Supplies[2].SomeRemaining);
        Assert.Null(s.Supplies[2].Percent);
        Assert.Equal(40, s.LowestPercent);
    }

    [Fact]
    public void Missing_values_do_not_invent_data()
    {
        var s = PrinterStatusReader.Interpret(
            new[] { new SnmpVarBind(SnmpClient.PrtMarkerLifeCount, 0x81, Array.Empty<byte>()) }, Array.Empty<SnmpVarBind>(), Array.Empty<SnmpVarBind>());
        Assert.Null(s.PageCount);
        Assert.Null(s.State);
        Assert.Empty(s.Supplies);
        Assert.Null(s.MacAddress);
    }

    [Theory]
    [InlineData(5L, null, SupplyKind.Ink)]
    [InlineData(null, "Cartouche de toner noir", SupplyKind.Toner)]
    [InlineData(1L, "Bac de récupération", SupplyKind.WasteToner)]
    [InlineData(1L, "Fuser Kit", SupplyKind.Fuser)]
    public void Supply_kind_from_type_or_description(long? type, string? description, SupplyKind expected) =>
        Assert.Equal(expected, PrinterStatusReader.KindOf(type, description));
}

public class ExportTests
{
    [Fact]
    public void Csv_quotes_when_needed_and_neutralizes_formulas()
    {
        Assert.Equal("simple", Csv.Escape("simple", ';'));
        Assert.Equal("\"a;b\"", Csv.Escape("a;b", ';'));
        Assert.Equal("\"dit \"\"bonjour\"\"\"", Csv.Escape("dit \"bonjour\"", ';'));
        Assert.Equal("'=HYPERLINK(\"x\")", Csv.Escape("=HYPERLINK(\"x\")", ',').Trim('"').Replace("\"\"", "\""));
        Assert.Equal("-3", Csv.Escape("-3", ';')); // nombre négatif conservé
        Assert.Equal("", Csv.Escape(null, ';'));
    }

    [Fact]
    public void Discovery_csv_has_one_column_per_header()
    {
        var printer = new NetworkPrinter
        {
            Address = "192.0.2.21", Model = "TASKalfa 3253ci", Manufacturer = "KYOCERA", Location = "Paris; RDC", PageCount = 1200, OpenPorts = { 9100, 631 },
            Supplies = { new SupplyLevel { Description = "Black Toner", Kind = SupplyKind.Toner, Percent = 12 } },
        };
        var row = DiscoveryExport.Rows(new[] { printer }).Single();
        Assert.Equal(DiscoveryExport.Headers.Length, row.Count);
        var csv = Csv.Build(DiscoveryExport.Headers, new[] { row });
        Assert.Contains("\"Paris; RDC\"", csv);
        Assert.Contains("RAW 9100, IPP", csv);
        Assert.Contains(";12;", csv);
    }

    [Fact]
    public void Discovery_result_round_trips_through_json()
    {
        var result = new DiscoveryResult
        {
            Ranges = { "192.0.2.0/24" }, AddressesScanned = 254,
            Printers = { new NetworkPrinter { Address = "192.0.2.21", Model = "M507", Supplies = { new SupplyLevel { Description = "Toner", Kind = SupplyKind.WasteToner, IsReceptacle = true, Percent = 80 } } } },
        };
        var back = DiscoveryResult.Parse(result.ToJson());
        Assert.Equal("192.0.2.21", back.Printers.Single().Address);
        Assert.Equal(SupplyKind.WasteToner, back.Printers.Single().Supplies.Single().Kind);
        Assert.Contains("\"wasteToner\"", result.ToJson());
        Assert.Throws<FormatException>(() => DiscoveryResult.Parse("{ pas du json"));
    }
}
