using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The rules that are about the document rather than about a name: what a library says about
/// itself, how it is versioned, and how it is put together.
/// </summary>
public sealed class GuidelineCheckTests
{
    private const string FullOrigin =
        """<SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1.0.0" OriginVendor="tests" OriginVendorURL="https://example.invalid" LastWritingDateTime="2026-11-12T00:00:00Z" />""";

    private static AmlModel Model(string body, string origin = FullOrigin,
        string fileName = "HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml")
    {
        var xml = $"""
            <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="lib.aml">
              <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
              {origin}
            {body}
            </CAEXFile>
            """;
        return AmlModel.FromTree(XDocument.Parse(xml).Root!, fileName);
    }

    private static string[] Rules(IEnumerable<Finding> findings) => findings.Select(f => f.Rule).ToArray();

    [Fact]
    public void A_library_file_names_its_origin()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib"><Version>1.0.0</Version></RoleClassLib>
            """,
            """<SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1.0.0" OriginVendor="tests" LastWritingDateTime="2026-11-12T00:00:00Z" />""");

        var finding = Assert.Single(GuidelineCheck.Identification(m));
        Assert.Equal("A_NM_01", finding.Rule);
        Assert.Contains("OriginVendorURL", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_complete_origin_is_no_finding()
        => Assert.Empty(GuidelineCheck.Identification(Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib"><Version>1.0.0</Version></RoleClassLib>
            """)));

    [Fact]
    public void A_document_with_an_instance_hierarchy_is_not_a_library_file()
    {
        Assert.True(GuidelineCheck.IsLibraryFile(Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """)));

        Assert.False(GuidelineCheck.IsLibraryFile(Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
              <InstanceHierarchy Name="Plant" ID="ih-1" />
            """)));

        Assert.False(GuidelineCheck.IsLibraryFile(Model("""
              <InstanceHierarchy Name="Plant" ID="ih-1" />
            """)));
    }

    [Fact]
    public void A_library_without_a_version_is_a_mandatory_finding()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """);

        var finding = Assert.Single(GuidelineCheck.Versions(m));
        Assert.Equal("A_V_01", finding.Rule);
        Assert.Equal(RulePriority.Mandatory, GuidelineRules.ById(finding.Rule).Priority);
    }

    [Fact]
    public void A_class_without_a_version_is_a_recommendation()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib">
                <Version>1.0.0</Version>
                <RoleClass Name="Roboter" ID="r-1" />
              </RoleClassLib>
            """);

        var finding = Assert.Single(GuidelineCheck.Versions(m));
        Assert.Equal("A_V_02", finding.Rule);
        Assert.Equal(RulePriority.Recommendation, GuidelineRules.ById(finding.Rule).Priority);
        Assert.Contains("Roboter", finding.Where, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.0.0", true)]
    [InlineData("1.0", false)]
    [InlineData("1.0.0-alpha0.1", true)]
    [InlineData("v1.0.0", false)]
    [InlineData("", false)]
    public void A_version_follows_semantic_versioning(string value, bool ok)
        => Assert.Equal(ok, GuidelineNames.IsSemanticVersion(value));

    [Fact]
    public void A_version_that_is_not_semantic_is_a_finding()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib"><Version>1.0</Version></RoleClassLib>
            """);

        var finding = Assert.Single(GuidelineCheck.Versions(m));
        Assert.Equal("A_V_03", finding.Rule);
        Assert.Contains("1.0", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_nested_class_without_a_base_class_reference_is_a_recommendation()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib">
                <Version>1.0.0</Version>
                <RoleClass Name="Roboter" ID="r-1">
                  <Version>1.0.0</Version>
                  <RoleClass Name="Greifer" ID="r-2" RefBaseClassPath="HSPF_MasterClass_RoleClassLib/Roboter">
                    <Version>1.0.0</Version>
                  </RoleClass>
                  <RoleClass Name="Sauger" ID="r-3"><Version>1.0.0</Version></RoleClass>
                </RoleClass>
              </RoleClassLib>
            """);

        var finding = Assert.Single(GuidelineCheck.Structure(m));
        Assert.Equal("A_S_02", finding.Rule);
        Assert.Contains("Sauger", finding.Where, StringComparison.Ordinal);
    }

    [Fact]
    public void A_class_at_the_top_of_a_library_needs_no_base_class()
        => Assert.Empty(GuidelineCheck.Structure(Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib">
                <RoleClass Name="Roboter" ID="r-1" />
              </RoleClassLib>
            """)));

    // ------------------------------------------------------------------ attributes and units

    /// <summary>An attribute type library that breaks none of the rules, as the baseline to perturb.</summary>
    private static AmlModel Types(string attributeType) => Model($"""
          <AttributeTypeLib Name="HSPF_MasterClass_AttributeTypeLib">
            <Description>Attribute types of the master class library.</Description>
            <Version>1.0.0</Version>
        {attributeType}
          </AttributeTypeLib>
        """);

    private const string CleanType = """
            <AttributeType Name="speedValue" ID="at-1" AttributeDataType="xs:double" Unit="m/s">
              <Description>How fast it moves.</Description>
              <RefSemantic CorrespondingAttributePath="eClass:0173-1#02-AAO677#002" />
            </AttributeType>
        """;

    [Fact]
    public void A_clean_attribute_type_is_no_finding()
        => Assert.Empty(GuidelineCheck.AttributeRules(Types(CleanType)));

    [Theory]
    [InlineData("xs:double", true)]
    [InlineData("xsd:int", true)]
    [InlineData("double", false)]
    [InlineData("xs:number", false)]
    [InlineData("xs:positiveInteger", true)]
    public void A_data_type_is_one_of_the_xsd_built_ins(string value, bool ok)
        => Assert.Equal(ok, GuidelineCheck.IsBuiltInDataType(value));

    [Fact]
    public void A_data_type_the_schema_does_not_know_is_a_finding()
    {
        var m = Types("""
                <AttributeType Name="speedValue" ID="at-1" AttributeDataType="double" Unit="m/s">
                  <Description>How fast it moves.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_NKA_02", finding.Rule);
        Assert.Contains("double", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_unit_with_a_superscript_is_a_finding()
    {
        var m = Types("""
                <AttributeType Name="area" ID="at-1" AttributeDataType="xs:double" Unit="m²">
                  <Description>How large it is.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_NKA_03", finding.Rule);
        Assert.Contains("m^2", finding.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void A_composite_unit_with_two_slashes_wants_parentheses()
    {
        var m = Types("""
                <AttributeType Name="rate" ID="at-1" AttributeDataType="xs:double" Unit="kg/m/s">
                  <Description>How much per what.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_NKA_04", finding.Rule);
    }

    [Fact]
    public void An_attribute_type_without_a_semantic_reference_is_a_recommendation()
    {
        var m = Types("""
                <AttributeType Name="speedValue" ID="at-1" AttributeDataType="xs:double" Unit="m/s">
                  <Description>How fast it moves.</Description>
                </AttributeType>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_AE_ME_01", finding.Rule);
        Assert.Equal(RulePriority.Recommendation, GuidelineRules.ById(finding.Rule).Priority);
    }

    [Fact]
    public void An_attribute_type_without_a_description_says_what_is_missing()
    {
        var m = Types("""
                <AttributeType Name="speedValue" ID="at-1" Unit="m/s">
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m).Where(f => f.Rule == "A_AE_ME_03"));
        Assert.Contains("Description", finding.Problem, StringComparison.Ordinal);
        Assert.Contains("AttributeDataType", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void An_untyped_attribute_in_a_role_class_is_a_mandatory_finding()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib">
                <Description>Roles.</Description>
                <Version>1.0.0</Version>
                <RoleClass Name="Roboter" ID="r-1">
                  <Attribute Name="speedValue" AttributeDataType="xs:double" Unit="m/s" />
                </RoleClass>
              </RoleClassLib>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_AE_ME_02", finding.Rule);
        Assert.Equal(RulePriority.Mandatory, GuidelineRules.ById(finding.Rule).Priority);
        Assert.Contains("speedValue", finding.Where, StringComparison.Ordinal);
    }

    [Fact]
    public void An_attribute_in_an_instance_needs_no_attribute_type()
        => Assert.Empty(GuidelineCheck.AttributeRules(Model("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1">
                  <Attribute Name="speedValue" AttributeDataType="xs:double" Unit="m/s" />
                </InternalElement>
              </InstanceHierarchy>
            """)));

    [Fact]
    public void A_string_attribute_with_a_unit_is_a_finding()
    {
        var m = Types("""
                <AttributeType Name="vendorName" ID="at-1" AttributeDataType="xs:string" Unit="m">
                  <Description>Who built it.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_AE_ME_04", finding.Rule);
        Assert.Contains("empty", finding.Expected, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_numeric_attribute_without_a_unit_is_a_finding()
    {
        var m = Types("""
                <AttributeType Name="speedValue" ID="at-1" AttributeDataType="xs:double">
                  <Description>How fast it moves.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_AE_ME_04", finding.Rule);
    }

    [Fact]
    public void The_marker_ilb_counts_as_a_unit()
        => Assert.Empty(GuidelineCheck.AttributeRules(Types("""
                <AttributeType Name="speedValue" ID="at-1" AttributeDataType="xs:double" Unit="ilb">
                  <Description>How fast it moves.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """)));

    [Fact]
    public void A_structured_attribute_leaves_its_unit_empty()
        => Assert.Empty(GuidelineCheck.AttributeRules(Types("""
                <AttributeType Name="position" ID="at-1">
                  <Description>Where it is.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                  <Attribute Name="x" ID="at-2" AttributeDataType="xs:double" Unit="m">
                    <Description>Across.</Description>
                    <RefSemantic CorrespondingAttributePath="x" />
                  </Attribute>
                </AttributeType>
            """)));

    [Fact]
    public void A_library_without_a_description_is_a_recommendation()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib">
                <Version>1.0.0</Version>
              </RoleClassLib>
            """);

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m));
        Assert.Equal("A_AE_ME_05", finding.Rule);
        Assert.Contains("Description", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Ninety_untyped_attributes_are_ninety_findings()
    {
        var attributes = string.Join("\n", Enumerable.Range(1, 90)
            .Select(i => $"""      <Attribute Name="value{i}" AttributeDataType="xs:double" Unit="m" />"""));
        var m = Model($"""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib">
                <Description>Roles.</Description>
                <Version>1.0.0</Version>
                <RoleClass Name="Roboter" ID="r-1">
            {attributes}
                </RoleClass>
              </RoleClassLib>
            """);

        var findings = GuidelineCheck.AttributeRules(m).ToList();
        Assert.Equal(90, findings.Count);
        Assert.All(findings, f => Assert.Equal("A_AE_ME_02", f.Rule));
    }
}
