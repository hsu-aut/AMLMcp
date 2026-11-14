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

        Assert.Contains("E5, X1, X2", text);
        Assert.Contains("rule(s) checked", text);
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
    }

    [Fact]
    public void The_server_instructions_name_check_fpb()
    {
        Assert.Contains("check_fpb", ServerInstructions.For(ServerOptions.Default));
    }
}
