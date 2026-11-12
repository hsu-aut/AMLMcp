using System.Xml.Linq;
using ModelContextProtocol;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// Applying a batch to a loaded document. Every operation is checked against the tree afterwards,
/// and a refusal has to leave the caller's tree exactly as it was.
/// </summary>
public sealed class EditEngineTests
{
    private const string Document = """
        <?xml version="1.0" encoding="utf-8"?>
        <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="plant.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          <SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1" OriginVendor="tests" LastWritingDateTime="2026-11-12T00:00:00Z" />
          <InstanceHierarchy Name="Plant" ID="ih-1">
            <InternalElement Name="Station1" ID="e-1" RefBaseSystemUnitPath="DemoLib/Station">
              <Attribute Name="Capacity" Unit="pcs"><Value>10</Value></Attribute>
              <ExternalInterface Name="Out" ID="i-1" />
              <InternalLink Name="Flow" RefPartnerSideA="i-1" RefPartnerSideB="i-2" />
            </InternalElement>
            <InternalElement Name="Station2" ID="e-2">
              <ExternalInterface Name="In" ID="i-2" />
            </InternalElement>
          </InstanceHierarchy>
          <RoleClassLib Name="DemoRoles">
            <RoleClass Name="Station" ID="r-1" />
          </RoleClassLib>
        </CAEXFile>
        """;

    private static XElement Root() => XDocument.Parse(Document).Root!;

    private static (XElement Root, IReadOnlyList<string> Lines) Apply(XElement root, params EditOperation[] operations)
    {
        var applied = EditEngine.Apply(root, "plant.aml", operations);
        return (applied.Root, applied.Lines);
    }

    private static XElement? Element(XElement root, string name) =>
        root.Descendants().FirstOrDefault(e => (string?)e.Attribute("Name") == name &&
                                               e.Name.LocalName is "InternalElement" or "InstanceHierarchy");

    [Fact]
    public void An_element_is_added_under_the_parent_that_was_named()
    {
        var (root, lines) = Apply(Root(), new EditOperation("addElement", Parent: "Plant", Name: "Station3"));

        var added = Element(root, "Station3");
        Assert.NotNull(added);
        Assert.Equal("InstanceHierarchy", added!.Parent!.Name.LocalName);
        Assert.False(string.IsNullOrWhiteSpace((string?)added.Attribute("ID")));
        Assert.Contains("Station3", Assert.Single(lines), StringComparison.Ordinal);
    }

    [Fact]
    public void An_added_element_may_carry_a_class()
    {
        var (root, _) = Apply(Root(),
            new EditOperation("addElement", Parent: "Plant/Station2", Name: "Gripper", Class: "DemoLib/Gripper"));

        Assert.Equal("DemoLib/Gripper", (string?)Element(root, "Gripper")!.Attribute("RefBaseSystemUnitPath"));
    }

    [Fact]
    public void A_removed_element_takes_its_children_and_its_links_with_it()
    {
        var (root, _) = Apply(Root(), new EditOperation("removeElement", Target: "Plant/Station1"));

        Assert.Null(Element(root, "Station1"));
        Assert.DoesNotContain(root.Descendants(), e => e.Name.LocalName == "InternalLink");
    }

    [Fact]
    public void A_renamed_element_keeps_its_ID_so_references_still_resolve()
    {
        var (root, _) = Apply(Root(), new EditOperation("renameElement", Target: "e-1", Name: "Pruefen"));

        Assert.Equal("e-1", (string?)Element(root, "Pruefen")!.Attribute("ID"));
    }

    [Fact]
    public void An_attribute_is_set_and_an_existing_one_is_replaced_not_doubled()
    {
        var (root, _) = Apply(Root(),
            new EditOperation("setAttribute", Target: "Plant/Station1", Name: "Capacity", Value: "12", Unit: "pcs"),
            new EditOperation("setAttribute", Target: "Plant/Station2", Name: "Hersteller", Value: "Festo"));

        var capacity = Element(root, "Station1")!.Elements()
            .Where(e => e.Name.LocalName == "Attribute" && (string?)e.Attribute("Name") == "Capacity").ToList();
        Assert.Single(capacity);
        Assert.Equal("12", capacity[0].Elements().First(e => e.Name.LocalName == "Value").Value);
        Assert.Equal("Festo", Element(root, "Station2")!.Elements()
            .First(e => e.Name.LocalName == "Attribute").Elements().First().Value);
    }

    [Fact]
    public void An_attribute_is_removed()
    {
        var (root, _) = Apply(Root(),
            new EditOperation("removeAttribute", Target: "Plant/Station1", Name: "Capacity"));

        Assert.DoesNotContain(Element(root, "Station1")!.Elements(), e => e.Name.LocalName == "Attribute");
    }

