using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbCheckStructureTests
{
    private static readonly XNamespace C = AmlModel.C;
    private static FpbPack Pack => FpbPack.Default();
    private const string LibraryPath = "lib/VDI_FPD_DomainLibrary_v0.7.aml";

    private static XElement Sound() =>
        CaexWriter.Document(SpecCompletion.Complete(FpbTranslator.Translate(FpbProcessSpecTests.Sound(), Pack, LibraryPath)), "written.aml");

    /// <summary>A process with limit, states A (in) and B (out), operator Op and resource Res, joined as a sound process is.</summary>
    private sealed class Doc
    {
        public XElement P = null!, Limit = null!, A = null!, B = null!, Op = null!, Res = null!;
        public XElement Root = null!;
    }

    private static Doc Good(string outPart = "product")
    {
        var d = new Doc
        {
            P = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600),
            Limit = FpbTestDocuments.Obj("systemLimit", "p-l", "Limit", 20, 20, 700, 500),
            A = FpbTestDocuments.Obj("product", "p-a", "A", 100, 40, 120, 60),
            B = FpbTestDocuments.Obj(outPart, "p-b", "B", 100, 400, 120, 60),
            Op = FpbTestDocuments.Obj("operator", "p-o", "Op", 100, 200, 150, 80),
            Res = FpbTestDocuments.Obj("resource", "p-r", "Res", 400, 700, 100, 60),
        };
        d.P.Add(d.Limit, d.A, d.B, d.Op, d.Res);
        FpbTestDocuments.Flow(d.P, "f1", d.A, d.Op);
        FpbTestDocuments.Flow(d.P, "f2", d.Op, d.B);
        FpbTestDocuments.Flow(d.P, "u1", d.Op, d.Res, "usage");
        d.Root = FpbTestDocuments.Root(d.P);
        return d;
    }

    private static FpbCheckInfo Check(XElement root) => FpbCheck.Run(FpbTestDocuments.Model(root), Pack);

    private static string[] Ids(XElement root) => Check(root).Findings.Select(f => f.Rule).OrderBy(r => r, StringComparer.Ordinal).ToArray();

    private static XElement? Attr(XElement e, string name) =>
        e.Elements(C + "Attribute").FirstOrDefault(a => (string?)a.Attribute("Name") == name);

    private static void DropIdent(XElement e, string member) =>
        Attr(Attr(e, "Identification")!, member)!.Remove();

    [Fact]
    public void A_good_hand_built_process_has_no_finding() => Assert.Empty(Ids(Good().Root));

    [Fact]
    public void A_written_process_has_no_error() => Assert.Equal(0, Check(Sound()).Errors);

    [Fact]
    public void A_second_system_limit_is_A2()
    {
        var root = Sound();
        var p = root.Descendants(C + "InternalElement").First(e => (string?)e.Attribute("Name") == "Drilling");
        p.Add(FpbTestDocuments.Obj("systemLimit", "second-limit", "Second", 5, 5, 50, 50));
        Assert.Equal(new[] { "A2" }, Ids(root));
    }

    [Fact]
    public void Removing_the_system_limit_is_A2()
    {
        var d = Good();
        d.Limit.Remove();
        Assert.Equal(new[] { "A2" }, Ids(d.Root));
    }

    [Fact]
    public void One_state_is_A3()
    {
        var p = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600);
        var a = FpbTestDocuments.Obj("product", "a", "A", 1, 1, 10, 10);
        var o = FpbTestDocuments.Obj("operator", "o", "Op", 1, 1, 10, 10);
        p.Add(FpbTestDocuments.Obj("systemLimit", "l", "L", 0, 0, 700, 500), a, o);
        FpbTestDocuments.Flow(p, "f", a, o);
        var found = Ids(FpbTestDocuments.Root(p));
        Assert.Equal(new[] { "A3", "G1" }, found);
    }

    [Fact]
    public void No_operator_is_A4()
    {
        var p = FpbTestDocuments.Obj("process", "p", "Proc", 0, 0, 800, 600);
        p.Add(FpbTestDocuments.Obj("systemLimit", "l", "L", 0, 0, 700, 500),
            FpbTestDocuments.Obj("product", "a", "A", 1, 1, 10, 10), FpbTestDocuments.Obj("product", "b", "B", 1, 1, 10, 10));
        Assert.Equal(new[] { "A4", "G4", "G4" }, Ids(FpbTestDocuments.Root(p)));
    }

    [Fact]
    public void A_flow_between_two_states_is_C2_and_not_C1()
    {
        var d = Good();
        FpbTestDocuments.Flow(d.P, "x", d.A, d.B);
        Assert.Equal(new[] { "C2" }, Ids(d.Root));
    }

    [Fact]
    public void A_flow_between_two_operators_is_C3()
    {
        var d = Good();
        var op2 = FpbTestDocuments.Obj("operator", "p-o2", "Op2", 300, 200, 150, 80);
        d.P.Add(op2);
        FpbTestDocuments.Flow(d.P, "x", d.Op, op2);
        Assert.Equal(new[] { "C3", "G1" }, Ids(d.Root));
    }

    [Fact]
    public void A_flow_from_a_resource_is_C1()
    {
        var d = Good();
        FpbTestDocuments.Flow(d.P, "x", d.Res, d.A);
        Assert.Equal(new[] { "C1" }, Ids(d.Root));
    }

    [Fact]
    public void A_usage_between_two_operators_is_C4()
    {
        var d = Good();
        var op2 = FpbTestDocuments.Obj("operator", "p-o2", "Op2", 300, 200, 150, 80);
        d.P.Add(op2);
        FpbTestDocuments.Flow(d.P, "x", d.Op, op2, "usage");
        Assert.Equal(new[] { "C4", "G1" }, Ids(d.Root));
    }

    [Fact]
    public void A_usage_from_a_resource_to_an_operator_is_no_C4()
    {
        var d = Good();
        d.P.Elements(C + "InternalLink").Last().Remove();
        FpbTestDocuments.Flow(d.P, "x", d.Res, d.Op, "usage");
        Assert.Empty(Ids(d.Root));
    }

    [Fact]
    public void A_flow_from_an_object_to_itself_is_G3()
    {
        var d = Good();
        FpbTestDocuments.Flow(d.P, "x", d.A, d.A);
        Assert.Equal(new[] { "C2", "G3" }, Ids(d.Root));
    }

    [Fact]
    public void A_second_identical_flow_is_C5()
    {
        var d = Good();
        FpbTestDocuments.Flow(d.P, "x", d.A, d.Op);
        var findings = Check(d.Root).Findings;
        var c5 = Assert.Single(findings);
        Assert.Equal("C5", c5.Rule);
        Assert.NotEmpty(c5.Involved);
    }

    [Fact]
    public void A_normal_and_an_alternative_flow_out_of_one_state_is_C9()
    {
        var d = Good();
        FpbTestDocuments.Flow(d.P, "x", d.A, d.Op, "alternative");
        var findings = Check(d.Root).Findings;
        var c9 = Assert.Single(findings);
        Assert.Equal("C9", c9.Rule);
        Assert.Contains("A", c9.Where);
    }

    [Fact]
    public void An_object_without_any_name_is_D7()
    {
        var d = Good();
        d.B.SetAttributeValue("Name", "");
        DropIdent(d.B, "shortName");
        DropIdent(d.B, "longName");
        Assert.Equal(new[] { "D7" }, Ids(d.Root));
    }

    [Fact]
    public void An_object_with_only_a_long_name_has_a_name()
    {
        var d = Good();
        d.B.SetAttributeValue("Name", "");
        DropIdent(d.B, "shortName");
        Assert.Empty(Ids(d.Root));
    }

    [Fact]
    public void Missing_version_and_revision_make_one_D8_per_process()
    {
        var d = Good();
        DropIdent(d.A, "versionNumber");
        DropIdent(d.B, "revisionNumber");
        var d8 = Assert.Single(Check(d.Root).Findings);
        Assert.Equal("D8", d8.Rule);
        Assert.Equal(2, d8.Involved.Count);

        var two = FpbTestDocuments.Decomposed();
        foreach (var s in two.Descendants(C + "InternalElement").Where(e => (string?)e.Attribute("Name") is "Blank" or "Inner"))
            DropIdent(s, "versionNumber");
        Assert.Equal(new[] { "D8", "D8" }, Ids(two));
    }

    [Fact]
    public void An_operator_without_an_output_is_G1()
    {
        var d = Good();
        d.P.Elements(C + "InternalLink").First(l => (string?)l.Attribute("Name") == "flow f2").Remove();
        Assert.Equal(new[] { "G1", "G4" }, Ids(d.Root));
    }

    [Fact]
    public void A_product_that_goes_in_and_not_out_is_G6()
    {
        var d = Good("energy");
        var found = Check(d.Root).Findings;
        var g6 = Assert.Single(found);
        Assert.Equal("G6", g6.Rule);
        Assert.Contains("Op", g6.Where);
    }

    [Fact]
    public void An_unconnected_state_is_G4()
    {
        var d = Good();
        d.P.Add(FpbTestDocuments.Obj("energy", "p-e", "Spare", 300, 40, 120, 60));
        var g4 = Assert.Single(Check(d.Root).Findings);
        Assert.Equal("G4", g4.Rule);
        Assert.Contains("Spare", g4.Where);
    }

    [Fact]
    public void Two_objects_with_one_unique_identifier_are_D1()
    {
        var d = Good();
        Attr(Attr(d.B, "Identification")!, "uniqueIdent")!.Element(C + "Value")!.Value = "p-a";
        var d1 = Assert.Single(Check(d.Root).Findings);
        Assert.Equal("D1", d1.Rule);
        Assert.Single(d1.Involved);
    }

    // Two elements, two CAEX IDs, one refObj between them and one unique identifier, as FPB.js
    // writes the copy of a boundary state: one element for D1, one group for F9.
    [Fact]
    public void The_copy_of_a_boundary_state_is_not_D1()
    {
        var root = FpbTestDocuments.Decomposed();
        var copy = root.Descendants(C + "InternalElement").First(e => (string?)e.Attribute("ID") == "c-1-s1");
        Attr(Attr(copy, "Identification")!, "uniqueIdent")!.Element(C + "Value")!.Value = "p-1-s1";
        Assert.Empty(Ids(root));

        Attr(Attr(copy, "Identification")!, "shortName")!.Element(C + "Value")!.Value = "Renamed";
        Assert.Equal(new[] { "F9" }, Ids(root));
    }

    // FPB.js reads such a link as a flow of its out side's kind (CaexToFpbJson.js:466-472) and
    // reports nothing here; dropping it would blame two objects that are visibly connected.
    [Theory]
    [InlineData("parallel", false)] // a normal out side linked to a parallel in side
    [InlineData("normal", true)]    // two out sides
    public void A_link_between_unlike_interfaces_still_connects_its_ends(string kind, bool output)
    {
        var d = Good();
        var flow = Pack.Flow(kind);
        d.Root.Descendants(C + "ExternalInterface").First(i => (string?)i.Attribute("ID") == "f1i")
            .SetAttributeValue("RefBaseClassPath", Pack.LibraryAlias + "@" + (output ? flow.Out : flow.In));
        Assert.Empty(Ids(d.Root));
    }

    // IDs are optional in CAEX 3.0: two inputs without one are two states, not one state twice.
    [Fact]
    public void Objects_without_an_ID_are_told_apart()
    {
        var d = Good();
        var c = FpbTestDocuments.Obj("product", "p-c", "C", 300, 40, 120, 60);
        d.P.Add(c);
        FpbTestDocuments.Flow(d.P, "f3", c, d.Op);
        d.A.Attribute("ID")!.Remove();
        c.Attribute("ID")!.Remove();
        Assert.Empty(Ids(d.Root));
    }

    [Fact]
    public void Objects_without_an_ID_that_share_a_unique_identifier_are_D1()
    {
        var d = Good();
        Attr(Attr(d.B, "Identification")!, "uniqueIdent")!.Element(C + "Value")!.Value = "p-a";
        d.A.Attribute("ID")!.Remove();
        d.B.Attribute("ID")!.Remove();
        Assert.Equal(new[] { "D1" }, Ids(d.Root));
    }

    [Fact]
    public void A_link_with_an_unresolved_end_gives_no_C_finding()
    {
        var d = Good();
        d.P.Add(new XElement(C + "InternalLink", new XAttribute("Name", "dangling"),
            new XAttribute("RefPartnerSideA", "p-ao"), new XAttribute("RefPartnerSideB", "nowhere")));
        var unknown = FpbTestDocuments.Flow(d.P, "y", d.A, d.Op);
        var id = (string)unknown.Attribute("RefPartnerSideA")!;
        d.Root.Descendants(C + "ExternalInterface").First(i => (string?)i.Attribute("ID") == id)
            .SetAttributeValue("RefBaseClassPath", "Elsewhere@Lib/Other");
        Assert.DoesNotContain(Ids(d.Root), r => r.StartsWith('C'));
        Assert.Empty(Ids(d.Root));
    }

    [Fact]
    public void Findings_are_sorted_errors_first()
    {
        var d = Good();
        DropIdent(d.A, "versionNumber");
        d.P.Add(FpbTestDocuments.Obj("systemLimit", "second", "Second", 5, 5, 50, 50));
        FpbTestDocuments.Flow(d.P, "x", d.A, d.B);
        var f = Check(d.Root).Findings;
        Assert.True(f.Count >= 3);
        var rank = f.Select(x => x.Severity switch { "error" => 0, "warning" => 1, _ => 2 }).ToList();
        Assert.Equal(rank.OrderBy(r => r), rank);
        Assert.Equal(0, rank[0]);
        Assert.True(rank[^1] > 0);
        Assert.All(f, x => Assert.False(string.IsNullOrEmpty(x.Title)));
    }

    [Fact]
    public void The_counts_add_up()
    {
        var info = Check(Sound());
        Assert.Equal(26, info.RulesChecked + info.RulesNotCheckable);
        Assert.Equal(FpbRules.Checkable.Count(), info.RulesChecked);
        Assert.Equal(2, info.RulesDecidableUnchecked);
        Assert.Equal(24, info.RulesChecked);
        Assert.Equal(1, info.Processes);
        Assert.Equal(FpbRules.Sources, info.Source);
        Assert.True(info.Ok);
        Assert.Equal(info.Errors + info.Warnings + info.Infos, info.Findings.Count);
    }
}
