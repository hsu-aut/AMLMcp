using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// E5: in a validity limit the lower one is not above the upper one, as FPB.js's model checker
/// decides it (ModelChecker.js checkLimits, limitNumber, limitWord) on the texts its AML importer
/// hands it. The expected numbers are what JavaScript's Number() makes of the texts.
/// </summary>
public sealed class FpbCheckLimitTests
{
    private static readonly XNamespace C = AmlModel.C;
    private static FpbPack Pack => FpbPack.Default();

    private sealed class Doc
    {
        public XElement P = null!, A = null!, B = null!, Op = null!, Res = null!, Root = null!;
    }

    /// <summary>A sound process: states A (in) and B (out), operator Op and resource Res.</summary>
    private static Doc Good()
    {
        var d = new Doc
        {
            P = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600),
            A = FpbTestDocuments.Obj("product", "p-a", "A", 100, 40, 120, 60),
            B = FpbTestDocuments.Obj("product", "p-b", "B", 100, 400, 120, 60),
            Op = FpbTestDocuments.Obj("operator", "p-o", "Op", 100, 200, 150, 80),
            Res = FpbTestDocuments.Obj("resource", "p-r", "Res", 400, 700, 100, 60),
        };
        d.P.Add(FpbTestDocuments.Obj("systemLimit", "p-l", "Limit", 20, 20, 700, 500), d.A, d.B, d.Op, d.Res);
        FpbTestDocuments.Flow(d.P, "f1", d.A, d.Op);
        FpbTestDocuments.Flow(d.P, "f2", d.Op, d.B);
        FpbTestDocuments.Flow(d.P, "u1", d.Op, d.Res, "usage");
        d.Root = FpbTestDocuments.Root(d.P);
        return d;
    }

    private static FpbCheckInfo Check(XElement root) => FpbCheck.Run(FpbTestDocuments.Model(root), Pack);

    private static string[] Ids(XElement root) => Check(root).Findings.Select(f => f.Rule).OrderBy(r => r, StringComparer.Ordinal).ToArray();

    private static XElement Limited(string? shortName, params (string? Type, string? From, string? To)[] limits) =>
        FpbTestDocuments.Characteristic("Characteristic_1", shortName, limits);

    [Fact]
    public void A_lower_limit_above_the_upper_one_is_E5()
    {
        var d = Good();
        FpbTestDocuments.AddCharacteristics(d.A, Limited("Temp", ("acceptance region", "10", "5")));

        var info = Check(d.Root);
        var finding = Assert.Single(info.Findings);
        Assert.Equal("E5", finding.Rule);
        Assert.Equal("error", finding.Severity);
        Assert.Equal("Lower limit not above upper limit", finding.Title);
        Assert.Equal("Characteristic Temp of \"A\", acceptance region: lower limit 10 is above upper limit 5.", finding.Message);
        Assert.Equal(FpbReader.Read(FpbTestDocuments.Model(d.Root), Pack).Single().States.Single(s => s.Name == "A").Path, finding.Where);
        Assert.False(info.Ok);
    }

    [Fact]
    public void Limits_in_order_or_equal_are_no_finding()
    {
        var d = Good();
        FpbTestDocuments.AddCharacteristics(d.A, Limited("Temp", ("acceptance region", "5", "5"), (null, "1", "2"), (null, "-0", "0"), (null, "1.e5", "100000")));
        Assert.Empty(Ids(d.Root));
    }

    [Fact]
    public void Every_reversed_limit_of_every_state_operator_and_resource_is_one_finding()
    {
        var d = Good();
        FpbTestDocuments.AddCharacteristics(d.A, Limited("Temp", (null, "10", "5"), (null, "3", "1")), Limited("Druck", (null, "2", "1")));
        FpbTestDocuments.AddCharacteristics(d.Op, Limited("Torque", (null, "2,5", "1,5")));
        FpbTestDocuments.AddCharacteristics(d.Res, Limited("Speed", (null, "0x10", "5")));
        var findings = Check(d.Root).Findings;
        Assert.Equal(5, findings.Count(f => f.Rule == "E5"));
        Assert.Equal(3, findings.Count(f => f.Rule == "E5" && f.Message.Contains("of \"A\"")));
        Assert.Single(findings, f => f.Message == "Characteristic Torque of \"Op\", validity limit: lower limit 2.5 is above upper limit 1.5.");
        Assert.Single(findings, f => f.Message == "Characteristic Speed of \"Res\", validity limit: lower limit 16 is above upper limit 5.");
    }

    [Fact]
    public void A_limit_that_is_not_a_number_is_not_compared()
    {
        var d = Good();
        FpbTestDocuments.AddCharacteristics(d.A, Limited("Temp",
            (null, "abc", "5"), (null, "", "5"), (null, "10", null), (null, null, "-10"), (null, "Infinity", "5"),
            (null, "10 kg", "5"), (null, "-0x10", "-20"), (null, "1,000,5", "1"), (null, "1e400", "5")));
        Assert.Empty(Ids(d.Root));
    }

    [Fact]
    public void The_characteristic_is_named_by_its_short_name_its_long_name_or_its_position()
    {
        var d = Good();
        var longNamed = Limited(null, (null, "2", "1"));
        longNamed.Element(C + "Attribute")!.Add(FpbTestDocuments.Attribute("longName", "  Temperature  "));
        FpbTestDocuments.AddCharacteristics(d.A,
            Limited("  Mass ", (null, "2", "1")),
            longNamed,
            Limited(null, (null, "2", "1")),
            Limited(" ", (null, "2", "1")));
        var messages = Check(d.Root).Findings.Select(f => f.Message).ToList();
        Assert.Contains("Characteristic Mass of \"A\", validity limit: lower limit 2 is above upper limit 1.", messages);
        Assert.Contains("Characteristic Temperature of \"A\", validity limit: lower limit 2 is above upper limit 1.", messages);
        Assert.Contains("Characteristic 3 of \"A\", validity limit: lower limit 2 is above upper limit 1.", messages);
        Assert.Contains("Characteristic 4 of \"A\", validity limit: lower limit 2 is above upper limit 1.", messages);
    }

    [Fact]
    public void The_copies_of_a_state_are_one_object_reported_once_at_the_uppermost_layer()
    {
        var root = FpbTestDocuments.Decomposed();
        var blank = root.Descendants(C + "InternalElement").Single(e => (string?)e.Attribute("ID") == "p-1-s1");
        var copy = root.Descendants(C + "InternalElement").Single(e => (string?)e.Attribute("ID") == "c-1-s1");
        FpbTestDocuments.AddCharacteristics(blank, Limited("Temp", (null, "10", "5")));
        FpbTestDocuments.AddCharacteristics(copy, Limited("Temp", (null, "10", "5")));

        var finding = Assert.Single(Check(root).Findings, f => f.Rule == "E5");
        Assert.DoesNotContain("Child", finding.Where);
        Assert.DoesNotContain(Check(root).Findings, f => f.Rule == "F9");
    }

    [Fact]
    public void Of_the_copies_of_a_state_only_the_one_on_the_uppermost_layer_is_read()
    {
        // FPB.js looks at the first copy and passes over the others; F9 says the copies differ.
        var root = FpbTestDocuments.Decomposed();
        var copy = root.Descendants(C + "InternalElement").Single(e => (string?)e.Attribute("ID") == "c-1-s1");
        FpbTestDocuments.AddCharacteristics(copy, Limited("Temp", (null, "10", "5")));

        var rules = Check(root).Findings.Select(f => f.Rule).ToList();
        Assert.DoesNotContain("E5", rules);
        Assert.Contains("F9", rules);
    }

    // What JavaScript's Number() makes of each text after limitNumber trims it and turns the
    // first comma into a point (taken from node, see FpbCheck.LimitNumber).
    [Theory]
    [InlineData("10", 10.0)]
    [InlineData(" 7 ", 7.0)]
    [InlineData("2,5", 2.5)]
    [InlineData("1,5e3", 1500.0)]
    [InlineData(",5", 0.5)]
    [InlineData("5,", 5.0)]
    [InlineData(".5", 0.5)]
    [InlineData("5.", 5.0)]
    [InlineData("1.e5", 100000.0)]
    [InlineData("1E+3", 1000.0)]
    [InlineData("+2", 2.0)]
    [InlineData("-.5e-3", -0.0005)]
    [InlineData("08", 8.0)]
    [InlineData("0x10", 16.0)]
    [InlineData("0X1f", 31.0)]
    [InlineData("0o17", 15.0)]
    [InlineData("0b101", 5.0)]
    [InlineData("0x20000000000001", 9007199254740992.0)]
    [InlineData("1e-400", 0.0)]
    [InlineData("1e-99999999999999999999", 0.0)]
    [InlineData("\u00a07\u00a0", 7.0)]
    [InlineData("\ufeff7", 7.0)]
    [InlineData("\u20057", 7.0)]
    [InlineData("12\u2028", 12.0)]
    [InlineData("1,000,5", null)]
    [InlineData("1.5,5", null)]
    [InlineData("-0x10", null)]
    [InlineData("+0x10", null)]
    [InlineData("0x", null)]
    [InlineData("00x10", null)]
    [InlineData("abc", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("Infinity", null)]
    [InlineData("-Infinity", null)]
    [InlineData("infinity", null)]
    [InlineData("NaN", null)]
    [InlineData("1e400", null)]
    [InlineData("1e99999999999999999999", null)]
    [InlineData("10 kg", null)]
    [InlineData("1 0", null)]
    [InlineData("1_000", null)]
    [InlineData("1e", null)]
    [InlineData("1e+", null)]
    [InlineData(".", null)]
    [InlineData("+", null)]
    [InlineData(".e5", null)]
    [InlineData("\u00857", null)]
    [InlineData("\u180e5", null)]
    [InlineData("\u0663", null)]
    [InlineData("\uff11\uff12", null)]
    public void A_limit_is_read_as_JavaScript_reads_it(string text, double? expected)
    {
        Assert.Equal(expected, FpbCheck.LimitNumber(text));
    }

    [Fact]
    public void A_signed_zero_and_a_very_long_hex_number_are_read_as_JavaScript_reads_them()
    {
        Assert.True(double.IsNegative(FpbCheck.LimitNumber("-0")!.Value));
        Assert.Null(FpbCheck.LimitNumber("0x" + new string('f', 300)));
        Assert.Equal(1152921504606847000.0, FpbCheck.LimitNumber("0b" + new string('1', 60)));
    }

    // String(number) in JavaScript, for the message (taken from node).
    [Theory]
    [InlineData(1e21, "1e+21")]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(123456789012345680000.0, "123456789012345680000")]
    [InlineData(1e-7, "1e-7")]
    [InlineData(1e-6, "0.000001")]
    [InlineData(0.000001234, "0.000001234")]
    [InlineData(1.5e300, "1.5e+300")]
    [InlineData(-0.0, "0")]
    [InlineData(0.30000000000000004, "0.30000000000000004")]
    [InlineData(100.0, "100")]
    [InlineData(2.5, "2.5")]
    [InlineData(-3.75, "-3.75")]
    [InlineData(1e15, "1000000000000000")]
    [InlineData(1.2345e-7, "1.2345e-7")]
    [InlineData(5e-324, "5e-324")]
    [InlineData(1.7976931348623157e308, "1.7976931348623157e+308")]
    [InlineData(9007199254740992.0, "9007199254740992")]
    public void A_number_in_a_message_reads_as_JavaScript_writes_it(double number, string expected)
    {
        Assert.Equal(expected, FpbCheck.JsNumber(number));
    }

    // ModelChecker.js limitWord with regionOf of properties-panel/characteristics/limits.js
    [Theory]
    [InlineData("acceptance region", "acceptance region")]
    [InlineData(" Gutbereich ", "acceptance region")]
    [InlineData("ACCEPTANCE", "acceptance region")]
    [InlineData("permitted rejection region", "permitted rejection region")]
    [InlineData("rejection", "permitted rejection region")]
    [InlineData("Erlaubter Fehlbereich", "permitted rejection region")]
    [InlineData("fehlbereich", "permitted rejection region")]
    [InlineData("  tolerance band ", "tolerance band")]
    [InlineData("", "validity limit")]
    [InlineData("   ", "validity limit")]
    public void The_limit_type_is_named_as_FPB_js_names_it(string limitType, string expected)
    {
        Assert.Equal(expected, FpbCheck.LimitWord(limitType));
    }
}
