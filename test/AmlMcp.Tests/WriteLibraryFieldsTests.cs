using System.IO;
using System.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The server wrote libraries that its own guideline check then complained about, and nothing in
/// the write description could have set the missing fields. These are those fields.
/// </summary>
public sealed class WriteLibraryFieldsTests : IDisposable
{
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private DocumentStore Store() =>
        new(ServerOptions.Parse(["--root", _ws.Dir, "--write", _ws.Dir], _ => null));

    private string Write(DocumentSpec spec, string name)
    {
        var path = Path.Combine(_ws.Dir, name);
        Answer.Ok(AmlTools.WriteAmlDocument(Store(), path, spec));
        return path;
    }

    private const string OneLibraryFile = "HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml";
    private const string CollectionFile = "HSPF_MasterClass_Libraries_AMLEd2_1.0.0.aml";

    /// <summary>One role library with one class, which is the least the writer accepts.</summary>
    private static DocumentSpec Roles(string? description = "Roles of the master class library",
        string? version = "1.0.0", string? classVersion = "1.0.0",
        AttributeSpec? attribute = null, OriginSpec? origin = null) =>
        new(null, null, "A library of roles", null,
            [new LibrarySpec("HSPF_MasterClass_RoleClassLib", "RoleClass",
                [new ClassSpec("Roboter", null, "A robot",
                    attribute is null ? null : [attribute], null, classVersion)],
                description, version)],
            null, origin);

    /// <summary>
    /// The attribute type library and the role library that uses it. An attribute may only name a
    /// type the document can resolve, so the two travel together.
    /// </summary>
    private static DocumentSpec Collection(OriginSpec? origin = null) =>
        new(null, null, "A collection of libraries", null,
            [
                new LibrarySpec("HSPF_MasterClass_AttributeTypeLib", "AttributeType",
                    [new ClassSpec("speed", null, "How fast something moves", null, null, "1.0.0")],
                    "Attribute types of the master class library", "1.0.0"),
                new LibrarySpec("HSPF_MasterClass_RoleClassLib", "RoleClass",
                    [new ClassSpec("Roboter", null, "A robot",
                        [new AttributeSpec("speed", "2", null, "m/s", null, null,
                            "HSPF_MasterClass_AttributeTypeLib/speed", "xs:double")],
                        null, "1.0.0")],
                    "Roles of the master class library", "1.0.0"),
            ],
            null, origin);

    [Fact]
    public void A_library_can_carry_a_description_and_a_version()
    {
        var text = File.ReadAllText(Write(Roles(), OneLibraryFile));

        Assert.Contains("<Description>Roles of the master class library</Description>", text, StringComparison.Ordinal);
        Assert.Contains("<Version>1.0.0</Version>", text, StringComparison.Ordinal);
        // CAEX fixes the order of the two.
        Assert.True(text.IndexOf("<Description>Roles", StringComparison.Ordinal)
                    < text.IndexOf("<Version>1.0.0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_class_can_carry_a_version()
    {
        var text = File.ReadAllText(Write(Roles(classVersion: "2.1.0"), OneLibraryFile));

        Assert.Contains("<Version>2.1.0</Version>", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_attribute_can_name_the_attribute_type_it_comes_from()
    {
        var text = File.ReadAllText(Write(Collection(), CollectionFile));

        Assert.Contains("RefAttributeType=\"HSPF_MasterClass_AttributeTypeLib/speed\"", text, StringComparison.Ordinal);
        Assert.Contains("AttributeDataType=\"xs:double\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_document_can_name_the_vendor_it_comes_from()
    {
        var text = File.ReadAllText(Write(
            Roles(origin: new OriginSpec("MasterClass_Libraries", "HSPF", "https://example.invalid/libs", "1.0.0")),
            OneLibraryFile));

        Assert.Contains("OriginVendorURL=\"https://example.invalid/libs\"", text, StringComparison.Ordinal);
        Assert.Contains("OriginVendor=\"HSPF\"", text, StringComparison.Ordinal);
        Assert.Contains("OriginName=\"MasterClass_Libraries\"", text, StringComparison.Ordinal);
        Assert.Contains("OriginVersion=\"1.0.0\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_document_without_an_origin_still_says_who_wrote_it()
    {
        var text = File.ReadAllText(Write(Roles(), OneLibraryFile));

        Assert.Contains("OriginName=\"aml-mcp\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("OriginVendorURL", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_library_a_class_and_an_attribute_type_carry_an_ID()
        => Assert.Empty(GuidelineCheck.Identity(AmlModel.Load(Write(Collection(), CollectionFile))));

    // The point of the exercise: what the server writes passes the check the server runs.
    [Fact]
    public void A_library_written_with_these_fields_breaks_no_mandatory_rule()
    {
        var path = Write(
            Collection(new OriginSpec("MasterClass_Libraries", "HSPF", "https://example.invalid/libs", "1.0.0")),
            CollectionFile);

        var result = GuidelineCheck.Run(AmlModel.Load(path));

        Assert.Equal(0, result.Mandatory);
        Assert.Null(AmlTools.GuidelineNote(AmlModel.Load(path)));
    }
}
