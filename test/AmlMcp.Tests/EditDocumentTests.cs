using System.IO;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The whole call: the fence, the gate, the batch, the schema, the reference check, the write. What
/// matters most is the first fact: the file afterwards differs only where the operations touched it.
/// </summary>
public sealed class EditDocumentTests : IDisposable
{
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    private const string Document = """
        <?xml version="1.0" encoding="utf-8"?>
        <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="plant.aml">
          <SuperiorStandardVersion>AutomationML 2.10</SuperiorStandardVersion>
          <SourceDocumentInformation OriginName="test" OriginID="test" OriginVersion="1" OriginVendor="tests" LastWritingDateTime="2026-11-12T00:00:00Z" />
          <InstanceHierarchy Name="Plant" ID="ih-1">
            <InternalElement Name="Station1" ID="e-1">
              <Attribute Name="Capacity"><Value>10</Value></Attribute>
              <ExternalInterface Name="Out" ID="i-1" />
              <InternalLink Name="Flow" RefPartnerSideA="i-1" RefPartnerSideB="i-2" />
            </InternalElement>
            <InternalElement Name="Station2" ID="e-2">
              <ExternalInterface Name="In" ID="i-2" />
            </InternalElement>
          </InstanceHierarchy>
        </CAEXFile>
        """;

    private string Target() => _ws.Write("plant.aml", Document);

    private DocumentStore Store(bool writable = true, string? follows = null)
    {
        var arguments = new List<string> { "--root", _ws.Dir };
        if (writable) { arguments.Add("--write"); arguments.Add(_ws.Dir); }
        if (follows is not null) { arguments.Add("--follow"); arguments.Add(follows); }
        return new DocumentStore(ServerOptions.Parse(arguments.ToArray()));
    }

    private static EditOperation Capacity(string value) =>
        new("setAttribute", Target: "Plant/Station1", Name: "Capacity", Value: value);

    [Fact]
    public void The_document_these_tests_edit_satisfies_the_schema_to_begin_with()
    {
        var faults = CaexSchema.Validate(System.Xml.Linq.XDocument.Parse(Document).Root!);

        Assert.True(faults.Count == 0, string.Join("; ", faults));
    }

    [Fact]
    public void A_batch_changes_the_file_and_nothing_else_in_it()
    {
        var path = Target();
        var before = File.ReadAllText(path);

        var result = AmlTools.EditAmlDocument(Store(), path, [Capacity("12")]);

        Answer.Ok(result);
        Assert.Equal(before.Replace("<Value>10</Value>", "<Value>12</Value>", StringComparison.Ordinal),
            File.ReadAllText(path));
    }

    [Fact]
    public void A_preview_changes_nothing_on_disk_and_still_reports_the_diff()
    {
        var path = Target();
        var before = File.ReadAllText(path);

        var result = AmlTools.EditAmlDocument(Store(), path, [Capacity("12")], preview: true);

        Assert.Equal(before, File.ReadAllText(path));
        Assert.Contains("Capacity", Answer.Text(result), StringComparison.Ordinal);
        Assert.Contains("12", Answer.Text(result), StringComparison.Ordinal);
    }

    [Fact]
    public void A_preview_works_without_a_write_directory()
    {
        var result = AmlTools.EditAmlDocument(Store(writable: false), Target(), [Capacity("12")], preview: true);

        Answer.Ok(result);
    }

    [Fact]
    public void Without_a_write_directory_a_real_edit_is_refused()
    {
        var message = Answer.Error(AmlTools.EditAmlDocument(Store(writable: false), Target(), [Capacity("12")]));

        Assert.Contains("may not write", message, StringComparison.Ordinal);
        Assert.Contains("preview", message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_target_outside_the_write_fence_is_refused()
    {
        var path = Target();
        using var elsewhere = new Workspace();
        var outside = elsewhere.Write("other.aml", Document);
        var store = new DocumentStore(ServerOptions.Parse(["--root", _ws.Dir, "--root", elsewhere.Dir, "--write", _ws.Dir]));

        var message = Answer.Error(AmlTools.EditAmlDocument(store, outside, [Capacity("12")]));

        Assert.Contains("outside the directories", message, StringComparison.Ordinal);
        Assert.Equal(Document, File.ReadAllText(outside));
        Assert.Equal(Document, File.ReadAllText(path));
    }

    [Fact]
    public void The_document_the_editor_follows_is_refused()
    {
        var path = Target();
        var pointer = _ws.Write("open-document.txt", path);

        var message = Answer.Error(AmlTools.EditAmlDocument(Store(follows: pointer), path, [Capacity("12")]));

        Assert.Contains("the editor has open", message, StringComparison.Ordinal);
        Assert.Equal(Document, File.ReadAllText(path));
    }

    [Fact]
    public void A_missing_file_a_directory_and_a_container_are_each_refused_for_their_own_reason()
    {
        var store = Store();

        Assert.Contains("does not exist",
            Answer.Error(AmlTools.EditAmlDocument(store, Path.Combine(_ws.Dir, "nothing.aml"), [Capacity("12")])),
            StringComparison.Ordinal);
        Assert.Contains("is a directory",
            Answer.Error(AmlTools.EditAmlDocument(store, _ws.Dir, [Capacity("12")])),
            StringComparison.Ordinal);
        Assert.Contains("container",
            Answer.Error(AmlTools.EditAmlDocument(store, _ws.Write("plant.amlx", Document), [Capacity("12")])),
            StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_list_of_operations_is_refused()
    {
        var path = Target();

        var message = Answer.Error(AmlTools.EditAmlDocument(Store(), path, []));

        Assert.Contains("nothing to do", message, StringComparison.Ordinal);
        Assert.Equal(Document, File.ReadAllText(path));
    }

    [Fact]
    public void The_second_operation_may_build_on_the_first()
    {
        var path = Target();

        var result = AmlTools.EditAmlDocument(Store(), path, [
            new EditOperation("addElement", Parent: "Plant", Name: "Station3"),
            new EditOperation("setAttribute", Target: "Plant/Station3", Name: "Hersteller", Value: "Festo"),
        ]);

        Answer.Ok(result);
        Assert.Contains("Festo", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void A_batch_whose_result_the_schema_rejects_writes_nothing()
    {
        var path = Target();

        // An instance hierarchy takes no Attribute; the writer would render it anyway.
        var message = Answer.Error(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setAttribute", Target: "Plant", Name: "Capacity", Value: "1")]));

        Assert.Contains("CAEX 3.0 schema", message, StringComparison.Ordinal);
        Assert.Equal(Document, File.ReadAllText(path));
    }

    [Fact]
    public void A_batch_whose_result_the_reference_check_calls_a_problem_writes_nothing()
    {
        var path = Target();

        var message = Answer.Error(AmlTools.EditAmlDocument(Store(), path,
            [new EditOperation("setClass", Target: "Plant/Station1", Class: "NoLib/NoClass")]));

        Assert.Contains("NoLib/NoClass", message, StringComparison.Ordinal);
        Assert.Equal(Document, File.ReadAllText(path));
    }

    [Fact]
    public void The_text_answer_and_the_structured_answer_agree()
    {
        var result = AmlTools.EditAmlDocument(Store(), Target(), [Capacity("12")]);

        var data = Answer.Data(result);
        Assert.Equal(1, data.GetProperty("diff").GetProperty("touched").GetInt32());
        Assert.Equal(Answer.Text(result).Contains("no problems found", StringComparison.Ordinal),
            data.GetProperty("check").GetProperty("ok").GetBoolean());
        Assert.False(data.GetProperty("preview").GetBoolean());
    }
}
