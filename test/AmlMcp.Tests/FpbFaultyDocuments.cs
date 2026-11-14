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

    /// <summary>
    /// Gives an object characteristics as FPB.js exports them (FPD_Characteristic, see
    /// FpbTestDocuments.Characteristic), each with one category short name and its limits.
    /// </summary>
    private static void Characterize(XElement e, params (string ShortName, (string? Type, string? From, string? To)[] Limits)[] characteristics)
    {
        var type = Pack.LibraryAlias + "@" + Pack.AttributeTypeOf("characteristic");
        FpbTestDocuments.AddCharacteristics(e, characteristics.Select((c, n) =>
        {
            var characteristic = FpbTestDocuments.Characteristic($"Characteristic_{n + 1}", c.ShortName, c.Limits);
            characteristic.SetAttributeValue("RefAttributeType", type);
            return characteristic;
        }).ToArray());
    }

    private static readonly (string?, string?, string?)[] Reversed = [("acceptance region", "10", "5")];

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
        new("e5-lower-above-upper.aml", "chain: state Notebook given a characteristic whose acceptance region runs from 10 to 5", Chain, root =>
            Characterize(Obj(root, "Notebook"), ("Temperatur", Reversed))),
        new("e5-comma-decimal.aml", "chain: operator Notebook zerlegen given a characteristic whose limits are the texts 2,5 and 1,5", Chain, root =>
            Characterize(Obj(root, "Notebook zerlegen"), ("Drehmoment", [("permitted rejection region", "2,5", "1,5")]))),
        new("e5-numbers-javascript-reads.aml",
            "resource: technical resource Lathe given ten reversed limits in number forms JavaScript reads (spaces, comma, hex, octal, " +
            "binary, exponent, leading point and sign) and three that are in order", Resource, root =>
            Characterize(Obj(root, "Lathe"),
                ("Drehzahl", [(null, " 7 ", "3"), (null, "0x10", "5"), (null, "0o17", "5"), (null, "0b101", "4"), (null, "1e3", "20")]),
                ("Vorschub", [(null, ".5", "-1"), (null, "+2", "1.5"), (null, "\u00a07", "3"), (null, "1,5e3", "20"), (null, ",5", "0")]),
                ("Spiel", [(null, "-0", "0"), (null, "5", "5"), (null, "1.e5", "100000")]))),
        new("e5-not-numbers.aml",
            "chain: state Strom given reversed limits of which one side is no number (a word, an empty text, a missing limit, Infinity, " +
            "a unit, a signed hex number, two commas, an overflow, a next-line character)", Chain, root =>
            Characterize(Obj(root, "Strom"), ("Spannung",
            [
                (null, "abc", "5"), (null, "", "5"), (null, "10", null), (null, null, "-10"), (null, "Infinity", "5"), (null, "10 kg", "5"),
                (null, "-0x10", "-20"), (null, "1,000,5", "1"), (null, "1e400", "5"), (null, "\u00857", "3"),
            ]))),
        new("e5-not-read-by-the-importer.aml",
            "chain: state Befund given reversed limits only where FPB.js's importer does not read them (other names, other case, " +
            "a DefaultValue, a second container, a second attribute of the same name)", Chain, root =>
        {
            XElement A(string name, string? value, params XElement[] members) => FpbTestDocuments.Attribute(name, value, members);
            XElement Pair(string name) => A(name, null, A("from", "10"), A("to", "5"));
            var befund = Obj(root, "Befund");
            Characterize(befund, ("Gültig", [(null, "1", "5")]));
            Attr(befund, "Characteristics").Add(
                FpbTestDocuments.Characteristic("Merkmal_2", "Ohne Präfix", Reversed),
                FpbTestDocuments.Characteristic("characteristic_3", "Andere Schreibung", Reversed),
                A("Characteristic_4", null,
                    A("descriptiveElement", null, A("validityLimits", null, Pair("validityLimit_1"))),
                    A("DescriptiveElement", null,
                        A("ValidityLimits", null, Pair("validityLimit_1")),
                        A("validityLimits", null,
                            Pair("limit_1"),
                            A("validityLimit_2", null, A("From", "10"), A("To", "5")),
                            A("validityLimit_3", null, A("from", null, new XElement(C + "DefaultValue", "10")), A("to", "5")),
                            A("validityLimit_4", null, A("from", "1"), A("from", "10"), A("to", "5"))),
                        A("validityLimits", null, Pair("validityLimit_1")))));
            Attr(befund, "Characteristics").AddAfterSelf(
                A("Characteristics", null, FpbTestDocuments.Characteristic("Characteristic_1", "Zweiter Container", Reversed)),
                A("characteristics", null, FpbTestDocuments.Characteristic("Characteristic_1", "Andere Schreibung", Reversed)));
        }),
        new("e5-copies-one-object.aml", "decomposed: Blank and its copy in the decomposition given the same characteristic with limits from 10 to 5",
            FpbTestDocuments.Decomposed, root =>
            {
                Characterize(ById(root, "p-1-s1"), ("Temperatur", Reversed));
                Characterize(ById(root, "c-1-s1"), ("Temperatur", Reversed));
            }),
        new("e5-only-the-lower-copy.aml", "decomposed: only the copy of Blank in the decomposition given a characteristic with limits from 10 to 5",
            FpbTestDocuments.Decomposed, root => Characterize(ById(root, "c-1-s1"), ("Temperatur", Reversed))),
        new("f5-missing-in-child.aml","decomposed: the copy of Drilled removed from the decomposition, with its flow",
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
