using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The answer to an edit is a diff on the model, because the person deciding whether to let it
/// happen reads elements and links, not XML. Elements are matched by ID, so a rename shows up as a
/// rename and not as a removal next to an addition.
/// </summary>
public sealed class EditDiffTests
{
    private const string Document = """
        <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="plant.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          <SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1" OriginVendor="tests" LastWritingDateTime="2026-11-12T00:00:00Z" />
          <InstanceHierarchy Name="Plant" ID="ih-1">
            <InternalElement Name="Station1" ID="e-1">
              <Attribute Name="Capacity"><Value>10</Value></Attribute>
              <ExternalInterface Name="Out" ID="i-1" />
              <InternalLink Name="Flow" RefPartnerSideA="i-1" RefPartnerSideB="i-2" />
            </InternalElement>
            <InternalElement Name="Station2" ID="e-2">
              <ExternalInterface Name="In" ID="i-2" />
            </InternalElement>
          </InstanceHierarchy>
        </CAEXFile>
        """;

    private static readonly XNamespace C = "http://www.dke.de/CAEX";

    private static AmlModel Model(XElement root) => AmlModel.FromTree(root, "plant.aml");

    private static XElement Fresh() => XDocument.Parse(Document).Root!;

    private static XElement Named(XElement root, string name) =>
        root.Descendants().First(e => (string?)e.Attribute("Name") == name);

    /// <summary>The diff between the document above and the same document after one change.</summary>
    private static DiffInfo DiffAfter(Action<XElement> change)
    {
        var changed = Fresh();
        change(changed);
        return EditDiff.Between(Model(Fresh()), Model(changed));
    }

    [Fact]
    public void An_added_element_is_named_with_its_path()
    {
        var diff = DiffAfter(root => Named(root, "Plant").Add(
            new XElement(C + "InternalElement", new XAttribute("Name", "Station3"), new XAttribute("ID", "e-3"))));

        Assert.Contains("Plant/Station3", Assert.Single(diff.AddedElements), StringComparison.Ordinal);
        Assert.Empty(diff.RemovedElements);
    }

    [Fact]
    public void A_removed_element_is_named_with_its_path()
    {
        var diff = DiffAfter(root => Named(root, "Station2").Remove());

        Assert.Contains("Plant/Station2", Assert.Single(diff.RemovedElements), StringComparison.Ordinal);
        Assert.Empty(diff.AddedElements);
    }

    [Fact]
    public void A_renamed_element_shows_both_names_and_not_an_add_and_a_remove()
    {
        var diff = DiffAfter(root => Named(root, "Station1").SetAttributeValue("Name", "Pruefen"));

        var renamed = Assert.Single(diff.RenamedElements);
        Assert.Contains("Station1", renamed, StringComparison.Ordinal);
        Assert.Contains("Pruefen", renamed, StringComparison.Ordinal);
        Assert.Empty(diff.AddedElements);
        Assert.Empty(diff.RemovedElements);
    }

    [Fact]
    public void A_changed_attribute_shows_the_old_and_the_new_value()
    {
        var diff = DiffAfter(root => Named(root, "Capacity").Elements(C + "Value").First().Value = "12");

        var changed = Assert.Single(diff.ChangedAttributes);
        Assert.Contains("Capacity", changed, StringComparison.Ordinal);
        Assert.Contains("10", changed, StringComparison.Ordinal);
        Assert.Contains("12", changed, StringComparison.Ordinal);
    }

    [Fact]
    public void An_added_attribute_says_so_rather_than_showing_a_change_from_nothing()
    {
        var diff = DiffAfter(root => Named(root, "Station2").Add(
            new XElement(C + "Attribute", new XAttribute("Name", "Hersteller"),
                new XElement(C + "Value", "Festo"))));

        Assert.Contains("added", Assert.Single(diff.ChangedAttributes), StringComparison.Ordinal);
    }

    [Fact]
    public void A_removed_link_is_named_by_the_interfaces_it_joined()
    {
        var diff = DiffAfter(root => Named(root, "Flow").Remove());

        var removed = Assert.Single(diff.RemovedLinks);
        Assert.Contains("Station1.Out", removed, StringComparison.Ordinal);
        Assert.Contains("Station2.In", removed, StringComparison.Ordinal);
        Assert.Empty(diff.AddedLinks);
    }

    [Fact]
    public void A_document_that_did_not_change_has_an_empty_diff()
    {
        var diff = DiffAfter(_ => { });

        Assert.Equal(0, diff.Touched);
        Assert.Empty(diff.AddedElements);
        Assert.Empty(diff.RemovedElements);
        Assert.Empty(diff.RenamedElements);
        Assert.Empty(diff.ChangedAttributes);
        Assert.Empty(diff.AddedLinks);
        Assert.Empty(diff.RemovedLinks);
        Assert.Contains("nothing", EditDiff.Text(diff), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_text_and_the_structured_diff_say_the_same_thing()
    {
        var diff = DiffAfter(root =>
        {
            Named(root, "Capacity").Elements(C + "Value").First().Value = "12";
            Named(root, "Station2").SetAttributeValue("Name", "Pruefen");
        });

        var text = EditDiff.Text(diff);
        Assert.Equal(2, diff.Touched);
        foreach (var entry in diff.ChangedAttributes.Concat(diff.RenamedElements))
            Assert.Contains(entry, text, StringComparison.Ordinal);
    }
}
