using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>An interface can carry attributes, which a flow port needs for its coordinate.</summary>
public sealed class WriteInterfaceAttributeTests
{
    private static readonly XNamespace C = AmlModel.C;

    private static AttributeSpec Attr(string name, string? value = null, params AttributeSpec[] members) =>
        new(name, value, null, null, null, members.Length == 0 ? null : members);

    private static DocumentSpec Spec(params InterfaceSpec[] interfaces) =>
        new(null, null, null, null, null,
            new[]
            {
                new HierarchySpec("Plant", null,
                    new[] { new ElementSpec("Pump", null, null, null, null, null, interfaces, null, null) }, null),
            });

    private static XElement Render(DocumentSpec spec) =>
        CaexWriter.Document(SpecCompletion.Complete(spec), "written.aml");

    [Fact]
    public void An_interface_can_carry_an_attribute()
    {
        var document = Render(Spec(new InterfaceSpec("Out", null, new[] { Attr("Pressure", "4") })));

        var attribute = document.Descendants(C + "ExternalInterface").Single().Element(C + "Attribute");
        Assert.NotNull(attribute);
        Assert.Equal("Pressure", (string?)attribute!.Attribute("Name"));
        Assert.Equal("4", (string?)attribute.Element(C + "Value"));
    }

    [Fact]
    public void An_interface_attribute_can_have_members()
    {
        var document = Render(Spec(new InterfaceSpec("Out", null,
            new[] { Attr("PortCoordinate", null, Attr("x", "10"), Attr("y", "20")) })));

        var coordinate = document.Descendants(C + "ExternalInterface").Single().Element(C + "Attribute")!;
        var members = coordinate.Elements(C + "Attribute").ToDictionary(a => (string)a.Attribute("Name")!, a => (string?)a.Element(C + "Value"));
        Assert.Equal("10", members["x"]);
        Assert.Equal("20", members["y"]);
    }

    [Fact]
    public void An_interface_with_attributes_still_validates()
    {
        var document = Render(Spec(new InterfaceSpec("Out", null,
            new[] { Attr("PortCoordinate", null, Attr("x", "10"), Attr("y", "20")) })));

        Assert.Empty(CaexSchema.Validate(document));
    }

    [Fact]
    public void A_class_interface_can_carry_an_attribute_too()
    {
        var spec = new DocumentSpec(null, null, null, null,
            new[]
            {
                new LibrarySpec("Units", "SystemUnitClass", new[]
                {
                    new ClassSpec("Pump", null, null, null,
                        new[] { new InterfaceSpec("Out", null, new[] { Attr("Pressure", "4") }) }),
                }),
            }, null);

        var cls = Render(spec).Descendants(C + "ExternalInterface").Single();
        Assert.Equal("Pressure", (string?)cls.Element(C + "Attribute")!.Attribute("Name"));
    }

    [Fact]
    public void A_reference_on_an_interface_attribute_is_checked_like_any_other()
    {
        var spec = Spec(new InterfaceSpec("Out", null,
            new[] { new AttributeSpec("refObj", null, null, null, "Plant/Nowhere", null) }));

        Assert.Contains(WriteSpec.Validate(spec), f => f.Contains("Plant/Nowhere"));
    }

    [Fact]
    public void A_reference_on_an_interface_attribute_brings_the_attribute_type_it_needs()
    {
        var spec = Spec(new InterfaceSpec("Out", null,
            new[] { new AttributeSpec("refObj", null, null, null, "Plant/Pump", null) }));

        Assert.Empty(WriteSpec.Validate(spec));
        var completed = SpecCompletion.Complete(spec);
        Assert.Contains(completed.Libraries!, l => l.Name == "AmlMcpReferenceLib" && l.Kind == "AttributeType");
    }
}
