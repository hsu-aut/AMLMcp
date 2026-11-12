using System.IO;
using System.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The tool that reports the guideline findings, and the one line a write or an edit says about
/// them. Nothing here refuses anything: the conventions are reported, never enforced.
/// </summary>
public sealed class GuidelineToolTests : IDisposable
{
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private const string Origin =
        """<SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1.0.0" OriginVendor="tests" OriginVendorURL="https://example.invalid" LastWritingDateTime="2026-11-12T00:00:00Z" />""";

    private static string Document(string body, string origin = Origin) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="lib.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          {origin}
        {body}
        </CAEXFile>
        """.ReplaceLineEndings();

    private DocumentStore Store() =>
        new(ServerOptions.Parse(["--root", _ws.Dir, "--write", _ws.Dir]));

    /// <summary>A library whose role class carries three attributes that no attribute type backs.</summary>
    private string ThreeUntyped()
    {
        var attributes = string.Join("\n", Enumerable.Range(1, 3)
            .Select(i => $"""      <Attribute Name="value{i}" AttributeDataType="xs:double" Unit="m" />"""));
        return _ws.Write("HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml", Document($"""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>Roles.</Description>
            <Version>1.0.0</Version>
            <RoleClass Name="Roboter" ID="r-1">
              <Description>A robot.</Description>
              <Version>1.0.0</Version>
        {attributes}
            </RoleClass>
          </RoleClassLib>
        """));
    }

    [Fact]
    public void The_tool_reports_one_line_per_rule_and_not_one_per_place()
    {
        var text = Answer.Text(Answer.Ok(AmlTools.CheckGuidelines(Store(), ThreeUntyped())));

        Assert.Equal(1, text.Split("A_AE_ME_02").Length - 1);
        Assert.Contains("3 place", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_text_names_the_rule_id_and_its_priority()
    {
        var text = Answer.Text(Answer.Ok(AmlTools.CheckGuidelines(Store(), ThreeUntyped())));

        Assert.Contains("A_AE_ME_02", text, StringComparison.Ordinal);
        Assert.Contains("mandatory", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_text_says_how_many_rules_the_server_cannot_check()
    {
        var text = Answer.Text(Answer.Ok(AmlTools.CheckGuidelines(Store(), ThreeUntyped())));

        Assert.Contains("40", text, StringComparison.Ordinal);
        Assert.Contains("V1.4.6", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_structured_half_carries_every_place()
    {
        var data = Answer.Data(Answer.Ok(AmlTools.CheckGuidelines(Store(), ThreeUntyped())));

        Assert.Equal(3, data.GetProperty("findings").GetArrayLength());
        Assert.Equal("library", data.GetProperty("scope").GetString());
        Assert.False(data.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void A_document_outside_the_read_fence_is_refused()
    {
        using var elsewhere = new Workspace();
        var outside = elsewhere.Write("secret.aml", Document("""
          <RoleClassLib Name="HSPF_Secret_RoleClassLib" />
        """));
        var store = new DocumentStore(ServerOptions.Parse(["--root", _ws.Dir]));

        var message = Answer.Error(AmlTools.CheckGuidelines(store, outside));

        Assert.DoesNotContain("Secret", message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_clean_library_is_reported_as_clean()
    {
        var path = _ws.Write("HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml", Document("""
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <Description>Roles.</Description>
            <Version>1.0.0</Version>
          </RoleClassLib>
        """));

        var text = Answer.Text(Answer.Ok(AmlTools.CheckGuidelines(Store(), path)));

        Assert.Contains("follows", text, StringComparison.OrdinalIgnoreCase);
    }

    // The catalogue may not claim to check a rule that nothing can produce. One document cannot
    // break every rule at once, since several of them only have a subject once another one holds,
    // so the proof is the union over a few of them.
    [Fact]
    public void Every_checkable_rule_can_be_emitted_by_the_checker()
    {
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (file, body, origin) in Offenders())
        {
            var model = AmlModel.Load(_ws.Write(file, Document(body, origin)));
            foreach (var finding in GuidelineCheck.Run(model).Findings)
                emitted.Add(finding.Rule);
        }

        var expected = GuidelineRules.Checkable.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(expected.OrderBy(x => x, StringComparer.Ordinal),
            emitted.OrderBy(x => x, StringComparer.Ordinal));
    }

    private static IEnumerable<(string File, string Body, string Origin)> Offenders()
    {
        // One library, badly named file, no version, no description, a class that carries its
        // type, attributes with no type behind them, and three kinds of broken reference.
        yield return ("mylib.aml", """
          <ExternalReference Alias="a" Path="../libs/One.aml" />
          <ExternalReference Alias="b" Path="C:/libs/Two.aml" />
          <ExternalReference Alias="a" Path="_AMLExternalLibraries/Three.aml" />
          <RoleClassLib Name="mylib">
            <RoleClass Name="roboter_SUC" ID="r-1">
              <Attribute Name="SpeedValue" AttributeDataType="double" Unit="m²" />
              <Attribute Name="rate" AttributeDataType="xs:double" Unit="kg/m/s" />
              <Attribute Name="vendor" AttributeDataType="xs:string" Unit="m" />
              <RoleClass Name="Greifer" ID="r-2" />
            </RoleClass>
          </RoleClassLib>
        """, """<SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1.0.0" OriginVendor="tests" LastWritingDateTime="2026-11-12T00:00:00Z" />""");

        // Two libraries: a domain with an empty sub-domain, a type that does not match the
        // library, a version that is not semantic, and a file name whose components are not
        // PascalCased.
        yield return ("hspf_MasterClass_Libraries_AMLEd2_1.0.0.aml", """
          <RoleClassLib Name="HSPF_Robot..Welding_RoleClassLib"><Description>d</Description><Version>1.0</Version></RoleClassLib>
          <RoleClassLib Name="HSPF_MasterClass_SystemUnitClassLib"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
        """, Origin);

        // Two libraries whose file name does not say so.
        yield return ("HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml", """
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib"><Description>d</Description><Version>1.0.0</Version></RoleClassLib>
          <InterfaceClassLib Name="HSPF_MasterClass_InterfaceClassLib"><Description>d</Description><Version>1.0.0</Version></InterfaceClassLib>
        """, Origin);

        // An attribute type with nothing behind it.
        yield return ("HSPF_MasterClass_AttributeTypeLib_AMLEd2_1.0.0.aml", """
          <AttributeTypeLib Name="HSPF_MasterClass_AttributeTypeLib">
            <Description>d</Description>
            <Version>1.0.0</Version>
            <AttributeType Name="speedValue" ID="at-1" />
          </AttributeTypeLib>
        """, Origin);
    }

    // ------------------------------------------------------------------ the note after a write

    [Fact]
    public void An_edit_that_leaves_a_mandatory_finding_says_so_and_still_writes()
    {
        var path = ThreeUntyped();

        var result = AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("addLibraryClass", Library: "HSPF_MasterClass_RoleClassLib",
                Name: "Pruefer", Kind: "RoleClass")]);

        Answer.Ok(result);
        Assert.Contains("Pruefer", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("check_guidelines", Answer.Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public void An_edit_of_a_project_says_nothing_about_guidelines()
    {
        var path = _ws.Write("plant.aml", Document("""
          <InstanceHierarchy Name="Plant" ID="ih-1">
            <InternalElement Name="Station1" ID="e-1" />
          </InstanceHierarchy>
        """));

        var result = AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("renameElement", Target: "e-1", Name: "Pruefer")]);

        Answer.Ok(result);
        Assert.DoesNotContain("check_guidelines", Answer.Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public void A_guideline_finding_does_not_refuse_an_edit()
    {
        var path = ThreeUntyped();
        var before = File.ReadAllText(path);

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("addLibraryClass", Library: "HSPF_MasterClass_RoleClassLib",
                Name: "Pruefer", Kind: "RoleClass")]));

        Assert.NotEqual(before, File.ReadAllText(path));
    }
}
