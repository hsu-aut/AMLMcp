using System.IO;
using System.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// One fact per finding of the review of 2026-11-12. Most of them are false positives: the checker
/// reported the AutomationML association's own published libraries, and a tool nobody believes is
/// worse than no tool.
/// </summary>
public sealed class GuidelineFindingsTests : IDisposable
{
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private const string Origin =
        """<SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1.0.0" OriginVendor="tests" OriginVendorURL="https://example.invalid" LastWritingDateTime="2026-11-12T00:00:00Z" />""";

    private static string Document(string body, string origin = Origin, string version = "3.0") => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <CAEXFile xmlns="{(version == "3.0" ? "http://www.dke.de/CAEX" : "http://www.dke.de/CAEX")}" SchemaVersion="{version}" FileName="lib.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          {origin}
        {body}
        </CAEXFile>
        """.ReplaceLineEndings();

    private AmlModel Model(string body, string file = "HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml",
        string origin = Origin, string version = "3.0") =>
        AmlModel.Load(_ws.Write(file, Document(body, origin, version)));

    private static string[] Rules(GuidelineInfo result) => result.Findings.Select(f => f.Rule).Distinct().ToArray();

    // R1: this is how the association's own base library writes a typed structure attribute.
    [Fact]
    public void A_structure_member_of_a_typed_attribute_is_not_reported_as_untyped()
    {
        var m = Model("""
          <InterfaceClassLib Name="HSPF_MasterClass_InterfaceClassLib" ID="l-1">
            <Description>Interfaces.</Description>
            <Version>1.0.0</Version>
            <InterfaceClass Name="Port" ID="i-1">
              <Version>1.0.0</Version>
              <Attribute Name="cardinality" RefAttributeType="AutomationMLBaseAttributeTypeLib/Cardinality">
                <Attribute Name="minOccur" AttributeDataType="xs:unsignedInt" />
                <Attribute Name="maxOccur" AttributeDataType="xs:unsignedInt" />
              </Attribute>
            </InterfaceClass>
          </InterfaceClassLib>
        """, "HSPF_MasterClass_InterfaceClassLib_AMLEd2_1.0.0.aml");

        var rules = Rules(GuidelineCheck.Run(m));
        Assert.DoesNotContain("A_AE_ME_02", rules);
        Assert.DoesNotContain("A_AE_ME_04", rules);
    }

    // R2: a derived class that overrides a value inherits the type from the class it overrides.
    [Fact]
    public void An_attribute_that_overrides_a_typed_one_of_its_base_class_is_not_reported()
    {
        var m = Model("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>Roles.</Description>
            <Version>1.0.0</Version>
            <RoleClass Name="Station" ID="r-1">
              <Version>1.0.0</Version>
              <Attribute Name="speed" AttributeDataType="xs:double" Unit="m/s" RefAttributeType="HSPF_MasterClass_AttributeTypeLib/speed" />
            </RoleClass>
            <RoleClass Name="FastStation" ID="r-2" RefBaseClassPath="HSPF_MasterClass_RoleClassLib/Station">
              <Version>1.0.0</Version>
              <Attribute Name="speed" AttributeDataType="xs:double" Unit="m/s"><Value>9</Value></Attribute>
            </RoleClass>
          </RoleClassLib>
        """);

        Assert.DoesNotContain("A_AE_ME_02", Rules(GuidelineCheck.Run(m)));
    }

    // R3: the rule says "In CAEX 3.0". A finding that contradicts its own reason is worthless.
    [Fact]
    public void A_caex_2_15_document_is_not_measured_against_a_caex_3_0_rule()
    {
        var m = Model("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>Roles.</Description>
            <Version>1.0.0</Version>
            <RoleClass Name="Station" ID="r-1">
              <Version>1.0.0</Version>
              <Attribute Name="speed" AttributeDataType="xs:double" Unit="m/s" />
            </RoleClass>
          </RoleClassLib>
        """, version: "2.15");

        Assert.DoesNotContain("A_AE_ME_02", Rules(GuidelineCheck.Run(m)));
    }

    // R4: a VersionReference names a file that need not exist, and A_S_4 asks for the server path
    // of an offline copy. Both are absolute on purpose.
    [Fact]
    public void A_version_reference_is_not_a_misplaced_library()
    {
        var m = Model("""
          <ExternalReference Alias="V_2-2-0" Path="https://automationml.example/public/AutomationML_Base_Libraries_AMLEd2_2.2.0.aml">
            <Description>VersionRef</Description>
            <Version>OldVersion</Version>
          </ExternalReference>
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
        """);

        var rules = Rules(GuidelineCheck.Run(m));
        Assert.DoesNotContain("A_S_1", rules);
        Assert.DoesNotContain("A_S_3", rules);
    }

    [Fact]
    public void An_extension_reference_is_not_a_misplaced_library()
    {
        var m = Model("""
          <ExternalReference Alias="Parent" Path="https://automationml.example/parent.aml">
            <Version>Extension</Version>
          </ExternalReference>
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
        """);

        Assert.DoesNotContain("A_S_3", Rules(GuidelineCheck.Run(m)));
    }

    // R5: the rule's own figure keeps the author's libraries in a folder beside
    // _AMLExternalLibraries, so a path inside the document folder proves nothing.
    [Fact]
    public void A_library_beside_the_document_is_not_reported()
    {
        var m = Model("""
          <ExternalReference Alias="Demo" Path="DemoLib.aml" />
          <ExternalReference Alias="Own" Path="eigeneLibs/DemoLib.aml" />
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
        """);

        Assert.DoesNotContain("A_S_1", Rules(GuidelineCheck.Run(m)));
    }

    [Fact]
    public void A_library_outside_the_document_folder_is_still_reported()
    {
        var m = Model("""
          <ExternalReference Alias="Demo" Path="../lib/DemoLib.aml" />
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
        """);

        Assert.Contains("A_S_1", Rules(GuidelineCheck.Run(m)));
    }

    // R6: the guideline governs libraries. An attribute of an instance carries the name its class
    // gave it, and the person reading the plant model cannot change it.
    [Fact]
    public void A_plant_model_is_not_measured_against_the_library_modelling_rules()
    {
        var m = Model("""
          <InstanceHierarchy Name="Plant" ID="ih-1">
            <InternalElement Name="Station1" ID="e-1">
              <Attribute Name="InitialMarking" AttributeDataType="xs:int" />
              <Attribute Name="SpindleSpeed" AttributeDataType="xs:double" />
            </InternalElement>
          </InstanceHierarchy>
        """, "plant.aml");

        var result = GuidelineCheck.Run(m);
        Assert.Equal("project", result.Scope);
        Assert.Empty(result.Findings);
    }

    // R8: a file with several libraries is one collection, and the guideline asks that collection
    // to identify itself too.
    [Fact]
    public void A_collection_without_an_origin_is_reported()
    {
        var m = Model("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
          <InterfaceClassLib Name="HSPF_MasterClass_InterfaceClassLib" ID="l-2"><Description>d</Description><Version>1.0.0</Version></InterfaceClassLib>
        """, "HSPF_MasterClass_Libraries_AMLEd2_1.0.0.aml", origin: "");

        Assert.Contains("A_NM_01", Rules(GuidelineCheck.Run(m)));
    }

    // R9: A_V_03 claimed to check version numbers and looked past attribute types.
    [Fact]
    public void An_attribute_type_with_a_broken_version_is_reported()
    {
        var m = Model("""
          <AttributeTypeLib Name="HSPF_MasterClass_AttributeTypeLib" ID="l-1">
            <Description>d</Description>
            <Version>1.0.0</Version>
            <AttributeType Name="speedValue" ID="at-1" AttributeDataType="xs:double" Unit="m/s">
              <Description>d</Description>
              <Version>not a version</Version>
              <RefSemantic CorrespondingAttributePath="x" />
            </AttributeType>
          </AttributeTypeLib>
        """, "HSPF_MasterClass_AttributeTypeLib_AMLEd2_1.0.0.aml");

        Assert.Contains("A_V_03", Rules(GuidelineCheck.Run(m)));
    }

    // A_AE_ME_07, new in V1.4.6 and missing from the catalogue the review found.
    [Fact]
    public void A_class_without_an_id_is_reported()
    {
        var m = Model("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>d</Description>
            <Version>1.0.0</Version>
            <RoleClass Name="Station"><Version>1.0.0</Version></RoleClass>
          </RoleClassLib>
        """);

        var finding = Assert.Single(GuidelineCheck.Run(m).Findings, f => f.Rule == "A_AE_ME_07");
        Assert.Contains("Station", finding.Where, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_classes_with_the_same_id_are_reported()
    {
        var m = Model("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>d</Description>
            <Version>1.0.0</Version>
            <RoleClass Name="Station" ID="r-1"><Version>1.0.0</Version></RoleClass>
            <RoleClass Name="Pruefer" ID="r-1"><Version>1.0.0</Version></RoleClass>
          </RoleClassLib>
        """);

        Assert.Contains("A_AE_ME_07", Rules(GuidelineCheck.Run(m)));
    }

    // R10: 90 findings against one rule are not 90 broken rules.
    [Fact]
    public void The_note_after_a_write_counts_findings_and_names_the_rules()
    {
        var m = Model("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>d</Description>
            <Version>1.0.0</Version>
            <RoleClass Name="Station" ID="r-1">
              <Version>1.0.0</Version>
              <Attribute Name="a" AttributeDataType="xs:double" Unit="m" />
              <Attribute Name="b" AttributeDataType="xs:double" Unit="m" />
            </RoleClass>
          </RoleClassLib>
        """);

        var note = AmlTools.GuidelineNote(m);

        Assert.NotNull(note);
        Assert.Contains("2 mandatory finding(s)", note, StringComparison.Ordinal);
        Assert.Contains("A_AE_ME_02", note, StringComparison.Ordinal);
        Assert.DoesNotContain("2 mandatory rule(s)", note, StringComparison.Ordinal);
    }

    // The answer must not call a rule it could decide undecidable.
    [Fact]
    public void The_answer_counts_the_rules_the_file_could_answer_apart()
    {
        var text = AmlTools.GuidelineText(GuidelineCheck.Run(Model("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
        """)));

        Assert.Contains("2 of which the file would answer", text, StringComparison.Ordinal);
    }
}
