using System.IO;
using System.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// Repairing what the guideline check reports. Without these two operations the check could name a
/// missing Description or Version on a library that already exists, and nothing in this server
/// could put one there.
/// </summary>
public sealed class EditLibraryInfoTests : IDisposable
{
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private DocumentStore Store() => new(ServerOptions.Parse(["--root", _ws.Dir, "--write", _ws.Dir]));

    private string Library(string name = "HSPF_MasterClass_RoleClassLib_AMLEd2_1.0.0.aml") => _ws.Write(name, """
        <?xml version="1.0" encoding="utf-8"?>
        <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="lib.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          <SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1.0.0" OriginVendor="tests" OriginVendorURL="https://example.invalid" LastWritingDateTime="2026-11-12T00:00:00Z" />
          <RoleClassLib Name="HSPF_MasterClass_RoleClassLib" ID="l-1">
            <RoleClass Name="Roboter" ID="r-1" />
          </RoleClassLib>
        </CAEXFile>
        """.ReplaceLineEndings());

    [Fact]
    public void A_library_can_be_given_a_description()
    {
        var path = Library();

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setDescription", Target: "HSPF_MasterClass_RoleClassLib", Value: "Roles of the master class library")]));

        Assert.Contains("<Description>Roles of the master class library</Description>",
            File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void A_library_can_be_given_a_version()
    {
        var path = Library();

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setVersion", Target: "HSPF_MasterClass_RoleClassLib", Value: "1.0.0")]));

        Assert.Contains("<Version>1.0.0</Version>", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void A_description_and_a_version_land_in_the_order_the_schema_prescribes()
    {
        var path = Library();

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
        [
            new EditOperation("setVersion", Target: "HSPF_MasterClass_RoleClassLib", Value: "1.0.0"),
            new EditOperation("setDescription", Target: "HSPF_MasterClass_RoleClassLib", Value: "Roles"),
        ]));

        var text = File.ReadAllText(path);
        Assert.True(text.IndexOf("<Description>Roles", StringComparison.Ordinal)
                    < text.IndexOf("<Version>1.0.0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_class_can_be_given_a_version()
    {
        var path = Library();

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setVersion", Target: "HSPF_MasterClass_RoleClassLib/Roboter", Value: "2.0.0")]));

        Assert.Contains("<Version>2.0.0</Version>", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void An_existing_description_is_replaced_and_not_doubled()
    {
        var path = Library();
        var store = Store();

        Answer.Ok(AmlTools.EditAmlDocument(store, path,
            [new EditOperation("setDescription", Target: "HSPF_MasterClass_RoleClassLib", Value: "First")]));
        Answer.Ok(AmlTools.EditAmlDocument(store, path,
            [new EditOperation("setDescription", Target: "HSPF_MasterClass_RoleClassLib", Value: "Second")]));

        var text = File.ReadAllText(path);
        Assert.Contains("<Description>Second</Description>", text, StringComparison.Ordinal);
        Assert.DoesNotContain("First", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_target_is_refused_and_nothing_is_written()
    {
        var path = Library();
        var before = File.ReadAllText(path);

        var message = Answer.Error(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setVersion", Target: "HSPF_Nothing_RoleClassLib", Value: "1.0.0")]));

        Assert.Contains("HSPF_Nothing_RoleClassLib", message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(path));
    }

    // The loop the whole stage is for: the check names what is missing, and the same server puts
    // it there.
    [Fact]
    public void What_the_check_reports_can_be_repaired_in_the_same_session()
    {
        var path = Library();
        var store = Store();

        var before = GuidelineCheck.Run(AmlModel.Load(path));
        Assert.Contains(before.Findings, f => f.Rule == "A_V_01");
        Assert.Contains(before.Findings, f => f.Rule == "A_AE_ME_05");

        Answer.Ok(AmlTools.EditAmlDocument(store, path,
        [
            new EditOperation("setDescription", Target: "HSPF_MasterClass_RoleClassLib", Value: "Roles of the master class library"),
            new EditOperation("setVersion", Target: "HSPF_MasterClass_RoleClassLib", Value: "1.0.0"),
            new EditOperation("setVersion", Target: "HSPF_MasterClass_RoleClassLib/Roboter", Value: "1.0.0"),
        ]));

        var after = GuidelineCheck.Run(AmlModel.Load(path));
        Assert.Equal(0, after.Mandatory);
        Assert.Empty(after.Findings);
    }
}
