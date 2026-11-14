using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbCheckDecompositionTests
{
    private static readonly XNamespace C = AmlModel.C;
    private static FpbPack Pack => FpbPack.Default();

    private static FpbFindingInfo[] Findings(XElement root, params string[] rules) =>
        FpbCheck.Run(FpbTestDocuments.Model(root), Pack).Findings.Where(f => rules.Contains(f.Rule)).ToArray();

    private static XElement ById(XElement root, string id) =>
        root.Descendants(C + "InternalElement").First(e => (string?)e.Attribute("ID") == id);

    private static XElement Attr(XElement e, string name) =>
        e.Elements(C + "Attribute").First(a => (string?)a.Attribute("Name") == name);

    [Fact]
    public void A_consistent_decomposition_has_no_finding() =>
        Assert.Empty(FpbCheck.Run(FpbTestDocuments.Model(FpbTestDocuments.Decomposed()), Pack).Findings);

    [Fact]
    public void A_parent_state_missing_in_the_child_is_F5()
    {
        var root = FpbTestDocuments.Decomposed();
        var copy = ById(root, "c-1-s2");
        foreach (var l in root.Descendants(C + "InternalLink").Where(l =>
                     ((string?)l.Attribute("RefPartnerSideA"))!.StartsWith("c-1-f2") || ((string?)l.Attribute("RefPartnerSideB"))!.StartsWith("c-1-f2")).ToList()) l.Remove();
        copy.Remove();
        var f = Assert.Single(Findings(root, "F5"));
        Assert.Contains("Drilled", f.Message);
        Assert.Single(f.Involved);
    }

    [Fact]
    public void A_flow_to_a_non_state_from_a_decomposed_operator_is_F5_as_in_FPB_js()
    {
        var root = FpbTestDocuments.Decomposed();
        var parent = ById(root, "p-1");
        var op2 = FpbTestDocuments.Obj("operator", "p-1-o2", "Op2", 400, 200, 150, 80);
        parent.Add(op2);
        FpbTestDocuments.Flow(parent, "p-1-f9", ById(root, "p-1-o1"), op2);
        var f = Assert.Single(Findings(root, "F5"));
        Assert.Contains("Op2", f.Message);
    }

    [Theory]
    [InlineData(true, "alternative", "parallel")]
    [InlineData(true, "parallel", "alternative")]
    public void Alternative_outputs_decomposed_into_parallel_flows_is_F8(bool outputs, string parent, string child)
    {
        var f = Assert.Single(Findings(FpbTestDocuments.DecomposedBranching(outputs, parent, child), "F8"));
        Assert.Contains("outputs", f.Message);
    }

    [Fact]
    public void Alternative_inputs_decomposed_into_parallel_flows_is_F8()
    {
        var f = Assert.Single(Findings(FpbTestDocuments.DecomposedBranching(false, "alternative", "parallel"), "F8"));
        Assert.Contains("inputs", f.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_same_branch_kind_is_not_F8(bool outputs) =>
        Assert.Empty(Findings(FpbTestDocuments.DecomposedBranching(outputs, "alternative", "alternative"), "F5", "F8"));

    [Fact]
    public void A_single_flow_says_nothing_for_F8() =>
        Assert.Empty(Findings(FpbTestDocuments.Decomposed(), "F8"));

    [Fact]
    public void Copies_that_differ_in_name_are_F9_once()
    {
        var root = FpbTestDocuments.Decomposed();
        Attr(Attr(ById(root, "c-1-s1"), "Identification"), "shortName").Element(C + "Value")!.Value = "Renamed";
        var f = Assert.Single(Findings(root, "F9"));
        Assert.Equal(2, f.Involved.Count);
    }

    [Fact]
    public void Copies_that_differ_in_characteristics_are_F9()
    {
        var root = FpbTestDocuments.Decomposed();
        ById(root, "p-1-s1").Add(FpbTestDocuments.Attribute("Characteristics", null, FpbTestDocuments.Attribute("Weight", "5")));
        ById(root, "c-1-s1").Add(FpbTestDocuments.Attribute("Characteristics", null, FpbTestDocuments.Attribute("Weight", "6")));
        Assert.Single(Findings(root, "F9"));
    }

    [Fact]
    public void Copies_that_agree_are_not_F9() =>
        Assert.Empty(Findings(FpbTestDocuments.Decomposed(), "F9"));

    /// <summary>Characteristics nested <paramref name="depth"/> levels deep, built without recursion.</summary>
    private static XElement DeepCharacteristics(int depth, string leaf)
    {
        var top = FpbTestDocuments.Attribute("Characteristics", null);
        var current = top;
        for (var level = 1; level <= depth; level++)
        {
            var next = FpbTestDocuments.Attribute("a", level == depth ? leaf : "v");
            current.Add(next);
            current = next;
        }
        return top;
    }

    // A document chooses how deep its attributes go, and a stack overflow cannot be caught: it
    // would end the server. Comparing two copies must not recurse once per level. The deep
    // attributes join the tree after the model is built: the model reads the live tree, and
    // indexing 5000 levels of attribute paths takes seconds of its own that test nothing here.
    [Theory]
    [InlineData("same", false)]
    [InlineData("other", true)]
    public void Deeply_nested_characteristics_of_two_copies_are_compared_without_recursion(string leaf, bool differ)
    {
        var root = FpbTestDocuments.Decomposed();
        var model = FpbTestDocuments.Model(root);
        ById(root, "p-1-s1").Add(DeepCharacteristics(5000, "same"));
        ById(root, "c-1-s1").Add(DeepCharacteristics(5000, leaf));
        var findings = FpbCheck.Run(model, Pack).Findings;
        if (!differ)
        {
            Assert.Empty(findings);
            return;
        }
        var f9 = Assert.Single(findings);
        Assert.Equal("F9", f9.Rule);
        Assert.EndsWith("differ in characteristics.", f9.Message);
    }

    // FPB.js writes a copy with the unique identifier of its original and reads the whole refObj
    // family; on this document it reports nothing.
    [Theory]
    [InlineData("refBaseObj")]
    [InlineData("refAbstractObj")]
    public void Copies_joined_by_a_type_derived_from_refObj_are_copies(string name)
    {
        var root = FpbTestDocuments.Decomposed();
        foreach (var (copy, original) in new[] { ("c-1-s1", "p-1-s1"), ("c-1-s2", "p-1-s2") })
        {
            Attr(ById(root, copy), "refObj").SetAttributeValue("Name", name);
            Attr(Attr(ById(root, copy), "Identification"), "uniqueIdent").Element(C + "Value")!.Value = original;
        }
        Assert.Empty(FpbCheck.Run(FpbTestDocuments.Model(root), Pack).Findings);
    }

    // Two states without an ID are two states: one in the decomposition is no copy of one above, so
    // it is no boundary state (B6), and it does not stand in for the one the decomposition lacks (F5).
    [Fact]
    public void A_state_without_an_ID_in_a_decomposition_is_not_taken_for_one_without_an_ID_above()
    {
        var root = FpbTestDocuments.Decomposed();
        var coolant = FpbTestDocuments.Obj("energy", "p-1-s3", "Coolant", 300, 40, 120, 60);
        ById(root, "p-1").Add(coolant);
        FpbTestDocuments.Flow(ById(root, "p-1"), "p-1-f3", coolant, ById(root, "p-1-o1"));
        var chips = FpbTestDocuments.Obj("product", "c-1-s3", "Chips", 400, 250, 120, 60); // the middle of the child's limit
        ById(root, "c-1").Add(chips);
        FpbTestDocuments.Flow(ById(root, "c-1"), "c-1-f3", ById(root, "c-1-o1"), chips);
        coolant.Attribute("ID")!.Remove();
        chips.Attribute("ID")!.Remove();

        var f5 = Assert.Single(Findings(root, "B6", "F5"));
        Assert.Equal("F5", f5.Rule);
        Assert.Contains("Coolant", f5.Message);
    }

    [Fact]
    public void An_operator_whose_refProcess_names_nothing_has_no_decomposition()
    {
        var root = FpbTestDocuments.Decomposed();
        Attr(ById(root, "p-1-o1"), "refProcess").Element(C + "Value")!.Value = "nowhere";
        Attr(ById(root, "c-1"), "refObj").Remove();
        ById(root, "c-1-s1").Remove(); // would be F5 if a decomposition were found
        Assert.Empty(Findings(root, "F5", "F8"));
    }

    // The cycle is cut where it closes. FPB.js reports nothing on this document either.
    [Fact]
    public void A_decomposition_pointing_at_an_ancestor_gives_no_endless_walk_and_no_finding()
    {
        var root = FpbTestDocuments.Decomposed();
        ById(root, "c-1-o1").Add(FpbTestDocuments.Attribute("refProcess", "p-1"));
        ById(root, "p-1").Add(FpbTestDocuments.Attribute("refObj", "c-1-o1"));
        Assert.Empty(FpbCheck.Run(FpbTestDocuments.Model(root), Pack).Findings);
    }

    // The copies carry the unique identifier of their original, as FPB.js writes them; FPB.js
    // strips the braces of a refObj as well and reports nothing here.
    [Fact]
    public void A_refObj_in_braces_still_joins_a_copy_to_its_original()
    {
        var root = FpbTestDocuments.Decomposed();
        foreach (var (copy, original) in new[] { ("c-1-s1", "p-1-s1"), ("c-1-s2", "p-1-s2") })
        {
            Attr(ById(root, copy), "refObj").Element(C + "Value")!.Value = "{" + original + "}";
            Attr(Attr(ById(root, copy), "Identification"), "uniqueIdent").Element(C + "Value")!.Value = original;
        }
        Assert.Empty(FpbCheck.Run(FpbTestDocuments.Model(root), Pack).Findings);
    }
}
