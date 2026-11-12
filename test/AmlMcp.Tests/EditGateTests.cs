using System.IO;
using System.Text;
using ModelContextProtocol;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// Editing promises that everything it did not touch stays as it was, and the gate is how that
/// promise is kept rather than hoped for: a document the server cannot reproduce byte for byte is
/// not edited at all. What a document may bring along and still pass (a byte order mark, Windows
/// line endings, comments, odd indentation) is as much part of the promise as what it may not.
/// </summary>
public sealed class EditGateTests : IDisposable
{
    private readonly Workspace _ws = new();

    public void Dispose() => _ws.Dispose();

    /// <summary>The repository's own example documents, found from the test assembly upwards.</summary>
    private static string Example(string name)
    {
        var here = new DirectoryInfo(AppContext.BaseDirectory);
        while (here is not null && !File.Exists(Path.Combine(here.FullName, "AmlMcp.sln")))
            here = here.Parent;
        Assert.NotNull(here);
        var path = Path.Combine(here!.FullName, "examples", name);
        Assert.True(File.Exists(path), path);
        return path;
    }

    [Theory]
    [InlineData("plant.aml")]
    [InlineData("DemoLib.aml")]
    public void A_document_is_reproduced_byte_for_byte_before_it_is_edited(string name)
    {
        var path = Example(name);

        var reproduced = EditableDocument.Open(path).Serialize();

        Assert.Equal(File.ReadAllBytes(path), reproduced);
    }

    [Fact]
    public void Indentation_comments_and_attribute_order_survive_the_round_trip()
    {
        var path = _ws.Write("odd.aml", """
            <?xml version="1.0" encoding="utf-8"?>
            <!-- a comment the editor wrote -->
            <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="odd.aml" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:schemaLocation="http://www.dke.de/CAEX CAEX_ClassModel_V.3.0.xsd">
                    <InstanceHierarchy Name="Plant" ID="ih-1">
              <InternalElement Name="Station1" ID="e-1" />
                    </InstanceHierarchy>
            </CAEXFile>
            """);

        var reproduced = EditableDocument.Open(path).Serialize();

        Assert.Equal(File.ReadAllBytes(path), reproduced);
    }

    [Fact]
    public void A_byte_order_mark_and_windows_line_endings_survive_the_round_trip()
    {
        var path = Path.Combine(_ws.Dir, "bom.aml");
        var text = "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
                   "<CAEXFile xmlns=\"http://www.dke.de/CAEX\" SchemaVersion=\"3.0\" FileName=\"bom.aml\">\r\n" +
                   "  <InstanceHierarchy Name=\"Plant\" ID=\"ih-1\" />\r\n" +
                   "</CAEXFile>\r\n";
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var reproduced = EditableDocument.Open(path).Serialize();

        Assert.Equal(File.ReadAllBytes(path), reproduced);
    }

    [Fact]
    public void A_start_tag_spread_over_several_lines_is_refused_and_says_which_one()
    {
        var path = _ws.Write("wrapped.aml", """
            <?xml version="1.0" encoding="utf-8"?>
            <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0"
                      FileName="wrapped.aml">
              <InstanceHierarchy Name="Plant" ID="ih-1" />
            </CAEXFile>
            """);

        var refusal = Assert.Throws<McpException>(() => EditableDocument.Open(path));

        Assert.Contains("several lines", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("line 2", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_document_we_cannot_reproduce_is_refused_with_its_path()
    {
        // Single quotes around attribute values: valid XML, and nothing the writer can give back.
        var path = _ws.Write("quoted.aml", """
            <?xml version='1.0' encoding='utf-8'?>
            <CAEXFile xmlns='http://www.dke.de/CAEX' SchemaVersion='3.0' FileName='quoted.aml'>
              <InstanceHierarchy Name='Plant' ID='ih-1' />
            </CAEXFile>
            """);

        var refusal = Assert.Throws<McpException>(() => EditableDocument.Open(path));

        Assert.Contains(path, refusal.Message, StringComparison.Ordinal);
        Assert.Contains("reproduce", refusal.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_document_in_another_encoding_is_refused()
    {
        var path = _ws.Write("utf16.aml", """
            <?xml version="1.0" encoding="utf-16"?>
            <CAEXFile xmlns="http://www.dke.de/CAEX" SchemaVersion="3.0" FileName="utf16.aml" />
            """);

        var refusal = Assert.Throws<McpException>(() => EditableDocument.Open(path));

        Assert.Contains("utf-16", refusal.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_CAEX_2_15_document_is_refused_for_editing()
    {
        var refusal = Assert.Throws<McpException>(() => EditableDocument.Open(Example("legacy-caex215.aml")));

        Assert.Contains("CAEX 3.0", refusal.Message, StringComparison.Ordinal);
    }
}
