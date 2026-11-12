using System.IO;
using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// One fact per finding of the review of 2026-11-12. Each of them was green in the suite and
/// wrong in a real document, which is what a fresh pair of eyes is for.
/// </summary>
public sealed class EditFindingsTests : IDisposable
{
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private const string Header = """
        <?xml version="1.0" encoding="utf-8"?>
        <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="plant.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          <SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1" OriginVendor="tests" LastWritingDateTime="2026-11-12T00:00:00Z" />
        """;

    private static string Document(string body) => Header + "\n" + body + "\n</CAEXFile>";

    private DocumentStore Store(string? write = null, string? root = null) =>
        new(ServerOptions.Parse(["--root", root ?? _ws.Dir, "--write", write ?? _ws.Dir]));

    // C1: a document that arrives with a problem of its own is the one an edit is asked to repair.
    [Fact]
    public void An_edit_to_a_document_that_already_had_a_reference_problem_is_written()
    {
        var path = _ws.Write("c1.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1" RefBaseSystemUnitPath="Gone/Station" />
                <InternalElement Name="Station2" ID="e-2" />
              </InstanceHierarchy>
            """));

        var result = AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("renameElement", Target: "e-2", Name: "Pruefen")]);

        Answer.Ok(result);
        Assert.Contains("Pruefen", File.ReadAllText(path), StringComparison.Ordinal);
        Assert.Contains("before the edit", Answer.Text(result), StringComparison.Ordinal);
    }

    // C2: two elements may carry the same ID. Hitting the first of them silently is worse than refusing.
    [Fact]
    public void A_target_whose_ID_two_elements_carry_is_refused_and_names_both()
    {
        var path = _ws.Write("c2.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1" />
                <InternalElement Name="Station2" ID="e-1" />
              </InstanceHierarchy>
            """));
        var before = File.ReadAllText(path);

