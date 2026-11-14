using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbReaderTests
{
    private static readonly XNamespace C = AmlModel.C;
    private const string LibraryPath = "lib/VDI_FPD_DomainLibrary_v0.7.aml";
    private static FpbPack Pack => FpbPack.Default();

    private static XElement Render(FpbProcessSpec spec) =>
        CaexWriter.Document(SpecCompletion.Complete(FpbTranslator.Translate(spec, Pack, LibraryPath)), "written.aml");

    private static IReadOnlyList<FpbProcessView> Read(XElement root) =>
        FpbReader.Read(FpbTestDocuments.Model(root), Pack);

    private static FpbProcessView ReadSound() => Read(Render(FpbProcessSpecTests.Sound())).Single();

    private static XElement Find(XElement root, string name) =>
        root.Descendants(C + "InternalElement").First(e => (string?)e.Attribute("Name") == name);

    private static XElement? Attr(XElement e, string name) =>
        e.Elements(C + "Attribute").FirstOrDefault(a => (string?)a.Attribute("Name") == name);

    [Fact]
    public void A_written_process_is_read_back_as_its_parts()
    {
        var v = ReadSound();
        Assert.Equal("Drilling", v.Process.Name);
        Assert.Single(v.SystemLimits);
        Assert.Equal(3, v.States.Count);
        Assert.Single(v.Operators);
        Assert.Single(v.Resources);
        Assert.Equal(3, v.Flows.Count);
        Assert.Single(v.Usages);
        Assert.Equal("product", v.States.Single(s => s.Name == "Blank").Part);
        Assert.Equal("energy", v.States.Single(s => s.Name == "Power").Part);
    }

    [Fact]
    public void A_flow_goes_from_its_out_end_to_its_in_end()
    {
        var v = ReadSound();
        var flow = v.Flows.Single(f => f.Source.Name == "Blank");
        Assert.Equal("Drill", flow.Target.Name);
        Assert.Equal("normal", flow.Kind);
        var usage = v.Usages.Single();
        Assert.Equal("usage", usage.Kind);
    }

    [Fact]
    public void A_flow_is_directed_even_when_the_link_is_written_the_other_way_round()
    {
        var root = Render(FpbProcessSpecTests.Sound());
        foreach (var l in root.Descendants(C + "InternalLink"))
        {
            var a = l.Attribute("RefPartnerSideA")!; var b = l.Attribute("RefPartnerSideB")!;
            var t = a.Value; a.Value = b.Value; b.Value = t;
        }
        var v = Read(root).Single();
        Assert.Equal("Blank", v.Flows.Single(f => f.Target.Name == "Drill" && f.Source.Part == "product" && f.Source.Name == "Blank").Source.Name);
        Assert.Equal(3, v.Flows.Count);
    }

    [Fact]
    public void Geometry_and_identification_are_read()
    {
        var drill = ReadSound().Operators.Single();
        Assert.NotNull(drill.Bounds);
        Assert.Equal(150, drill.Bounds!.Width);
        Assert.Equal(80, drill.Bounds.Height);
        Assert.False(string.IsNullOrEmpty(drill.UniqueIdent));
        Assert.Equal("1", drill.Version);
        Assert.Equal("0", drill.Revision);
        Assert.Equal("Drill", drill.ShortName);
    }

    [Fact]
    public void An_object_without_ViewInformation_has_no_bounds()
    {
        var root = Render(FpbProcessSpecTests.Sound());
        Attr(Find(root, "Drill"), "ViewInformation")!.Remove();
        var v = Read(root).Single();
        Assert.Null(v.Operators.Single().Bounds);
        Assert.NotNull(v.States.First().Bounds);
    }

    [Fact]
    public void A_link_with_an_unresolved_end_is_not_a_connection()
    {
        var root = Render(FpbProcessSpecTests.Sound());
        var link = root.Descendants(C + "InternalLink").First();
        link.Attribute("RefPartnerSideB")!.Value = "no-such-interface";
        var v = Read(root).Single();
        Assert.Equal(3, v.Flows.Count + v.Usages.Count);
    }

    [Fact]
    public void An_interface_of_an_unknown_class_is_not_a_connection()
    {
        var root = Render(FpbProcessSpecTests.Sound());
        var link = root.Descendants(C + "InternalLink").First();
        var id = (string)link.Attribute("RefPartnerSideA")!;
        root.Descendants(C + "ExternalInterface").First(i => (string?)i.Attribute("ID") == id)
            .SetAttributeValue("RefBaseClassPath", "Elsewhere@Lib/Other");
        var v = Read(root).Single();
        Assert.Equal(3, v.Flows.Count + v.Usages.Count);
    }

    [Fact]
    public void A_document_without_a_process_reads_as_no_processes()
    {
        var root = new XElement(C + "CAEXFile", new XAttribute("FileName", "x.aml"), new XAttribute("SchemaVersion", "3.0"),
            new XElement(C + "InstanceHierarchy", new XAttribute("Name", "H"),
                new XElement(C + "InternalElement", new XAttribute("Name", "Plain"), new XAttribute("ID", "1"))));
        Assert.Empty(Read(root));
    }

    [Fact]
    public void A_decomposition_is_read_from_refProcess_and_refObj()
    {
        var views = Read(FpbTestDocuments.Decomposed());
        var parent = views.Single(v => v.Process.Name == "Parent");
        var child = views.Single(v => v.Process.Name == "Child");
        Assert.Equal("Drill", child.ParentOperator!.Name);
        Assert.Same(parent, child.Parent);
        var op = parent.Operators.Single();
        Assert.Same(child, parent.ChildOf[op.Id]);
        Assert.Equal("p-1-s1", child.States.Single(s => s.Name == "Blank").RefObj);
        Assert.Equal("c-1", op.RefProcess);
        Assert.Equal(2, child.Flows.Count);
    }

    [Fact]
    public void A_parent_found_only_through_refProcess_is_still_found()
    {
        var root = FpbTestDocuments.Decomposed();
        Attr(Find(root, "Child"), "refObj")!.Remove();
        var views = Read(root);
        var child = views.Single(v => v.Process.Name == "Child");
        Assert.Equal("Drill", child.ParentOperator!.Name);
        Assert.Equal("Parent", child.Parent!.Process.Name);
    }

    [Fact]
    public void Ids_with_braces_and_other_case_match()
    {
        var root = FpbTestDocuments.Decomposed();
        Attr(Find(root, "Drill"), "refProcess")!.Element(C + "Value")!.Value = "{C-1}";
        Attr(Find(root, "Child"), "refObj")!.Element(C + "Value")!.Value = "{P-1-O1}";
        var views = Read(root);
        var child = views.Single(v => v.Process.Name == "Child");
        Assert.Equal("Drill", child.ParentOperator!.Name);
        Assert.Equal(1, views.Single(v => v.Process.Name == "Parent").ChildOf.Count);
    }

    // FPB.js's importer reads the whole refObj family, refObj first (references.js, getRefObjOrDerived).
    [Theory]
    [InlineData("refBaseObj")]
    [InlineData("refAspectObj")]
    [InlineData("refDetailObj")]
    [InlineData("refAbstractObj")]
    public void A_reference_derived_from_refObj_is_read_as_refObj(string name)
    {
        var root = FpbTestDocuments.Decomposed();
        Attr(Find(root, "Drill"), "refProcess")!.Remove(); // the decomposition has to come from the child's side
        foreach (var e in root.Descendants(C + "InternalElement").Where(e => (string?)e.Attribute("ID") is "c-1" or "c-1-s1" or "c-1-s2"))
            Attr(e, "refObj")!.SetAttributeValue("Name", name);
        var child = Read(root).Single(v => v.Process.Name == "Child");
        Assert.Equal("Drill", child.ParentOperator?.Name);
        Assert.Equal("p-1-s1", child.States.Single(s => s.Name == "Blank").RefObj);
    }

    [Fact]
    public void RefObj_wins_over_the_types_derived_from_it_and_an_empty_one_is_passed_over()
    {
        var root = FpbTestDocuments.Decomposed();
        var copy = root.Descendants(C + "InternalElement").First(e => (string?)e.Attribute("ID") == "c-1-s1");
        copy.Add(FpbTestDocuments.Attribute("refBaseObj", "elsewhere"));
        FpbObject Blank() => Read(root).Single(v => v.Process.Name == "Child").States.Single(s => s.Name == "Blank");
        Assert.Equal("p-1-s1", Blank().RefObj);

        Attr(copy, "refObj")!.Element(C + "Value")!.Value = "";
        Assert.Equal("elsewhere", Blank().RefObj);
    }

    /// <summary>A process with Blank and Drill and one link from an interface on Blank (side A) to one on Drill (side B).</summary>
    private static FpbConnection TheOnlyConnection(string kindA, bool outA, string kindB, bool outB)
    {
        var p = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600);
        var blank = FpbTestDocuments.Obj("product", "p-a", "Blank", 100, 40, 120, 60);
        var drill = FpbTestDocuments.Obj("operator", "p-o", "Drill", 100, 200, 150, 80);
        p.Add(FpbTestDocuments.Obj("systemLimit", "p-l", "Limit", 20, 20, 700, 500), blank, drill);
        string Cls(string kind, bool output) => output ? Pack.Flow(kind).Out : Pack.Flow(kind).In;
        FpbTestDocuments.Link(p, "link", FpbTestDocuments.Port(blank, "side-a", Cls(kindA, outA)),
            FpbTestDocuments.Port(drill, "side-b", Cls(kindB, outB)));
        var v = Read(FpbTestDocuments.Root(p)).Single();
        return Assert.Single(v.Flows.Concat(v.Usages));
    }

    // As FPB.js's importer (CaexToFpbJson.js:466-472): the source is side A when A is an out side,
    // else side B; the kind is the source side's. A usage interface counts as an out side.
    [Theory]
    [InlineData("normal", true, "parallel", false, "Blank", "normal")]
    [InlineData("parallel", false, "normal", true, "Drill", "normal")]
    [InlineData("normal", true, "normal", true, "Blank", "normal")]
    [InlineData("alternative", false, "parallel", false, "Drill", "parallel")]
    [InlineData("usage", true, "normal", false, "Blank", "usage")]
    public void A_link_between_unlike_interfaces_is_read_as_FPB_js_reads_it(
        string kindA, bool outA, string kindB, bool outB, string source, string kind)
    {
        var c = TheOnlyConnection(kindA, outA, kindB, outB);
        Assert.Equal(source, c.Source.Name);
        Assert.Equal(source == "Blank" ? "Drill" : "Blank", c.Target.Name);
        Assert.Equal(kind, c.Kind);
    }

    [Fact]
    public void Objects_without_an_ID_get_keys_of_their_own()
    {
        var root = FpbTestDocuments.Decomposed();
        foreach (var e in root.Descendants(C + "InternalElement").Where(e => (string?)e.Attribute("ID") is "p-1-s1" or "p-1-s2"))
            e.Attribute("ID")!.Remove();
        var states = Read(root).Single(v => v.Process.Name == "Parent").States;
        Assert.Equal(2, states.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(states, s => Assert.False(string.IsNullOrWhiteSpace(s.Id)));
        // and never one a real ID could have: each holds a character XML cannot carry
        Assert.All(states, s => Assert.Throws<System.Xml.XmlException>(() => System.Xml.XmlConvert.VerifyXmlChars(s.Id)));
    }

    [Fact]
    public void A_parent_that_does_not_resolve_leaves_no_parent()
    {
        var root = FpbTestDocuments.Decomposed();
        Attr(Find(root, "Child"), "refObj")!.Element(C + "Value")!.Value = "nowhere";
        Attr(Find(root, "Drill"), "refProcess")!.Remove();
        var child = Read(root).Single(v => v.Process.Name == "Child");
        Assert.Null(child.ParentOperator);
        Assert.Null(child.Parent);
    }

    [Fact]
    public void A_decomposition_that_points_back_at_an_ancestor_does_not_loop()
    {
        var p1 = FpbTestDocuments.Obj("process", "P1", "One", 0, 0, 100, 100);
        var o1 = FpbTestDocuments.Obj("operator", "O1", "Op1", 0, 0, 10, 10, FpbTestDocuments.Attribute("refProcess", "P2"));
        p1.Add(o1);
        var p2 = FpbTestDocuments.Obj("process", "P2", "Two", 0, 0, 100, 100);
        var o2 = FpbTestDocuments.Obj("operator", "O2", "Op2", 0, 0, 10, 10, FpbTestDocuments.Attribute("refProcess", "P1"));
        p2.Add(o2);
        var views = Read(FpbTestDocuments.Root(p1, p2));
        Assert.Equal(2, views.Count);
        Assert.Contains(views, v => v.Parent is null);
        Assert.All(views.Where(v => v.Parent is null), v => Assert.Null(v.ParentOperator));
    }

    [Fact]
    public void RootId_follows_refObj_and_stops_on_a_cycle()
    {
        FpbObject O(string id, string? refObj) =>
            new(new XElement("x"), "product", id, id, id, null, null, null, null, null, null, refObj, null);
        var a = O("a", "b"); var b = O("b", "c"); var c = O("c", null);
        var byId = new[] { a, b, c }.ToDictionary(o => o.Id, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("c", FpbReader.RootId(a, byId));
        Assert.Equal("c", FpbReader.RootId(c, byId));

        var x = O("x", "y"); var y = O("y", "x");
        var cyc = new[] { x, y }.ToDictionary(o => o.Id, StringComparer.OrdinalIgnoreCase);
        var root = FpbReader.RootId(x, cyc);
        Assert.Contains(root, new[] { "x", "y" });

        var self = O("s", "s");
        Assert.Equal("s", FpbReader.RootId(self, new Dictionary<string, FpbObject> { ["s"] = self }));
    }

    // ---------------------------------------------------------------- validity limits (E5)

    private static XElement A(string name, string? value, params XElement[] members) => FpbTestDocuments.Attribute(name, value, members);

    /// <summary>A process with one state that carries the given attributes, read back as that state.</summary>
    private static FpbObject StateWith(params XElement[] attributes)
    {
        var p = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600);
        var s = FpbTestDocuments.Obj("product", "p-s", "S", 100, 40, 120, 60);
        s.Add(attributes);
        p.Add(FpbTestDocuments.Obj("systemLimit", "p-l", "Limit", 20, 20, 700, 500), s);
        return Read(FpbTestDocuments.Root(p)).Single().States.Single();
    }

    [Fact]
    public void The_validity_limits_of_a_characteristic_are_read_as_the_texts_the_document_holds()
    {
        var s = StateWith(A("Characteristics", null,
            A("Characteristic_1", null,
                A("Category", null, A("shortName", "Temp"), A("longName", "Temperature")),
                A("DescriptiveElement", null, A("validityLimits", null,
                    A("validityLimit_1", null, A("limitType", "acceptance region"), A("from", " 2,5 "), A("to", "1")),
                    A("validityLimit_2", null, A("from", "x"), A("to", null)))))));

        Assert.Equal(
            new[]
            {
                new FpbValidityLimit(0, "Temp", "Temperature", "acceptance region", " 2,5 ", "1"),
                new FpbValidityLimit(0, "Temp", "Temperature", "", "x", ""),
            },
            s.ValidityLimits);
    }

    [Fact]
    public void Only_what_FPB_js_reads_counts_as_a_validity_limit()
    {
        // CaexToFpbJson.js reads the first attribute of an exact name (case counts), takes as a
        // characteristic or a limit every attribute whose name starts with the prefix, and reads a
        // text from Value alone.
        (string?, string?, string?) reversed = (null, "10", "5");
        var s = StateWith(
            A("Characteristics", null,
                A("Characteristic_1", null, A("Category", null, A("longName", "Without descriptive element"))),
                FpbTestDocuments.Characteristic("Merkmal_2", "No prefix", reversed),
                FpbTestDocuments.Characteristic("characteristic_3", "Other case", reversed),
                new XElement(C + "Attribute", FpbTestDocuments.Characteristic("unnamed", "No name", reversed).Elements()),
                A("Characteristic", null,
                    A("descriptiveElement", null, A("validityLimits", null, A("validityLimit", null, A("from", "10"), A("to", "5")))),
                    A("DescriptiveElement", null,
                        A("validityLimits", null,
                            A("limit_1", null, A("from", "10"), A("to", "5")),
                            A("validityLimit_2", null, A("From", "10"), A("To", "5")),
                            A("validityLimit_3", null, A("from", null, new XElement(C + "DefaultValue", "10")), A("to", "5")),
                            A("validityLimit_4", null, A("from", "1"), A("from", "10"), A("to", "5"))),
                        A("validityLimits", null, A("validityLimit_9", null, A("from", "10"), A("to", "5")))))),
            A("Characteristics", null, FpbTestDocuments.Characteristic("Characteristic_1", "Second container", reversed)),
            A("characteristics", null, FpbTestDocuments.Characteristic("Characteristic_1", "Other case", reversed)));

        // the characteristic without a descriptive element still takes position 0; Merkmal_2,
        // characteristic_3 and the one without a name take none
        Assert.Equal(
            new[]
            {
                new FpbValidityLimit(1, "", "", "", "", ""),
                new FpbValidityLimit(1, "", "", "", "", "5"),
                new FpbValidityLimit(1, "", "", "", "1", "5"),
            },
            s.ValidityLimits);
    }

    [Fact]
    public void An_object_without_characteristics_has_no_validity_limits()
    {
        Assert.Empty(StateWith().ValidityLimits);
        Assert.Empty(StateWith(A("Characteristics", "text only")).ValidityLimits);
        Assert.Empty(StateWith(A("Characteristics", null, A("Characteristic_1", null))).ValidityLimits);
        Assert.Empty(StateWith(A("Characteristics", null, A("Characteristic_1", null, A("DescriptiveElement", null)))).ValidityLimits);
        Assert.All(ReadSound().States, st => Assert.Empty(st.ValidityLimits));
    }

    [Fact]
    public void PartOf_and_FlowOf_map_pack_classes()
    {
        var pack = Pack;
        Assert.Equal("operator", pack.PartOf(pack.LibraryAlias + "@" + pack.ClassOf("operator")));
        Assert.Null(pack.PartOf(null));
        Assert.Null(pack.PartOf("X@Lib/Other"));
        Assert.Equal(("normal", true), pack.FlowOf(pack.Flow("normal").Out));
        Assert.Equal(("alternative", false), pack.FlowOf("A@" + pack.Flow("alternative").In));
        Assert.Equal(("usage", true), pack.FlowOf(pack.Flow("usage").In));
        Assert.Null(pack.FlowOf("Lib/Other"));
    }
}
