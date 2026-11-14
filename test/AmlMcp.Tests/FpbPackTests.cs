using Xunit;

namespace AmlMcp.Tests;

public class FpbPackTests
{
    private static readonly string PackFile = Path.Combine(AppContext.BaseDirectory, "packs", "vdi3682", "pack.json");
    private static readonly string LibraryFile = Path.Combine(AppContext.BaseDirectory, "fixtures", "fpd", "VDI_FPD_DomainLibrary_v0.7.aml");

    private static readonly string[] Parts =
        { "process", "systemLimit", "operator", "product", "energy", "information", "resource" };

    [Fact]
    public void The_pack_names_a_class_for_every_part_of_a_process()
    {
        var pack = FpbPack.Load(PackFile);
        foreach (var part in Parts)
        {
            Assert.False(string.IsNullOrWhiteSpace(pack.ClassOf(part)), part);
            Assert.False(string.IsNullOrWhiteSpace(pack.RoleOf(part)), part);
        }
        Assert.Equal("VDI_FPD_DomainLibrary_v0.7.aml", pack.LibraryFileName);
        Assert.Equal(3, pack.Dependencies.Count);
    }

    [Fact]
    public void Every_path_the_pack_names_exists_in_the_library()
    {
        var pack = FpbPack.Load(PackFile);
        var library = AmlModel.Load(LibraryFile);
        Assert.Empty(pack.Verify(library));
    }

    [Fact]
    public void A_pack_naming_a_class_the_library_lacks_says_which()
    {
        using var workspace = new Workspace();
        var typo = File.ReadAllText(PackFile).Replace("FPD_ProcessOperator", "FPD_ProcessOperater");
        var pack = FpbPack.Load(workspace.Write("pack.json", typo));
        var missing = pack.Verify(AmlModel.Load(LibraryFile));
        Assert.Contains(missing, m => m.Contains("FPD_ProcessOperater"));
        Assert.DoesNotContain(missing, m => m.Contains("FPD_Product"));
    }

    [Fact]
    public void Flow_kinds_map_to_the_interface_pairs_of_the_library()
    {
        var pack = FpbPack.Load(PackFile);
        Assert.Equal(new FpbFlowKind("VDI_FPD_InterfaceClassLib/FPD_FlowOut", "VDI_FPD_InterfaceClassLib/FPD_FlowIn"), pack.Flow("normal"));
        var usage = pack.Flow("usage");
        Assert.Equal("VDI_FPD_InterfaceClassLib/FPD_Usage", usage.Out);
        Assert.Equal(usage.Out, usage.In);
        Assert.EndsWith("FPD_AlternativeFlowIn", pack.Flow("alternative").In);
        Assert.EndsWith("FPD_ParallelFlowOut", pack.Flow("parallel").Out);
    }

    [Fact]
    public void The_pack_travels_inside_the_server()
    {
        // A single-file publish leaves loose files behind, so the default pack is embedded.
        var embedded = FpbPack.Default();
        var file = FpbPack.Load(PackFile);
        foreach (var part in Parts) Assert.Equal(file.ClassOf(part), embedded.ClassOf(part));
        Assert.Equal(file.LibraryFileName, embedded.LibraryFileName);
        Assert.Equal(file.Dependencies, embedded.Dependencies);
    }

    [Fact]
    public void The_pack_names_refObj_and_the_types_derived_from_it_in_the_order_FPB_js_reads_them()
    {
        string[] expected = ["refObj", "refBaseObj", "refAspectObj", "refDetailObj", "refAbstractObj"];
        Assert.Equal(expected, FpbPack.Load(PackFile).RefObjAttributes);
        Assert.Equal(expected, FpbPack.Default().RefObjAttributes);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("[]")]
    public void A_pack_without_the_refObj_attributes_is_refused_by_name(string? value)
    {
        using var workspace = new Workspace();
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(PackFile))!.AsObject();
        json.Remove("refObjAttributes");
        if (value is not null) json["refObjAttributes"] = System.Text.Json.Nodes.JsonNode.Parse(value);
        var ex = Assert.Throws<InvalidOperationException>(() => FpbPack.Load(workspace.Write("pack.json", json.ToJsonString())));
        Assert.Contains("refObjAttributes", ex.Message);
    }

    [Fact]
    public void The_pack_names_the_attributes_FPB_js_reads_a_validity_limit_by()
    {
        // CaexToFpbJson.js parseCharacteristics and readValidityLimits
        var expected = new FpbCharacteristicNames("Characteristics", "Characteristic", "Category", "shortName", "longName",
            "DescriptiveElement", "validityLimits", "validityLimit", "limitType", "from", "to");
        Assert.Equal(expected, FpbPack.Load(PackFile).CharacteristicAttributes);
        Assert.Equal(expected, FpbPack.Default().CharacteristicAttributes);
    }

    [Theory]
    [InlineData(null, "characteristicAttributes")]
    [InlineData("[]", "characteristicAttributes")]
    [InlineData("""{ "characteristics": "Characteristics" }""", "validityLimits")]
    [InlineData("""{ "characteristics": "Characteristics", "characteristicPrefix": "Characteristic", "category": "Category", "shortName": "shortName", "longName": "longName", "descriptiveElement": "DescriptiveElement", "validityLimits": " ", "validityLimitPrefix": "validityLimit", "limitType": "limitType", "from": "from", "to": "to" }""", "validityLimits")]
    public void A_pack_without_the_characteristic_attributes_is_refused_by_name(string? value, string named)
    {
        using var workspace = new Workspace();
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(PackFile))!.AsObject();
        json.Remove("characteristicAttributes");
        if (value is not null) json["characteristicAttributes"] = System.Text.Json.Nodes.JsonNode.Parse(value);
        var ex = Assert.Throws<InvalidOperationException>(() => FpbPack.Load(workspace.Write("pack.json", json.ToJsonString())));
        Assert.Contains("characteristicAttributes", ex.Message);
        Assert.Contains(named, ex.Message);
    }

    [Fact]
    public void An_unknown_part_is_refused_by_name()
    {
        var pack = FpbPack.Load(PackFile);
        var ex = Assert.Throws<ArgumentException>(() => pack.ClassOf("gearbox"));
        Assert.Contains("gearbox", ex.Message);
    }

    // A guard, not a behaviour: it passes from the start and must keep passing through every
    // later task. The vocabulary of the standard lives in the pack file; the engine has none.
    [Fact]
    public void No_FPD_name_appears_in_the_engine()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "AmlMcp"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var offenders = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "src", "AmlMcp"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") &&
                        !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
            .Where(f => File.ReadAllText(f).Contains("FPD_"))
            .ToList();
        Assert.Empty(offenders);
    }
}