        var message = Answer.Error(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("removeElement", Target: "e-1")]));

        Assert.Contains("Station1", message, StringComparison.Ordinal);
        Assert.Contains("Station2", message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(path));
    }

    // C3: reading is fenced with --root, and an edit reads before it writes.
    [Fact]
    public void A_document_outside_the_read_fence_is_refused_even_for_a_preview()
    {
        using var elsewhere = new Workspace();
        var outside = elsewhere.Write("secret.aml", Document("""
              <InstanceHierarchy Name="Secret" ID="ih-1" />
            """));
        var store = new DocumentStore(ServerOptions.Parse(["--root", _ws.Dir]));

        var message = Answer.Error(AmlTools.EditAmlDocument(store, outside,
            [new EditOperation("renameElement", Target: "ih-1", Name: "Other")], preview: true));

        Assert.Contains("read", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Secret", message, StringComparison.Ordinal);
    }

    // I1: the schema puts SupportedRoleClass before InternalLink, and real documents carry one.
    [Fact]
    public void A_link_can_be_added_to_an_element_that_carries_a_supported_role()
    {
        var path = _ws.Write("i1.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1">
                  <ExternalInterface Name="Out" ID="i-1" />
                  <ExternalInterface Name="In" ID="i-2" />
                  <SupportedRoleClass RefRoleClassPath="DemoRoles/Station" />
                </InternalElement>
              </InstanceHierarchy>
            """));

        var result = AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("addLink", From: "Station1/Out", To: "Station1/In")]);

        Answer.Ok(result);
        Assert.Contains("InternalLink", File.ReadAllText(path), StringComparison.Ordinal);
    }

    // I2: an element with a SourceObjectInformation of its own must stay editable.
    [Fact]
    public void An_element_that_carries_source_information_can_still_be_changed()
    {
        var path = _ws.Write("i2.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1">
                  <SourceObjectInformation OriginID="x" SourceObjID="y" />
                </InternalElement>
              </InstanceHierarchy>
            """));

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setAttribute", Target: "e-1", Name: "Capacity", Value: "7")]));
    }

    // I3: inserting before a sibling must not leave a line of spaces behind, and must not glue
    // the new node to the one it went in front of.
    [Fact]
    public void An_insertion_before_a_sibling_keeps_the_file_readable()
    {
        var path = _ws.Write("i3.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1">
                  <ExternalInterface Name="Out" ID="i-1" />
                </InternalElement>
              </InstanceHierarchy>
            """));

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setAttribute", Target: "e-1", Name: "Capacity", Value: "7")]));

        var lines = File.ReadAllLines(path);
        Assert.DoesNotContain(lines, line => line.Length > 0 && line.Trim().Length == 0);
        Assert.DoesNotContain("><ExternalInterface", File.ReadAllText(path), StringComparison.Ordinal);
    }

    // I4: the check writes the number of uses into its message, so repairing one of two looked
    // like a new problem.
    [Fact]
    public void Repairing_one_of_two_identical_problems_is_written()
    {
        var path = _ws.Write("i4.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1" RefBaseSystemUnitPath="Gone/Station" />
                <InternalElement Name="Station2" ID="e-2" RefBaseSystemUnitPath="Gone/Station" />
              </InstanceHierarchy>
            """));

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("removeElement", Target: "e-2")]));

        Assert.DoesNotContain("Station2", File.ReadAllText(path), StringComparison.Ordinal);
    }

    // I5: comparing sets of messages lets a second, identical fault through. Counting does not.
    [Fact]
    public void A_second_fault_with_the_same_message_counts_as_introduced()
    {
        Assert.Equal(["x"], DocumentEditor.Introduced(["x"], ["x", "x"]));
        Assert.Equal([], DocumentEditor.Introduced(["x", "x"], ["x"]));
        Assert.Equal(["y"], DocumentEditor.Introduced(["x"], ["x", "y"]));
        Assert.Equal([], DocumentEditor.Introduced(["x"], ["x"]));
    }

    // I6: five of the twelve operations changed nothing as far as the diff was concerned.
    [Theory]
    [InlineData("setClass")]
    [InlineData("setRole")]
    [InlineData("addInterface")]
    public void Every_operation_shows_up_in_the_diff(string op)
    {
        var path = _ws.Write($"i6-{op}.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1" />
              </InstanceHierarchy>
              <RoleClassLib Name="DemoRoles">
                <RoleClass Name="Station" ID="r-1" />
              </RoleClassLib>
            """));

        var operation = op switch
        {
            "setClass" => new EditOperation(op, Target: "e-1", Class: "DemoRoles/Station"),
            "setRole" => new EditOperation(op, Target: "e-1", Role: "DemoRoles/Station"),
            _ => new EditOperation(op, Target: "e-1", Name: "Out"),
        };

        var result = AmlTools.EditAmlDocument(Store(), path, [operation], preview: true);

        Answer.Ok(result);
        Assert.True(Answer.Data(result).GetProperty("diff").GetProperty("touched").GetInt32() > 0,
            Answer.Text(result));
        Assert.DoesNotContain("would not change", Answer.Text(result), StringComparison.Ordinal);
    }

    // I7: removing a link whose partner is gone is the first repair the design names.
    [Fact]
    public void A_link_whose_partner_is_gone_can_be_removed()
    {
        var path = _ws.Write("i7.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1">
                  <ExternalInterface Name="Out" ID="i-1" />
                  <InternalLink Name="Flow" ID="l-1" RefPartnerSideA="i-1" RefPartnerSideB="i-gone" />
                </InternalElement>
              </InstanceHierarchy>
            """));

        Answer.Ok(AmlTools.EditAmlDocument(Store(), path, [new EditOperation("removeLink", Target: "l-1")]));

        Assert.DoesNotContain("InternalLink", File.ReadAllText(path), StringComparison.Ordinal);
    }

    // I8: a name a sibling already has makes the path ambiguous for everything afterwards.
    [Fact]
    public void An_element_with_a_name_a_sibling_already_has_is_refused()
    {
        var path = _ws.Write("i8.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1">
                <InternalElement Name="Station1" ID="e-1" />
              </InstanceHierarchy>
            """));
        var before = File.ReadAllText(path);

        var message = Answer.Error(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("addElement", Parent: "Plant", Name: "Station1")]));

        Assert.Contains("Station1", message, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllText(path));
    }

    // M1, raised to Important: on Windows the file an assistant wants to edit is often held by
    // something else. That is a refusal, not a crash.
    [Fact]
    public void A_file_another_process_holds_is_refused_as_an_answer()
    {
        var path = _ws.Write("m1.aml", Document("""
              <InstanceHierarchy Name="Plant" ID="ih-1" />
            """));
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var message = Answer.Error(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("renameElement", Target: "ih-1", Name: "Other")]));

        Assert.Contains(path, message, StringComparison.Ordinal);
    }
}
