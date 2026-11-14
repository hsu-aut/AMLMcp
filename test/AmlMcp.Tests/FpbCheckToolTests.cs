using System.Reflection;
using System.Text.Json;
using System.Xml.Linq;
using ModelContextProtocol.Server;
using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbCheckToolTests : IDisposable
{
    private static readonly XNamespace C = AmlModel.C;
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "fixtures", "fpd");

    private static string CopyLibrary(string into)
    {
        var lib = Directory.CreateDirectory(Path.Combine(into, "lib")).FullName;
        foreach (var file in Directory.GetFiles(FixtureDir)) File.Copy(file, Path.Combine(lib, Path.GetFileName(file)), overwrite: true);
        return Path.Combine(lib, "VDI_FPD_DomainLibrary_v0.7.aml");
    }

    private DocumentStore Store() => new(ServerOptions.Parse(["--root", _ws.Dir, "--write", _ws.Dir], _ => null));

    private string Target => Path.Combine(_ws.Dir, "drilling.aml");

    private FpbProcessSpec Sound() => FpbProcessSpecTests.Sound() with { Library = CopyLibrary(_ws.Dir) };

    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "test", "fpb-oracle"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("The repository root was not found above the test output.");
        }
    }

    [Fact]
    public void check_fpb_is_a_read_only_idempotent_tool()
    {
        var tool = typeof(AmlTools).GetMethod(nameof(AmlTools.CheckFpb))!.GetCustomAttribute<McpServerToolAttribute>()!;
        Assert.Equal("check_fpb", tool.Name);
        Assert.True(tool.ReadOnly);
        Assert.True(tool.Idempotent);
        Assert.False(tool.Destructive);
        Assert.False(tool.OpenWorld);
    }

    private string WriteWithSecondLimit(DocumentStore store)
    {
        Answer.Ok(AmlTools.WriteFpbProcess(store, Target, Sound(), overwrite: true));
        var doc = XDocument.Load(Target);
        var p = doc.Descendants(C + "InternalElement").First(e => (string?)e.Attribute("Name") == "Drilling"
            && e.Elements(C + "InternalElement").Any());
        p.Add(FpbTestDocuments.Obj("systemLimit", "second-limit", "Second", 5, 5, 50, 50));
        doc.Save(Target);
        return Target;
    }

    [Fact]
    public void It_reports_a_faulty_process_with_rule_ids_and_counts()
    {
        var store = Store();
        var path = WriteWithSecondLimit(store);
        var result = Answer.Ok(AmlTools.CheckFpb(store, path));

        Assert.Contains("A2", Answer.Text(result));
        Assert.Equal(1, Answer.Data(result).GetProperty("errors").GetInt32());
    }

    [Fact]
    public void It_says_so_when_there_is_no_process()
    {
        var path = _ws.Write("plain.aml", """
            <?xml version="1.0" encoding="utf-8"?>
            <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="plain.aml">
              <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
              <InstanceHierarchy Name="Plant"><InternalElement Name="A" ID="a-1" /></InstanceHierarchy>
            </CAEXFile>
            """);
        var result = Answer.Ok(AmlTools.CheckFpb(Store(), path));

        Assert.StartsWith("No FPD process found in plain.aml.", Answer.Text(result));
        Assert.True(Answer.Data(result).GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void It_names_the_rules_it_does_not_check()
    {
        var store = Store();
        Answer.Ok(AmlTools.WriteFpbProcess(store, Target, Sound()));
        var text = Answer.Text(Answer.Ok(AmlTools.CheckFpb(store, Target)));

        Assert.Contains("2 further rule(s) the server does not check, 2 of which the file would answer: X1, X2.", text);
        Assert.Contains("24 rule(s) checked", text);
        Assert.DoesNotContain("E5", text);
    }

    [Fact]
    public void write_fpb_process_notes_a_rule_it_breaks_and_stays_silent_when_clean()
    {
        var store = Store();
        var clean = Answer.Text(Answer.Ok(AmlTools.WriteFpbProcess(store, Target, Sound())));
        Assert.DoesNotContain("rule catalogue", clean);
        Assert.Null(FpbCheck.Note(AmlModel.Load(Target, store.Options), FpbPack.Default()));

        var path = WriteWithSecondLimit(store);
        var model = AmlModel.Load(path, store.Options);
        var note = FpbCheck.Note(model, FpbPack.Default());
        Assert.NotNull(note);
        Assert.Contains("1 error(s)", note);
        Assert.Contains("against the VDI 3682 rule catalogue (A2)", note);
        Assert.Contains("check_fpb lists them", note);
    }

    /// <summary>A sound process of four objects: states A and B, operator Op and resource Res.</summary>
    private static (XElement Root, XElement Process) Good()
    {
        var p = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600);
        var a = FpbTestDocuments.Obj("product", "p-a", "A", 100, 40, 120, 60);
        var b = FpbTestDocuments.Obj("product", "p-b", "B", 100, 400, 120, 60);
        var op = FpbTestDocuments.Obj("operator", "p-o", "Op", 100, 200, 150, 80);
        var res = FpbTestDocuments.Obj("resource", "p-r", "Res", 400, 700, 100, 60);
        p.Add(FpbTestDocuments.Obj("systemLimit", "p-l", "Limit", 20, 20, 700, 500), a, b, op, res);
        FpbTestDocuments.Flow(p, "f1", a, op);
        FpbTestDocuments.Flow(p, "f2", op, b);
        FpbTestDocuments.Flow(p, "u1", op, res, "usage");
        return (FpbTestDocuments.Root(p), p);
    }

    private static FpbCheckInfo Check(XElement root) => FpbCheck.Run(FpbTestDocuments.Model(root), FpbPack.Default());

    [Fact]
    public void A_sound_process_follows_all_rules_without_a_but()
    {
        var info = Check(Good().Root);
        Assert.Empty(info.Findings);
        Assert.Contains("follows all", AmlTools.FpbCheckText(info));
        Assert.DoesNotContain("did not look at", AmlTools.FpbCheckText(info));
    }

    // As in FPB.js's own export of the MPS 500 without graphics: every ViewInformation is there, empty.
    [Fact]
    public void Objects_without_geometry_are_counted_and_said_rather_than_passed()
    {
        var root = Good().Root;
        foreach (var value in root.Descendants(C + "Attribute").Where(a => (string?)a.Attribute("Name") == "ViewInformation")
                     .SelectMany(v => v.Descendants(C + "Value")))
            value.Value = "";
        var info = Check(root);
        var text = AmlTools.FpbCheckText(info);

        Assert.Empty(info.Findings);
        Assert.DoesNotContain("follows all", text);
        Assert.Contains("4 object(s) have no geometry or lie in a process whose system limit has none, so B1, B2, B3 and B6 did not look at them.", text);
        Assert.Equal(4, info.ObjectsWithoutGeometry);
        Assert.Equal(0, info.LinksNotRead);
    }

    [Fact]
    public void One_object_without_geometry_is_counted_alone()
    {
        var (root, p) = Good();
        p.Elements(C + "InternalElement").First(e => (string?)e.Attribute("Name") == "Op")
            .Elements(C + "Attribute").First(a => (string?)a.Attribute("Name") == "ViewInformation").Remove();
        var info = Check(root);
        Assert.Equal(1, info.ObjectsWithoutGeometry);
        Assert.Contains("1 object(s) have no geometry", AmlTools.FpbCheckText(info));
    }

    [Fact]
    public void Links_of_a_process_that_are_not_read_are_counted_and_said()
    {
        var (root, p) = Good();
        p.Add(new XElement(C + "InternalLink", new XAttribute("Name", "dangling"),
            new XAttribute("RefPartnerSideA", "f1o"), new XAttribute("RefPartnerSideB", "nowhere")));
        var unknown = FpbTestDocuments.Flow(p, "x", p.Elements(C + "InternalElement").First(e => (string?)e.Attribute("Name") == "A"),
            p.Elements(C + "InternalElement").First(e => (string?)e.Attribute("Name") == "Op"));
        root.Descendants(C + "ExternalInterface").First(i => (string?)i.Attribute("ID") == (string)unknown.Attribute("RefPartnerSideA")!)
            .SetAttributeValue("RefBaseClassPath", "Elsewhere@Lib/Other");
        var info = Check(root);
        var text = AmlTools.FpbCheckText(info);

        Assert.Empty(info.Findings);
        Assert.DoesNotContain("follows all", text);
        Assert.Contains("2 link(s) in the processes were not read as a flow or a usage", text);
        Assert.Contains("so no rule looked at them.", text);
        Assert.Equal(2, info.LinksNotRead);
        Assert.Equal(0, info.ObjectsWithoutGeometry);
    }

    [Fact]
    public void A_link_outside_every_process_is_not_counted()
    {
        var (root, _) = Good();
        var plant = new XElement(C + "InternalElement", new XAttribute("Name", "Plant"), new XAttribute("ID", "plant"),
            new XElement(C + "ExternalInterface", new XAttribute("Name", "i1"), new XAttribute("ID", "plant-i1")),
            new XElement(C + "ExternalInterface", new XAttribute("Name", "i2"), new XAttribute("ID", "plant-i2")),
            new XElement(C + "InternalLink", new XAttribute("Name", "own"),
                new XAttribute("RefPartnerSideA", "plant-i1"), new XAttribute("RefPartnerSideB", "plant-i2")));
        root.Element(C + "InstanceHierarchy")!.Add(plant);
        Assert.Equal(0, Check(root).LinksNotRead);
    }

    public static IEnumerable<object[]> Cases() =>
        Directory.GetFiles(Path.Combine(RepoRoot, "test", "fpb-oracle", "cases"), "*.json").Where(f => !f.EndsWith(".expected.json"))
            .Select(f => new object[] { Path.GetFileNameWithoutExtension(f) }).OrderBy(c => (string)c[0], StringComparer.Ordinal);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Every_document_the_server_writes_has_no_error(string name)
    {
        var cases = Path.Combine(RepoRoot, "test", "fpb-oracle", "cases");
        var spec = JsonSerializer.Deserialize<FpbProcessSpec>(File.ReadAllText(Path.Combine(cases, name + ".json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        spec = spec with { Library = Path.GetFullPath(Path.Combine(cases, spec.Library)) };
        var store = new DocumentStore(ServerOptions.Parse(["--root", RepoRoot, "--root", _ws.Dir, "--write", _ws.Dir], _ => null));
        var target = Path.Combine(_ws.Dir, name + ".aml");

        Answer.Ok(AmlTools.WriteFpbProcess(store, target, spec));
        var result = Answer.Ok(AmlTools.CheckFpb(store, target));

        Assert.Equal(0, Answer.Data(result).GetProperty("errors").GetInt32());
        // and every rule saw all of it
        Assert.Equal(0, Answer.Data(result).GetProperty("objectsWithoutGeometry").GetInt32());
        Assert.Equal(0, Answer.Data(result).GetProperty("linksNotRead").GetInt32());
    }

    [Fact]
    public void The_server_instructions_name_check_fpb()
    {
        Assert.Contains("check_fpb", ServerInstructions.For(ServerOptions.Default));
    }
}
