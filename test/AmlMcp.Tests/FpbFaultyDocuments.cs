using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace AmlMcp.Tests;

/// <summary>
/// One faulty document of the oracle: a sound process description, rendered or hand-built, and the
/// one change that breaks it. The change is said in words in <see cref="Mutation"/>, which also
/// goes into the document's own Description, so the Node half can name it in the manifest.
/// </summary>
internal sealed record FpbFaultyDocument(string File, string Mutation, Func<XElement> Base, Action<XElement> Apply)
{
    public XElement Build()
    {
        var root = Base();
        Apply(root);
        root.SetAttributeValue("FileName", File);
        root.Elements(AmlModel.C + "Description").Remove();
        root.AddFirst(new XElement(AmlModel.C + "Description", Mutation));
        return root;
    }

    public override string ToString() => File;
}

/// <summary>
/// The mutations that hold check_fpb and the FPB.js model checker to the same answers. Most change
/// the document the server writes for test/fpb-oracle/cases/chain.json (or resource.json, which has
/// the resources the B3, C1 and C4 changes need); the rules of a decomposition change the
/// hand-built two-layer document of <see cref="FpbTestDocuments"/>. Between them they reach every
/// rule the server checks. Which rules a document breaks is not written here: the manifest holds
/// what FPB.js reports, and check_fpb must report exactly that.
/// </summary>
internal static class FpbFaultyDocuments
{
    private static readonly XNamespace C = AmlModel.C;
    private static FpbPack Pack => FpbPack.Default();

