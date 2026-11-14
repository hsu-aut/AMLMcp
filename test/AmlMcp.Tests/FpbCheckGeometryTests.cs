using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbCheckGeometryTests
{
    private static readonly XNamespace C = AmlModel.C;
    private static FpbPack Pack => FpbPack.Default();

    private static XElement Written(FpbProcessSpec spec) =>
        CaexWriter.Document(SpecCompletion.Complete(FpbTranslator.Translate(spec, Pack, "lib.aml")), "written.aml");

    private static string CasesDir
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "test", "fpb-oracle"))) dir = dir.Parent;
            return Path.Combine(dir!.FullName, "test", "fpb-oracle", "cases");
        }
    }

    public static IEnumerable<object[]> Cases() =>
        Directory.GetFiles(CasesDir, "*.json").Where(f => !f.EndsWith(".expected.json"))
            .Select(f => new object[] { Path.GetFileNameWithoutExtension(f) }).OrderBy(c => (string)c[0], StringComparer.Ordinal);

    private static string[] Geometry(XElement root) =>
        FpbCheck.Run(FpbTestDocuments.Model(root), Pack).Findings.Select(f => f.Rule)
            .Where(r => r is "B1" or "B2" or "B3" or "B6").OrderBy(r => r, StringComparer.Ordinal).ToArray();

    private static XElement ById(XElement root, string id) =>
        root.Descendants(C + "InternalElement").First(e => (string?)e.Attribute("ID") == id);

    private static XElement Attr(XElement e, string name) =>
        e.Elements(C + "Attribute").First(a => (string?)a.Attribute("Name") == name);

    private static void Place(XElement e, double x, double y, double? w = null, double? h = null)
    {
        var view = Attr(e, "ViewInformation");
        var pos = Attr(view, "position");
        Attr(pos, "x").Element(C + "Value")!.Value = x.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Attr(pos, "y").Element(C + "Value")!.Value = y.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (w is { } ww) Attr(view, "width").Element(C + "Value")!.Value = ww.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (h is { } hh) Attr(view, "height").Element(C + "Value")!.Value = hh.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static XElement GoodProcess(out XElement limit, out XElement state, out XElement op, out XElement res)
    {
        var p = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600);
        limit = FpbTestDocuments.Obj("systemLimit", "p-l", "Limit", 20, 20, 700, 500);
        state = FpbTestDocuments.Obj("product", "p-a", "A", 100, 40, 120, 60);
        var b = FpbTestDocuments.Obj("product", "p-b", "B", 100, 400, 120, 60);
        op = FpbTestDocuments.Obj("operator", "p-o", "Op", 100, 200, 150, 80);
        res = FpbTestDocuments.Obj("resource", "p-r", "Res", 400, 700, 100, 60);
        p.Add(limit, state, b, op, res);
        FpbTestDocuments.Flow(p, "f1", state, op);
        FpbTestDocuments.Flow(p, "f2", op, b);
        FpbTestDocuments.Flow(p, "u1", op, res, "usage");
        return FpbTestDocuments.Root(p);
    }

    [Fact]
    public void A_hand_built_process_has_no_geometry_finding()
    {
        var root = GoodProcess(out _, out _, out _, out _);
        Assert.Empty(Geometry(root));
    }

    [Fact]
    public void A_written_process_has_no_geometry_finding()
    {
        Assert.Empty(Geometry(Written(FpbProcessSpecTests.Sound())));
        foreach (var o in Cases())
        {
            var name = (string)o[0];
            var spec = JsonSerializer.Deserialize<FpbProcessSpec>(File.ReadAllText(Path.Combine(CasesDir, name + ".json")),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.True(Geometry(Written(spec)).Length == 0, name);
        }
    }

    [Fact]
    public void A_state_far_outside_the_limit_is_B1()
    {
        var root = GoodProcess(out _, out var a, out _, out _);
        Place(a, 2000, 40);
        Assert.Equal(new[] { "B1" }, Geometry(root));
    }

    [Fact]
    public void A_state_with_its_centre_on_the_border_is_no_B1()
    {
        var root = GoodProcess(out _, out var a, out _, out _);
        Place(a, 100, -10);   // centre y 20 = upper edge
        Assert.Empty(Geometry(root));
    }

    [Fact]
    public void An_operator_half_outside_is_B2()
    {
        var root = GoodProcess(out _, out _, out var op, out _);
        Place(op, 650, 200);
        Assert.Equal(new[] { "B2" }, Geometry(root));
    }

    [Fact]
    public void A_resource_inside_the_limit_is_B3()
    {
        var root = GoodProcess(out _, out _, out _, out var res);
        Place(res, 400, 300);
        Assert.Equal(new[] { "B3" }, Geometry(root));
    }

    private static XElement TwoProcesses(double blankY, double drilledY)
    {
        var root = FpbTestDocuments.Decomposed();
        Place(ById(root, "c-1-s1"), 100, blankY);
        Place(ById(root, "c-1-s2"), 100, drilledY);
        return root;
    }

    [Fact]
    public void A_boundary_state_in_the_middle_of_a_decomposition_is_B6()
    {
        var root = TwoProcesses(250, 490);
        Assert.Equal(new[] { "B6" }, Geometry(root));
    }

    [Fact]
    public void A_boundary_state_on_the_upper_border_is_not_B6()
    {
        var root = TwoProcesses(-10, 490);
        Assert.Empty(Geometry(root));
    }

    [Fact]
    public void A_state_in_the_middle_of_a_process_without_parent_is_no_B6()
    {
        var root = GoodProcess(out _, out var a, out _, out _);
        Place(a, 100, 250);
        Assert.Empty(Geometry(root));
    }

    [Fact]
    public void Objects_without_ViewInformation_are_skipped_by_every_geometry_rule()
    {
        foreach (var root in new[] { Written(FpbProcessSpecTests.Sound()), FpbTestDocuments.Decomposed(), TwoProcesses(250, 250) })
        {
            foreach (var v in root.Descendants(C + "Attribute").Where(a => (string?)a.Attribute("Name") == "ViewInformation").ToList())
                v.Remove();
            Assert.Empty(Geometry(root));
        }

        // One missing geometry only silences the rules about that object.
        var one = GoodProcess(out _, out var a, out var op, out var res);
        Place(a, 2000, 40); Place(op, 650, 200); Place(res, 400, 300);
        Attr(a, "ViewInformation").Remove();
        Assert.Equal(new[] { "B2", "B3" }, Geometry(one));
    }
}
