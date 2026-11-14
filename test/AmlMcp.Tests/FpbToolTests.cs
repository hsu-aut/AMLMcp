using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbToolTests : IDisposable
{
    private readonly Workspace _ws = new();
    private readonly Workspace _outside = new();

    public void Dispose()
    {
        _ws.Dispose();
        _outside.Dispose();
    }

    private static string FixtureDir => Path.Combine(AppContext.BaseDirectory, "fixtures", "fpd");

    private static string CopyLibrary(string into)
    {
        var lib = Directory.CreateDirectory(Path.Combine(into, "lib")).FullName;
        foreach (var file in Directory.GetFiles(FixtureDir)) File.Copy(file, Path.Combine(lib, Path.GetFileName(file)));
        return Path.Combine(lib, "VDI_FPD_DomainLibrary_v0.7.aml");
    }

    private DocumentStore Store(bool mayWrite = true) =>
        new(ServerOptions.Parse(
            mayWrite ? new[] { "--root", _ws.Dir, "--write", _ws.Dir } : new[] { "--root", _ws.Dir }, _ => null));

    private string Target => Path.Combine(_ws.Dir, "drilling.aml");

    private FpbProcessSpec Sound(string? library = null) =>
        FpbProcessSpecTests.Sound() with { Library = library ?? CopyLibrary(_ws.Dir) };

    [Fact]
    public void A_process_is_written_and_reads_back_as_a_process()
    {
        var store = Store();
        var result = AmlTools.WriteFpbProcess(store, Target, Sound());

        var text = Answer.Text(Answer.Ok(result));
        Assert.StartsWith("FPB process 'Drilling': 1 operator, 3 states, 1 resource", text);
        Assert.True(File.Exists(Target));
        var model = AmlModel.Load(Target, store.Options);
        Assert.Empty(Structured.Check(model).Problems);
        var process = model.FindByPath("Drilling/Drilling");
        Assert.NotNull(process);
        Assert.EndsWith("FPD_Process", AmlModel.SystemUnitClassOf(process!));
        Assert.NotNull(Answer.Data(result));
    }

    [Fact]
    public void A_preview_writes_nothing()
    {
        var result = AmlTools.WriteFpbProcess(Store(), Target, Sound(), preview: true);

        Assert.Contains("Preview: nothing was written", Answer.Text(Answer.Ok(result)));
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void A_faulty_description_is_refused_and_nothing_is_written()
    {
        var spec = Sound() with { Operators = Array.Empty<FpbOperatorSpec>(), Resources = new[] { new FpbResourceSpec("Drill press") } };
        var result = AmlTools.WriteFpbProcess(Store(), Target, spec);

        var error = Answer.Error(result);
        Assert.Contains("no operator", error);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void A_library_outside_the_read_fence_is_refused_by_name()
    {
        var elsewhere = CopyLibrary(_outside.Dir);
        var result = AmlTools.WriteFpbProcess(Store(), Target, Sound(elsewhere));

        var error = Answer.Error(result);
        Assert.Contains(elsewhere, error);
        Assert.Contains("read", error);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void A_library_that_is_not_there_is_refused_by_name()
    {
        var missing = Path.Combine(_ws.Dir, "nowhere", "VDI_FPD_DomainLibrary_v0.7.aml");
        var error = Answer.Error(AmlTools.WriteFpbProcess(Store(), Target, Sound(missing)));

        Assert.Contains(missing, error);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void A_library_without_the_classes_the_pack_names_is_refused()
    {
        var library = CopyLibrary(_ws.Dir);
        File.WriteAllText(library, File.ReadAllText(library).Replace("FPD_ProcessOperator", "FPD_Gizmo"));
        var error = Answer.Error(AmlTools.WriteFpbProcess(Store(), Target, Sound(library)));

        Assert.Contains("FPD_ProcessOperator", error);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void Writing_needs_a_write_directory()
    {
        var error = Answer.Error(AmlTools.WriteFpbProcess(Store(mayWrite: false), Target, Sound()));

        Assert.Contains("--write", error);
        Assert.False(File.Exists(Target));
    }

    [Fact]
    public void The_tool_is_named_in_the_server_instructions()
    {
        var options = ServerOptions.Parse(new[] { "--write", _ws.Dir }, _ => null);
        Assert.Contains("write_fpb_process", ServerInstructions.For(options));
        Assert.DoesNotContain("write_fpb_process", ServerInstructions.For(ServerOptions.Default));
    }

    [Fact]
    public void The_description_with_umlauts_and_spaces_is_written_and_reads_back()
    {
        var spec = new FpbProcessSpec("Gehäuse prüfen", CopyLibrary(_ws.Dir),
            new[] { new FpbStateSpec("Altgerät", "Product"), new FpbStateSpec("Zerlegtes Gerät", "Product") },
            new[] { new FpbOperatorSpec("Notebook zerlegen", new[] { new FpbFlowSpec("Altgerät") }, new[] { new FpbFlowSpec("Zerlegtes Gerät") }) });
        var store = Store();

        Answer.Ok(AmlTools.WriteFpbProcess(store, Target, spec));

        var model = AmlModel.Load(Target, store.Options);
        Assert.Empty(Structured.Check(model).Problems);
        Assert.NotNull(model.FindByPath("Gehäuse prüfen/Gehäuse prüfen/Notebook zerlegen"));
    }
}