    internal static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "test", "fpb-oracle"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("The repository root was not found above the test output.");
        }
    }

    internal static string FaultyDir => Path.Combine(RepoRoot, "test", "fpb-oracle", "faulty");

    private static string CasesDir => Path.Combine(RepoRoot, "test", "fpb-oracle", "cases");

    /// <summary>The document the server writes for one of the cases, as it would stand in the faulty folder.</summary>
    private static XElement Rendered(string caseName)
    {
        var spec = JsonSerializer.Deserialize<FpbProcessSpec>(File.ReadAllText(Path.Combine(CasesDir, caseName + ".json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        var library = Path.Combine(RepoRoot, "test", "AmlMcp.Tests", "fixtures", "fpd", Pack.LibraryFileName);
        var relative = Path.GetRelativePath(FaultyDir, library).Replace('\\', '/');
        return CaexWriter.Document(SpecCompletion.Complete(FpbTranslator.Translate(spec, Pack, relative)), caseName + ".aml");
    }

    private static XElement Chain() => Rendered("chain");

    private static XElement Resource() => Rendered("resource");

    // ---------------------------------------------------------------- finding and changing things

    private static IEnumerable<XElement> Objects(XElement root) => root.Descendants(C + "InternalElement");

    private static XElement Part(XElement root, string part) =>
        Objects(root).First(e => Pack.PartOf(AmlModel.SystemUnitClassOf(e)) == part);

    private static XElement Process(XElement root) => Part(root, "process");

    /// <summary>The object of that name inside a process (a process and its system limit can share a name).</summary>
    private static XElement Obj(XElement root, string name) =>
        Objects(root).First(e => (string?)e.Attribute("Name") == name && Pack.PartOf(AmlModel.SystemUnitClassOf(e)) is not ("process" or "systemLimit"));

    private static XElement ById(XElement root, string id) => Objects(root).First(e => (string?)e.Attribute("ID") == id);

    private static XElement Link(XElement root, string name) =>
        root.Descendants(C + "InternalLink").First(l => (string?)l.Attribute("Name") == name);

    private static XElement Interface(XElement root, string id) =>
        root.Descendants(C + "ExternalInterface").First(i => (string?)i.Attribute("ID") == id);

    private static XElement Attr(XElement e, string name) =>
        e.Elements(C + "Attribute").First(a => (string?)a.Attribute("Name") == name);

    private static XElement Ident(XElement e, string member) => Attr(Attr(e, "Identification"), member);

    private static string N(double d) => d.ToString(CultureInfo.InvariantCulture);

    private static (double X, double Y, double W, double H) Bounds(XElement e)
    {
        var view = Attr(e, "ViewInformation");
        var position = Attr(view, "position");
        double V(XElement a) => double.Parse(a.Element(C + "Value")!.Value, CultureInfo.InvariantCulture);
        return (V(Attr(position, "x")), V(Attr(position, "y")), V(Attr(view, "width")), V(Attr(view, "height")));
    }

    private static void Place(XElement e, double x, double y)
    {
        var position = Attr(Attr(e, "ViewInformation"), "position");
        Attr(position, "x").Element(C + "Value")!.Value = N(x);
        Attr(position, "y").Element(C + "Value")!.Value = N(y);
    }

    /// <summary>A fixed ID for what a mutation adds, so the documents come out the same on every run.</summary>
    private static string NewId(int n) => "{" + $"0f0f0f0f-0000-4000-8000-{n:D12}" + "}";

    /// <summary>Adds a child where CAEX wants it: before the role requirements, which close an element.</summary>
    private static void AddInOrder(XElement owner, XElement child)
    {
        if (owner.Element(C + "RoleRequirements") is { } roles) roles.AddBeforeSelf(child);
        else owner.Add(child);
    }

    /// <summary>Moves one end of a link: the interface goes, unchanged, to another object.</summary>
    private static void MoveEnd(XElement root, XElement link, string side, XElement newOwner)
    {
        var port = Interface(root, (string)link.Attribute(side)!);
        port.Remove();
        AddInOrder(newOwner, port);
    }

    /// <summary>A new interface of one flow kind on an object.</summary>
    private static XElement NewPort(XElement owner, int id, string kind, bool output)
    {
        var flow = Pack.Flow(kind);
        var cls = output ? flow.Out : flow.In;
        var port = new XElement(C + "ExternalInterface", new XAttribute("Name", AmlModel.ShortClass(cls) + "_" + id),
            new XAttribute("ID", NewId(id)), new XAttribute("RefBaseClassPath", Pack.LibraryAlias + "@" + cls));
        AddInOrder(owner, port);
        return port;
    }

    /// <summary>A new flow of one kind from one object to another, through new interfaces.</summary>
    private static void NewFlow(XElement root, int id, XElement from, XElement to, string kind = "normal")
    {
        var a = NewPort(from, id, kind, output: true);
        var b = NewPort(to, id + 1, kind, output: false);
        AddInOrder(Process(root), new XElement(C + "InternalLink",
            new XAttribute("Name", $"{(string?)from.Attribute("Name")} to {(string?)to.Attribute("Name")} (added)"),
            new XAttribute("ID", NewId(id + 2)),
            new XAttribute("RefPartnerSideA", (string)a.Attribute("ID")!), new XAttribute("RefPartnerSideB", (string)b.Attribute("ID")!)));
    }

    /// <summary>Removes an object and every link that ends at one of its interfaces.</summary>
    private static void RemoveWithFlows(XElement root, XElement e)
    {
        var ports = e.Descendants(C + "ExternalInterface").Select(i => (string?)i.Attribute("ID")).ToHashSet();
        root.Descendants(C + "InternalLink")
            .Where(l => ports.Contains((string?)l.Attribute("RefPartnerSideA")) || ports.Contains((string?)l.Attribute("RefPartnerSideB")))
            .ToList().ForEach(l => l.Remove());
        e.Remove();
    }

    /// <summary>A copy of a state as a new state of the same kind, with no interfaces.</summary>
    private static XElement NewState(XElement like, int id, string name)
    {
        var e = new XElement(like);
        e.Descendants(C + "ExternalInterface").Remove();
        e.SetAttributeValue("ID", NewId(id));
        e.SetAttributeValue("Name", name);
        foreach (var member in new[] { "shortName", "longName" }) Ident(e, member).Element(C + "Value")!.Value = name;
        Ident(e, "uniqueIdent").Element(C + "Value")!.Value = AmlModel.NormId(NewId(id));
        return e;
    }

    /// <summary>Gives an object another part of the pack, class and role both.</summary>
    private static void Retype(XElement e, string part)
    {
        e.SetAttributeValue("RefBaseSystemUnitPath", Pack.LibraryAlias + "@" + Pack.ClassOf(part));
        e.Element(C + "RoleRequirements")?.SetAttributeValue("RefBaseRoleClassPath", Pack.LibraryAlias + "@" + Pack.RoleOf(part));
    }

    // ---------------------------------------------------------------- the mutations

    internal static IReadOnlyList<FpbFaultyDocument> All { get; } =
    [
        new("a2-second-limit.aml", "chain: a second system limit added to the process", Chain, root =>
        {
            var limit = Part(root, "systemLimit");
            var second = new XElement(limit);
            second.SetAttributeValue("ID", NewId(1));
            second.SetAttributeValue("Name", "Second limit");
            Ident(second, "uniqueIdent").Element(C + "Value")!.Value = AmlModel.NormId(NewId(1));
            limit.AddAfterSelf(second);
        }),
        new("a2-no-limit.aml", "chain: the system limit removed", Chain, root => Part(root, "systemLimit").Remove()),
        new("a3-one-state.aml", "chain: every state but Notebook removed, with its flows", Chain, root =>
        {
            foreach (var name in new[] { "Strom", "Zerlegtes Notebook", "Geprüftes Gehäuse", "Befund" })
                RemoveWithFlows(root, Obj(root, name));
        }),
        new("a4-no-operator.aml", "chain: the three process operators removed, with their flows", Chain, root =>
        {
            foreach (var name in new[] { "Notebook zerlegen", "Gehäuse prüfen", "Prüfen" })
                RemoveWithFlows(root, Obj(root, name));
        }),
        new("b1-state-outside.aml", "chain: state Notebook moved far to the right of the system limit", Chain, root =>
        {
            var limit = Bounds(Part(root, "systemLimit"));
            Place(Obj(root, "Notebook"), limit.X + limit.W + 1000, Bounds(Obj(root, "Notebook")).Y);
        }),
        new("b2-operator-half-outside.aml", "chain: operator Gehäuse prüfen moved half across the right border of the system limit", Chain, root =>
        {
            var limit = Bounds(Part(root, "systemLimit"));
            var op = Obj(root, "Gehäuse prüfen");
            var b = Bounds(op);
            Place(op, limit.X + limit.W - b.W / 2, b.Y);
        }),
        new("b3-resource-inside.aml", "resource: technical resource Chuck moved into the middle of the system limit", Resource, root =>
        {
            var limit = Bounds(Part(root, "systemLimit"));
            var chuck = Obj(root, "Chuck");
            var b = Bounds(chuck);
            Place(chuck, limit.X + (limit.W - b.W) / 2, limit.Y + (limit.H - b.H) / 2);
        }),
        new("b6-boundary-in-the-middle.aml", "decomposed: the copy of Blank in the decomposition moved to the middle of its system limit",
            FpbTestDocuments.Decomposed, root => Place(ById(root, "c-1-s1"), 100, 250)),
        new("c1-flow-to-a-resource.aml", "resource: the flow Turn to Shaft relinked to end at technical resource Lathe", Resource, root =>
            MoveEnd(root, Link(root, "Turn to Shaft"), "RefPartnerSideB", Obj(root, "Lathe"))),
        new("c2-flow-between-states.aml", "chain: the flow Notebook zerlegen to Zerlegtes Notebook relinked to start at state Strom", Chain, root =>
            MoveEnd(root, Link(root, "Notebook zerlegen to Zerlegtes Notebook"), "RefPartnerSideA", Obj(root, "Strom"))),
        new("c3-flow-between-operators.aml", "chain: the flow Zerlegtes Notebook to Gehäuse prüfen relinked to start at operator Notebook zerlegen", Chain, root =>
            MoveEnd(root, Link(root, "Zerlegtes Notebook to Gehäuse prüfen"), "RefPartnerSideA", Obj(root, "Notebook zerlegen"))),
        new("c4-usage-between-operators.aml", "resource: the usage Turn to Chuck relinked to end at operator Polish", Resource, root =>
            MoveEnd(root, Link(root, "Turn to Chuck"), "RefPartnerSideB", Obj(root, "Polish"))),
        new("c5-duplicate-flow.aml", "chain: a second flow from Notebook to Notebook zerlegen", Chain, root =>
            NewFlow(root, 10, Obj(root, "Notebook"), Obj(root, "Notebook zerlegen"))),
        new("c9-mixed-branch.aml", "chain: an alternative flow from Notebook to Gehäuse prüfen beside its normal flow", Chain, root =>
            NewFlow(root, 10, Obj(root, "Notebook"), Obj(root, "Gehäuse prüfen"), "alternative")),
        new("d1-shared-unique-id.aml", "chain: state Strom given the unique identifier of state Notebook", Chain, root =>
            Ident(Obj(root, "Strom"), "uniqueIdent").Element(C + "Value")!.Value =
                Ident(Obj(root, "Notebook"), "uniqueIdent").Element(C + "Value")!.Value),
        new("d7-unnamed-state.aml", "chain: state Strom left without a name, a short name and a long name", Chain, root =>
        {
            var strom = Obj(root, "Strom");
            Ident(strom, "shortName").Remove();
            Ident(strom, "longName").Remove();
            strom.SetAttributeValue("Name", "");
        }),
        new("d8-no-version.aml", "chain: the version number of state Befund removed", Chain, root =>
            Ident(Obj(root, "Befund"), "versionNumber").Remove()),
        new("f5-missing-in-child.aml", "decomposed: the copy of Drilled removed from the decomposition, with its flow",
            FpbTestDocuments.Decomposed, root => RemoveWithFlows(root, ById(root, "c-1-s2"))),
        new("f8-branch-kinds-differ.aml", "decomposed: the alternative outputs of Drill made parallel in its decomposition",
            () => FpbTestDocuments.DecomposedBranching(outputs: true, "alternative", "parallel"), _ => { }),
        new("f9-copies-differ.aml", "decomposed: the copy of Blank in the decomposition given another short name",
            FpbTestDocuments.Decomposed, root => Ident(ById(root, "c-1-s1"), "shortName").Element(C + "Value")!.Value = "Renamed"),
        new("g1-operator-without-output.aml", "chain: the flow Prüfen to Befund removed", Chain, root =>
            Link(root, "Prüfen to Befund").Remove()),
        new("g3-self-flow.aml", "chain: a flow from state Notebook to itself", Chain, root =>
            NewFlow(root, 10, Obj(root, "Notebook"), Obj(root, "Notebook"))),
        new("g4-unconnected-state.aml", "chain: an energy state Abwärme without any flow added inside the system limit", Chain, root =>
        {
            var strom = Obj(root, "Strom");
            var spare = NewState(strom, 1, "Abwärme");
            var limit = Bounds(Part(root, "systemLimit"));
            strom.AddAfterSelf(spare);
            Place(spare, limit.X + limit.W - 100, limit.Y + limit.H / 2);
        }),
        new("g6-product-becomes-information.aml", "chain: state Zerlegtes Notebook made an information", Chain, root =>
            Retype(Obj(root, "Zerlegtes Notebook"), "information")),
    ];

    /// <summary>The document as the faulty folder holds it: UTF-8 without a byte order mark, LF line ends.</summary>
    internal static void Save(XElement root, string path)
    {
        var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true, NewLineChars = "\n" };
        using var writer = XmlWriter.Create(path, settings);
        new XDocument(new XDeclaration("1.0", "utf-8", null), root).Save(writer);
    }
}
