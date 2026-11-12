using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The naming rules of the AutomationML guideline, checked as far as a machine can decide them.
/// "Rollconveyor" breaks PascalCasing and is indistinguishable from the correct single word
/// "Roboter": where a rule needs to know word boundaries, the check stops and the catalogue says so.
/// </summary>
public sealed class GuidelineNameTests
{
    private const string Header = """
        <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="lib.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          <SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1.0.0" OriginVendor="tests" OriginVendorURL="https://example.invalid" LastWritingDateTime="2026-11-12T00:00:00Z" />
        """;

    private static AmlModel Model(string body, string fileName = "HSPF_Test_RoleClassLib_AMLEd2_1.0.0.aml") =>
        AmlModel.FromTree(XDocument.Parse(Header + "\n" + body + "\n</CAEXFile>").Root!, fileName);

    private static string[] Rules(IEnumerable<Finding> findings) => findings.Select(f => f.Rule).ToArray();

    [Theory]
    [InlineData("RollConveyor", true)]
    [InlineData("Roboter", true)]
    [InlineData("Roll_Conveyor", false)]
    [InlineData("roll Conveyor", false)]
    [InlineData("rollConveyor", false)]
    [InlineData("", false)]
    public void Pascal_casing_is_decided_by_the_first_letter_and_the_separators(string name, bool ok)
        => Assert.Equal(ok, GuidelineNames.IsPascalCase(name));

    [Theory]
    [InlineData("backColor", true)]
    [InlineData("BackColor", false)]
    [InlineData("back_color", false)]
    [InlineData("IP", true)]
    [InlineData("", false)]
    public void Camel_casing_lets_an_acronym_through(string name, bool ok)
        => Assert.Equal(ok, GuidelineNames.IsCamelCase(name));

    [Fact]
    public void A_library_name_needs_three_components()
    {
        var m = Model("""
              <RoleClassLib Name="MyLib" />
            """);

        var finding = Assert.Single(GuidelineNames.LibraryNames(m));
        Assert.Equal("A_NKL_01", finding.Rule);
        Assert.Contains("MyLib", finding.Where, StringComparison.Ordinal);
        Assert.Contains("Prefix_Domain_Type", finding.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void A_library_name_component_is_pascal_cased()
    {
        var m = Model("""
              <RoleClassLib Name="hspf_MasterClass_RoleClassLib" />
            """);

        var finding = Assert.Single(GuidelineNames.LibraryNames(m));
        Assert.Equal("A_NKL_01", finding.Rule);
        Assert.Contains("hspf", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_domain_may_carry_sub_domains_separated_by_a_dot()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_RobotSystem.Welding_RoleClassLib" />
            """);

        Assert.Empty(GuidelineNames.LibraryNames(m));
    }

    [Fact]
    public void An_empty_sub_domain_is_a_finding()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_Robot..Welding_RoleClassLib" />
            """);

        Assert.Equal(["A_NKL_04"], Rules(GuidelineNames.LibraryNames(m)));
    }

    [Fact]
    public void The_type_component_must_match_the_library_kind()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_SystemUnitClassLib" />
            """);

        var finding = Assert.Single(GuidelineNames.LibraryNames(m));
        Assert.Equal("A_NKL_05", finding.Rule);
        Assert.Contains("RoleClassLib", finding.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void Two_libraries_may_not_share_a_name()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
            """);

        var finding = Assert.Single(GuidelineNames.LibraryNames(m));
        Assert.Equal("A_NKL_01", finding.Rule);
        Assert.Contains("twice", finding.Problem, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_class_name_that_carries_its_type_is_a_recommendation()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_RoleClassLib">
                <RoleClass Name="Roboter_SUC" ID="r-1" />
                <RoleClass Name="Greifer" ID="r-2" />
              </RoleClassLib>
            """);

        var rules = Rules(GuidelineNames.ClassNames(m));
        Assert.Contains("A_NKK_01", rules);
        Assert.Contains("A_NKK_02", rules);
        Assert.Equal(2, rules.Length);
    }

    [Fact]
    public void An_attribute_type_name_is_camel_cased()
    {
        var m = Model("""
              <AttributeTypeLib Name="HSPF_MasterClass_AttributeTypeLib">
                <AttributeType Name="SpeedValue" AttributeDataType="xs:double" Unit="m/s" />
                <AttributeType Name="referenceType" AttributeDataType="xs:string" />
              </AttributeTypeLib>
            """);

        var finding = Assert.Single(GuidelineNames.AttributeNames(m));
        Assert.Equal("A_NKA_01", finding.Rule);
        Assert.Contains("SpeedValue", finding.Where, StringComparison.Ordinal);
    }

    [Fact]
    public void A_library_name_that_ends_in_a_separator_does_not_throw()
    {
        var m = Model("""
              <RoleClassLib Name="HSPF_MasterClass_" />
            """);

        Assert.NotEmpty(GuidelineNames.LibraryNames(m));
    }

    // ------------------------------------------------------------------ file names

    private const string OneLibrary = """
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
        """;

    private const string TwoLibraries = """
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" />
          <InterfaceClassLib Name="HSPF_MasterClass_InterfaceClassLib" />
        """;

    [Fact]
    public void One_library_wants_the_library_name_the_edition_and_the_version_in_the_file_name()
        => Assert.Empty(GuidelineNames.FileName(Model(OneLibrary, "HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml")));

    [Fact]
    public void A_file_name_whose_first_components_differ_from_the_library_name_is_a_finding()
    {
        var finding = Assert.Single(GuidelineNames.FileName(
            Model(OneLibrary, "HSPF_Other_RoleClassLib_AMLEd2_1.0.0.aml")));

        Assert.Equal("A_NKD_01", finding.Rule);
        Assert.Contains("HSPF_MasterClass_RoleClassLib", finding.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_aml_edition_is_a_finding()
    {
        var finding = Assert.Single(GuidelineNames.FileName(
            Model(OneLibrary, "HSPF_MasterClass_RoleClassLib_AMLEd3_1.0.0.aml")));

        Assert.Equal("A_NKD_01", finding.Rule);
        Assert.Contains("AMLEd3", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_library_version_that_is_not_a_b_c_is_a_finding()
    {
        var finding = Assert.Single(GuidelineNames.FileName(
            Model(OneLibrary, "HSPF_MasterClass_RoleClassLib_AMLEd2_1.1.aml")));

        Assert.Equal("A_NKD_01", finding.Rule);
        Assert.Contains("1.1", finding.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Several_libraries_want_the_word_Libraries_in_the_file_name()
    {
        var finding = Assert.Single(GuidelineNames.FileName(
            Model(TwoLibraries, "HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml")));

        Assert.Equal("A_NKD_02", finding.Rule);
        Assert.Contains("Libraries", finding.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void A_release_identifier_that_differs_from_the_origin_version_is_a_finding()
    {
        var finding = Assert.Single(GuidelineNames.FileName(
            Model(TwoLibraries, "HSPF_MasterClass_Libraries_AMLEd2_2.0.0.aml")));

        Assert.Equal("A_NKD_02", finding.Rule);
        Assert.Contains("1.0.0", finding.Expected, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_name_component_is_pascal_cased()
    {
        var m = AmlModel.FromTree(
            XDocument.Parse(Header + "\n  <RoleClassLib Name=\"hspf_MasterClass_RoleClassLib\" />\n</CAEXFile>").Root!,
            "hspf_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml");

        var finding = Assert.Single(GuidelineNames.FileName(m));
        Assert.Equal("A_NKD_03", finding.Rule);
        Assert.Contains("hspf", finding.Problem, StringComparison.Ordinal);
    }
}
