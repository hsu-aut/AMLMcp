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
}
