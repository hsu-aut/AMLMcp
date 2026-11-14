using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbTranslatorTests : IDisposable
{
    private static readonly XNamespace C = AmlModel.C;
    private static readonly string PackFile = Path.Combine(AppContext.BaseDirectory, "packs", "vdi3682", "pack.json");
    private const string LibraryPath = "lib/VDI_FPD_DomainLibrary_v0.7.aml";

    private readonly Workspace _ws = new();
    public void Dispose() => _ws.Dispose();

    private static FpbPack Pack => FpbPack.Load(PackFile);

    private static FpbFlowSpec[] F(params string[] states) => states.Select(s => new FpbFlowSpec(s)).ToArray();

    /// <summary>
    /// The flow runs from top to bottom, so it leaves an element by its lower edge and enters the
    /// next by its upper edge. A port on a side facing away from its partner draws the flow
    /// across the element.
    /// </summary>
    [Fact]
    public void A_flow_leaves_by_the_lower_edge_and_enters_by_the_upper_edge()
    {
        var process = Process(Render(FpbProcessSpecTests.Sound()));
        var blank = Child(process, "Blank");
        var drill = Child(process, "Drill");

        double Num(XElement e, params string[] path)
        {
            var a = Attr(e, path[0])!;
            for (var i = 1; i < path.Length; i++) a = Attr(a, path[i])!;
            return double.Parse((string)a.Element(C + "Value")!, System.Globalization.CultureInfo.InvariantCulture);
        }
        double PortY(XElement port) => Num(port, "PortCoordinate", "y");
        double Top(XElement e) => Num(e, "ViewInformation", "position", "y");
        double Height(XElement e) => Num(e, "ViewInformation", "height");

        Assert.Equal(Top(blank) + Height(blank), PortY(Interfaces(blank, "FPD_FlowOut").Single()));
        Assert.Equal(Top(drill), PortY(Interfaces(drill, "FPD_FlowIn").First()));
    }

    private static XElement Render(FpbProcessSpec spec) =>
        CaexWriter.Document(SpecCompletion.Complete(FpbTranslator.Translate(spec, Pack, LibraryPath)), "written.aml");

    private static XElement Process(XElement document) =>
        document.Elements(C + "InstanceHierarchy").Single().Elements(C + "InternalElement").Single();

    private static XElement Child(XElement process, string name) =>
        process.Elements(C + "InternalElement").Single(e => (string?)e.Attribute("Name") == name);

    private static XElement? Attr(XElement e, string name) =>
        e.Elements(C + "Attribute").FirstOrDefault(a => (string?)a.Attribute("Name") == name);

    private static string? Member(XElement attribute, string name) =>
        (string?)Attr(attribute, name)?.Element(C + "Value");

    private static IEnumerable<XElement> Interfaces(XElement e, string classSuffix) =>
        e.Elements(C + "ExternalInterface").Where(i => ((string?)i.Attribute("RefBaseClassPath") ?? "").EndsWith(classSuffix));

    [Fact]
    public void The_process_and_everything_in_it_are_direct_children_in_one_hierarchy()
    {
        var spec = FpbProcessSpecTests.Sound();
        var process = Process(Render(spec));

        Assert.EndsWith("FPD_Process", (string)process.Attribute("RefBaseSystemUnitPath")!);
        var names = process.Elements(C + "InternalElement").Select(e => (string)e.Attribute("Name")!).ToList();
        Assert.Equal(new[] { "Drilling", "Blank", "Drilled blank", "Power", "Drill", "Drill press" }.OrderBy(n => n),
                     names.OrderBy(n => n));
        // The system limit is a peer, not a container; nothing is nested any deeper.
        Assert.All(process.Elements(C + "InternalElement"), e => Assert.Empty(e.Elements(C + "InternalElement")));
        Assert.EndsWith("FPD_SystemLimit", (string)Child(process, "Drilling").Attribute("RefBaseSystemUnitPath")!);
    }

    [Fact]
    public void Every_object_carries_all_five_members_of_its_identification()
    {
        var process = Process(Render(FpbProcessSpecTests.Sound()));
        foreach (var e in process.Elements(C + "InternalElement"))
        {
            var name = (string)e.Attribute("Name")!;
            var identification = Attr(e, "Identification");
            Assert.NotNull(identification);
            Assert.Equal(5, identification!.Elements(C + "Attribute").Count());
            Assert.Equal(name, Member(identification, "shortName"));
            Assert.Equal(name, Member(identification, "longName"));
            Assert.Equal(AmlModel.NormId((string)e.Attribute("ID")!), Member(identification, "uniqueIdent"));
            Assert.Equal("1", Member(identification, "versionNumber"));
            Assert.Equal("0", Member(identification, "revisionNumber"));
        }
    }

    [Fact]
    public void Every_object_carries_its_geometry_from_the_arrangement()
    {
        var spec = FpbProcessSpecTests.Sound();
        var arrangement = FpbLayout.Arrange(spec);
        var process = Process(Render(spec));

        void Check(string name, FpbBox box)
        {
            var view = Attr(Child(process, name), "ViewInformation")!;
            var position = Attr(view, "position")!;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            Assert.Equal(box.X, double.Parse(Member(position, "x")!, inv));
            Assert.Equal(box.Y, double.Parse(Member(position, "y")!, inv));
            Assert.Equal(box.Width, double.Parse(Member(view, "width")!, inv));
            Assert.Equal(box.Height, double.Parse(Member(view, "height")!, inv));
        }
        foreach (var (name, box) in arrangement.States) Check(name, box);
        foreach (var (name, box) in arrangement.Operators) Check(name, box);
        foreach (var (name, box) in arrangement.Resources) Check(name, box);
        Check("Drilling", arrangement.SystemLimit);
    }

    [Fact]
    public void A_flow_is_an_out_interface_a_link_and_an_in_interface()
    {
        var process = Process(Render(FpbProcessSpecTests.Sound()));
        var blank = Child(process, "Blank");
        var drill = Child(process, "Drill");

        var outPort = Interfaces(blank, "FPD_FlowOut").Single();
        var inPort = Interfaces(drill, "FPD_FlowIn").First(i => process.Elements(C + "InternalLink")
            .Any(l => (string?)l.Attribute("RefPartnerSideA") == (string?)outPort.Attribute("ID") &&
                      (string?)l.Attribute("RefPartnerSideB") == (string?)i.Attribute("ID")));
        Assert.NotNull(inPort);
        // Every flow interface carries the coordinate FPB.js draws the flow from.
        Assert.NotNull(Attr(outPort, "PortCoordinate"));
        Assert.NotNull(Attr(inPort, "PortCoordinate"));
    }

    [Fact]
    public void An_alternative_flow_uses_the_alternative_interface_classes()
    {
        var spec = new FpbProcessSpec("Sort", "lib.aml",
            new[] { new FpbStateSpec("In", "Product"), new FpbStateSpec("Good", "Product"), new FpbStateSpec("Bad", "Product") },
            new[] { new FpbOperatorSpec("Test", F("In"), new[] { new FpbFlowSpec("Good", "alternative"), new FpbFlowSpec("Bad", "alternative") }) });
        var process = Process(Render(spec));

        Assert.Equal(2, Interfaces(Child(process, "Test"), "FPD_AlternativeFlowOut").Count());
        Assert.Single(Interfaces(Child(process, "Good"), "FPD_AlternativeFlowIn"));
        Assert.Single(Interfaces(Child(process, "In"), "FPD_FlowOut"));
    }

    [Fact]
    public void A_resource_is_joined_by_usage_on_both_ends()
    {
        var process = Process(Render(FpbProcessSpecTests.Sound()));
        var drill = Child(process, "Drill");
        var press = Child(process, "Drill press");
        var drillPort = Interfaces(drill, "FPD_Usage").Single();
        var pressPort = Interfaces(press, "FPD_Usage").Single();

        Assert.Contains(process.Elements(C + "InternalLink"), l =>
            (string?)l.Attribute("RefPartnerSideA") == (string?)drillPort.Attribute("ID") &&
            (string?)l.Attribute("RefPartnerSideB") == (string?)pressPort.Attribute("ID"));
        Assert.EndsWith("FPD_TechnicalResource", (string)press.Attribute("RefBaseSystemUnitPath")!);
    }

    [Fact]
    public void A_state_that_loops_back_gets_two_interfaces_and_two_links()
    {
        var spec = new FpbProcessSpec("Wash", "lib.aml",
            new[] { new FpbStateSpec("Raw", "Product"), new FpbStateSpec("Water", "Product"), new FpbStateSpec("Clean", "Product") },
            new[] { new FpbOperatorSpec("Wash", F("Raw", "Water"), F("Water", "Clean")) });
        var process = Process(Render(spec));

        var water = Child(process, "Water");
        Assert.Single(Interfaces(water, "FPD_FlowIn"));
        Assert.Single(Interfaces(water, "FPD_FlowOut"));
        var ids = water.Elements(C + "ExternalInterface").Select(i => (string)i.Attribute("ID")!).ToHashSet();
        Assert.Equal(2, ids.Count);
        var linksOnWater = process.Elements(C + "InternalLink").Count(l =>
            ids.Contains((string)l.Attribute("RefPartnerSideA")!) || ids.Contains((string)l.Attribute("RefPartnerSideB")!));
        Assert.Equal(2, linksOnWater);
        // No interface is used by two links, and every link has two different ends.
        var ends = process.Elements(C + "InternalLink").SelectMany(l => new[] { (string)l.Attribute("RefPartnerSideA")!, (string)l.Attribute("RefPartnerSideB")! }).ToList();
        Assert.Equal(ends.Count, ends.Distinct().Count());
    }

    [Fact]
    public void The_system_limit_gives_way_when_an_operator_has_the_name_of_the_process()
    {
        // A process called like its only operator is the commonest case there is.
        var spec = new FpbProcessSpec("Drill", "lib.aml",
            new[] { new FpbStateSpec("Blank", "Product"), new FpbStateSpec("Hole", "Product") },
            new[] { new FpbOperatorSpec("Drill", F("Blank"), F("Hole")) });
        var process = Process(Render(spec));

        var names = process.Elements(C + "InternalElement").Select(e => (string)e.Attribute("Name")!).ToList();
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Contains("Drill", names);
        Assert.EndsWith("FPD_SystemLimit", (string)process.Elements(C + "InternalElement")
            .Single(e => ((string)e.Attribute("RefBaseSystemUnitPath")!).EndsWith("FPD_SystemLimit")).Attribute("RefBaseSystemUnitPath")!);
    }

    [Fact]
    public void A_state_produced_by_two_operators_is_rendered_not_refused()
    {
        var spec = new FpbProcessSpec("Merge", "lib.aml",
            new[] { new FpbStateSpec("A", "Product"), new FpbStateSpec("B", "Product"), new FpbStateSpec("Out", "Product") },
            new[] { new FpbOperatorSpec("First", F("A"), F("Out")), new FpbOperatorSpec("Second", F("B"), F("Out")) });
        Assert.Empty(FpbSpec.Faults(spec));

        var process = Process(Render(spec));
        Assert.Equal(2, Child(process, "Out").Elements(C + "ExternalInterface").Count());
        Assert.Equal(2, process.Elements(C + "InternalLink").Count(l => ((string)l.Attribute("Name")!).EndsWith(" to Out")));
    }

    [Fact]
    public void The_library_and_its_three_dependencies_are_referenced_by_alias()
    {
        var references = Render(FpbProcessSpecTests.Sound()).Elements(C + "ExternalReference")
            .ToDictionary(e => (string)e.Attribute("Alias")!, e => (string)e.Attribute("Path")!);

        Assert.Equal(4, references.Count);
        Assert.Equal(LibraryPath, references[Pack.LibraryAlias]);
        foreach (var (alias, file) in Pack.Dependencies) Assert.Equal("lib/" + file, references[alias]);
        var process = Process(Render(FpbProcessSpecTests.Sound()));
        Assert.StartsWith(Pack.LibraryAlias + "@", (string)process.Attribute("RefBaseSystemUnitPath")!);
    }

    [Fact]
    public void The_translation_writes_a_document_the_server_accepts()
    {
        var lib = Directory.CreateDirectory(Path.Combine(_ws.Dir, "lib")).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "fixtures", "fpd")))
            File.Copy(file, Path.Combine(lib, Path.GetFileName(file)));
        var store = new DocumentStore(ServerOptions.Parse(new[] { "--root", _ws.Dir, "--write", _ws.Dir }, _ => null));
        var spec = FpbTranslator.Translate(FpbProcessSpecTests.Sound(), Pack, LibraryPath);

        var outcome = DocumentWriter.Write(store, Path.Combine(_ws.Dir, "drilling.aml"), spec, preview: true, overwrite: false);

        Assert.Empty(outcome.Check.Problems);
    }
}