    [Fact]
    public void An_interface_is_added_and_removed_with_the_links_that_used_it()
    {
        var (added, _) = Apply(Root(), new EditOperation("addInterface", Target: "Plant/Station2", Name: "Out"));
        Assert.Equal(2, Element(added, "Station2")!.Elements().Count(e => e.Name.LocalName == "ExternalInterface"));

        var (removed, _) = Apply(Root(), new EditOperation("removeInterface", Target: "Plant/Station1", Name: "Out"));
        Assert.DoesNotContain(removed.Descendants(), e => e.Name.LocalName == "InternalLink");
    }

    [Fact]
    public void A_link_is_written_in_the_form_that_resolves()
    {
        var (root, _) = Apply(Root(),
            new EditOperation("addInterface", Target: "Plant/Station1", Name: "Spare"),
            new EditOperation("addInterface", Target: "Plant/Station2", Name: "Spare"),
            new EditOperation("addLink", From: "Station1/Spare", To: "Station2/Spare"));

        var links = root.Descendants().Where(e => e.Name.LocalName == "InternalLink").ToList();
        Assert.Equal(2, links.Count);
        var added = links.Last();
        var ids = root.Descendants().Where(e => e.Name.LocalName == "ExternalInterface" &&
                                                (string?)e.Attribute("Name") == "Spare")
            .Select(e => (string?)e.Attribute("ID")).ToList();
        Assert.Contains((string?)added.Attribute("RefPartnerSideA"), ids);
        Assert.Contains((string?)added.Attribute("RefPartnerSideB"), ids);
    }

    [Fact]
    public void A_link_is_removed_by_the_interfaces_it_joins()
    {
        var (root, _) = Apply(Root(), new EditOperation("removeLink", From: "Station1/Out", To: "Station2/In"));

        Assert.DoesNotContain(root.Descendants(), e => e.Name.LocalName == "InternalLink");
    }

    [Fact]
    public void A_class_is_added_to_a_library_that_is_there()
    {
        var (root, _) = Apply(Root(),
            new EditOperation("addLibraryClass", Library: "DemoRoles", Name: "Conveyor", Kind: "RoleClass"));

        var library = root.Elements().First(e => e.Name.LocalName == "RoleClassLib");
        Assert.Equal(2, library.Elements().Count(e => e.Name.LocalName == "RoleClass"));
    }

    [Fact]
    public void A_role_is_set_on_an_element()
    {
        var (root, _) = Apply(Root(),
            new EditOperation("setRole", Target: "Plant/Station2", Role: "DemoRoles/Station"));

        var requirement = Element(root, "Station2")!.Elements()
            .First(e => e.Name.LocalName == "RoleRequirements");
        Assert.Equal("DemoRoles/Station", (string?)requirement.Attribute("RefBaseRoleClassPath"));
    }

    [Fact]
    public void A_class_is_set_on_an_element()
    {
        var (root, _) = Apply(Root(),
            new EditOperation("setClass", Target: "Plant/Station2", Class: "DemoLib/Station"));

        Assert.Equal("DemoLib/Station", (string?)Element(root, "Station2")!.Attribute("RefBaseSystemUnitPath"));
    }

    [Fact]
    public void A_target_that_does_not_exist_is_refused_with_the_operation()
    {
        var refusal = Assert.Throws<McpException>(() =>
            Apply(Root(), new EditOperation("removeElement", Target: "Plant/NoSuchStation")));

        Assert.Contains("NoSuchStation", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("removeElement", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_target_that_matches_twice_is_refused_and_names_the_candidates()
    {
        var twice = Root();
        var hierarchy = twice.Elements().First(e => e.Name.LocalName == "InstanceHierarchy");
        hierarchy.Add(new XElement(hierarchy.Name.Namespace + "InternalElement",
            new XAttribute("Name", "Station1"), new XAttribute("ID", "e-9")));

        var refusal = Assert.Throws<McpException>(() =>
            Apply(twice, new EditOperation("renameElement", Target: "Plant/Station1", Name: "Pruefen")));

        Assert.Contains("e-9", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failing_operation_leaves_the_tree_as_it_was()
    {
        var root = Root();
        var before = root.ToString();

        Assert.Throws<McpException>(() => Apply(root,
            new EditOperation("addElement", Parent: "Plant", Name: "Station3"),
            new EditOperation("removeElement", Target: "Plant/NoSuchStation")));

        Assert.Equal(before, root.ToString());
    }

    [Fact]
    public void An_operation_with_a_fault_of_its_own_is_refused_before_anything_is_touched()
    {
        var refusal = Assert.Throws<McpException>(() =>
            Apply(Root(), new EditOperation("setAttribute", Target: "Plant/Station1")));

        Assert.Contains("needs 'name'", refusal.Message, StringComparison.Ordinal);
    }
}
