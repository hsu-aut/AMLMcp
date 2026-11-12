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

        var finding = Assert.Single(GuidelineCheck.AttributeRules(m), f => f.Rule == "A_AE_ME_03");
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

    // V1.4.6 asks for the unit of a numeric attribute "soweit verfuegbar". Whether one exists for
    // a count such as MaxOccur is not in the file, so this half of the rule is not reported.
    [Fact]
    public void A_numeric_attribute_without_a_unit_is_not_reported()
    {
        var m = Types("""
                <AttributeType Name="speedValue" ID="at-1" AttributeDataType="xs:double">
                  <Description>How fast it moves.</Description>
                  <RefSemantic CorrespondingAttributePath="x" />
                </AttributeType>
            """);

        Assert.Empty(GuidelineCheck.AttributeRules(m));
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

    // ------------------------------------------------------------------ external libraries

    [Fact]
    public void An_external_library_from_outside_the_document_folder_belongs_in_AMLExternalLibraries()
    {
        var m = Model("""
              <ExternalReference Alias="Base" Path="../libs/AutomationML_ComponentBase_RoleClassLib.aml" />
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """);

        var finding = Assert.Single(GuidelineCheck.ExternalLibraries(m));
        Assert.Equal("A_S_1", finding.Rule);
        Assert.Contains("_AMLExternalLibraries", finding.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_external_references_may_not_share_an_alias()
    {
        var m = Model("""
              <ExternalReference Alias="Base" Path="_AMLExternalLibraries/One.aml" />
              <ExternalReference Alias="Base" Path="_AMLExternalLibraries/Two.aml" />
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """);

        var finding = Assert.Single(GuidelineCheck.ExternalLibraries(m));
        Assert.Equal("A_S_2", finding.Rule);
        Assert.Contains("Base", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void An_absolute_path_is_a_finding()
    {
        var m = Model("""
              <ExternalReference Alias="Base" Path="C:/libs/One.aml" />
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """);

        var finding = Assert.Single(GuidelineCheck.ExternalLibraries(m));
        Assert.Equal("A_S_3", finding.Rule);
    }

    [Fact]
    public void A_url_is_reported_once_and_under_A_S_3()
    {
        var m = Model("""
              <ExternalReference Alias="Base" Path="https://example.invalid/One.aml" />
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """);

        var finding = Assert.Single(GuidelineCheck.ExternalLibraries(m));
        Assert.Equal("A_S_3", finding.Rule);
    }

    [Fact]
    public void A_reference_into_the_right_folder_is_no_finding()
        => Assert.Empty(GuidelineCheck.ExternalLibraries(Model("""
              <ExternalReference Alias="AutomationML_ComponentBase_RoleClassLib" Path="_AMLExternalLibraries/AutomationML_ComponentBase_RoleClassLib.aml" />
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """)));

    // ------------------------------------------------------------------ the whole run

    private const string CleanLibrary = """
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>Roles of the master class library.</Description>
            <Version>1.0.0</Version>
            <RoleClass Name="Roboter" ID="r-1">
              <Description>A robot.</Description>
              <Version>1.0.0</Version>
            </RoleClass>
          </RoleClassLib>
        """;

    [Fact]
    public void A_clean_library_has_no_findings()
    {
        var result = GuidelineCheck.Run(Model(CleanLibrary));

        Assert.True(result.Ok, string.Join("; ", result.Findings.Select(f => f.Rule + " " + f.Problem)));
        Assert.Equal("library", result.Scope);
        Assert.Equal(0, result.Mandatory);
    }

    [Fact]
    public void A_project_is_not_checked_against_the_library_naming_rules()
    {
        var result = GuidelineCheck.Run(Model("""
              <RoleClassLib Name="MyLib" />
              <InstanceHierarchy Name="Plant" ID="ih-1" />
            """));

        Assert.Equal("project", result.Scope);
        Assert.DoesNotContain(result.Findings, f => f.Rule.StartsWith("A_NKL", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Findings, f => f.Rule.StartsWith("A_NKD", StringComparison.Ordinal));
        Assert.DoesNotContain(result.Findings, f => f.Rule == "A_V_01");
    }

    [Fact]
    public void The_library_flag_overrides_what_the_document_looks_like()
    {
        var document = """
              <RoleClassLib Name="MyLib" />
              <InstanceHierarchy Name="Plant" ID="ih-1" />
            """;

        Assert.Contains(GuidelineCheck.Run(Model(document), library: true).Findings,
            f => f.Rule == "A_NKL_01");
        Assert.Equal("project", GuidelineCheck.Run(Model(CleanLibrary), library: false).Scope);
    }

    [Fact]
    public void Findings_come_mandatory_first_and_then_by_rule_id()
    {
        var result = GuidelineCheck.Run(Model("""
              <RoleClassLib Name="MyLib">
                <RoleClass Name="Roboter_SUC" ID="r-1" />
              </RoleClassLib>
            """));

        var priorities = result.Findings.Select(f => f.Priority).ToList();
        Assert.Equal(priorities.OrderBy(p => p, StringComparer.Ordinal).ToList(), priorities);
        Assert.Equal("mandatory", priorities[0]);
    }

    [Fact]
    public void Every_finding_names_a_rule_the_catalogue_knows()
    {
        var result = GuidelineCheck.Run(Model("""
              <ExternalReference Alias="Base" Path="C:/libs/One.aml" />
              <RoleClassLib Name="MyLib">
                <RoleClass Name="roboter_SUC" ID="r-1">
                  <Attribute Name="SpeedValue" AttributeDataType="double" Unit="m²" />
                </RoleClass>
              </RoleClassLib>
            """));

        Assert.NotEmpty(result.Findings);
        foreach (var finding in result.Findings)
            Assert.Equal(finding.Requirement, GuidelineRules.ById(finding.Rule).Requirement);
    }

    [Fact]
    public void The_result_says_how_many_rules_were_not_checked()
    {
        var result = GuidelineCheck.Run(Model(CleanLibrary));

        Assert.Equal(40, result.RulesNotCheckable);
        Assert.Equal(26, result.RulesChecked);
        Assert.Equal(2, result.RulesDecidableUnchecked);
        Assert.Contains("V1.4.6", result.Source, StringComparison.Ordinal);
    }

    [Fact]
    public void A_project_checks_fewer_rules_and_says_so()
        => Assert.Equal(17, GuidelineCheck.Run(Model(CleanLibrary), library: false).RulesChecked);
}
