using System.Xml.Linq;
using ModelContextProtocol;

namespace AmlMcp;

/// <summary>
/// One call that changes an existing document. The order of the steps is the feature: the fence
/// before anything is read, the target checks before anything is parsed, the gate before anything
/// is changed, the schema and the reference check before anything is written, and the atomic move
/// last. A refusal at any of them leaves the file exactly as it was.
/// </summary>
public static class DocumentEditor
{
    public sealed record EditOutcome(
        AmlModel Model,
        CheckInfo Check,
        DiffInfo Diff,
        IReadOnlyList<string> Applied,
        string? WrittenTo,
        string? Note);

    public static EditOutcome Edit(DocumentStore store, string path, IReadOnlyList<EditOperation> operations,
        bool preview)
    {
        var options = store.Options;
        var target = Path.GetFullPath(path);

        if (!preview)
        {
            if (options.WriteRoots.Count == 0)
                throw new McpException(
                    "This server may not write. It was started without --write <dir>; ask the user to add one, " +
                    "or call again with preview to see what would change.");

            if (!options.AllowsWrite(target))
                throw new McpException(
                    $"'{target}' is outside the directories this server may write ({options.WriteRootsDescription}).");

            if (store.FollowedDocument() is { } open && string.Equals(open, target, StringComparison.OrdinalIgnoreCase))
                throw new McpException(
                    $"'{target}' is the document the editor has open. The editor would not know about the change " +
                    "and would write its own copy over it, so it is not touched. Ask the user to close it first.");
        }

        if (Directory.Exists(target))
            throw new McpException($"'{target}' is a directory. Name the file to edit.");

        if (target.EndsWith(".amlx", StringComparison.OrdinalIgnoreCase))
            throw new McpException(
                $"'{target}' is an AMLX container. Editing works on a single .aml document; unpack it first.");

        if (!target.EndsWith(".aml", StringComparison.OrdinalIgnoreCase))
            throw new McpException($"'{target}' is no .aml file. Editing changes a CAEX 3.0 document.");

        if (!File.Exists(target))
            throw new McpException(
                $"'{target}' does not exist. Editing changes a document that is there; write_aml_document creates one.");

        // The gate: a document that cannot be reproduced is not edited at all.
        var document = EditableDocument.Open(target);
        var before = AmlModel.FromTree(new XElement(document.Root), target, options);

        var applied = EditEngine.Apply(document.Root, target, operations, options);
        document.Root.ReplaceWith(applied.Root);

        // The schema and the reference check, but only against what this edit introduced. A
        // document that arrives with faults of its own is exactly the one an edit is asked to
        // repair; refusing it because of them would make the first use case impossible. So the
        // rule is not "the result is perfect", it is "this edit made nothing worse".
        var schemaBefore = CaexSchema.Validate(before.Root);
        var introducedSchema = CaexSchema.Validate(applied.Root).Except(schemaBefore, StringComparer.Ordinal).ToList();
        if (introducedSchema.Count > 0)
            throw new McpException(
                "This edit would break the CAEX 3.0 schema, so nothing was written:" + Environment.NewLine +
                string.Join(Environment.NewLine, introducedSchema.Select(f => "  " + f)));

        var after = AmlModel.FromTree(applied.Root, target, options);
        var checkBefore = Structured.Check(before);
        var checkAfter = Structured.Check(after);
        var introducedProblems = checkAfter.Problems
            .Where(p => !checkBefore.Problems.Any(q => q.Kind == p.Kind && q.Message == p.Message))
            .ToList();
        if (introducedProblems.Count > 0)
            throw new McpException(
                "This edit would leave the document with references that do not resolve, so nothing was " +
                "written:" + Environment.NewLine +
                string.Join(Environment.NewLine, introducedProblems.Select(p => $"  {p.Kind}: {p.Message}")));

        var diff = EditDiff.Between(before, after);
        var note = Note(schemaBefore.Count, checkBefore.Problems.Count, checkAfter.Problems.Count);

        if (preview)
            return new EditOutcome(after, checkAfter, diff, applied.Lines, null, note);

        var bytes = document.Serialize();
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".aml-mcp-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, bytes);
            // Proving the bytes, not only the tree: what lands is what was read back.
            DocumentWriter.Refuse(Structured.Check(AmlModel.Load(temporary, options)));
            DocumentWriter.MoveIntoPlace(temporary, target);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        // The document just changed becomes the open one, so the read tools answer about it.
        try
        {
            var reopened = store.Open(target);
            return new EditOutcome(reopened, Structured.Check(reopened), diff, applied.Lines, target, note);
        }
        catch (McpException)
        {
            return new EditOutcome(after, checkAfter, diff, applied.Lines, target, note);
        }
    }

    /// <summary>
    /// What the document brought along and keeps. Said out loud, because an answer that is silent
    /// about three faults it did not cause reads as if the document were sound.
    /// </summary>
    private static string? Note(int schemaFaults, int problemsBefore, int problemsAfter)
    {
        var parts = new List<string>();
        if (schemaFaults > 0)
            parts.Add($"{schemaFaults} schema fault(s) were in this document before the edit and are still there");
        if (problemsBefore > 0)
            parts.Add(problemsAfter < problemsBefore
                ? $"of {problemsBefore} reference problem(s) that were there before, {problemsBefore - problemsAfter} " +
                  "are gone and " + problemsAfter + " remain"
                : $"{problemsBefore} reference problem(s) were there before the edit and are still there");
        return parts.Count == 0 ? null : "Note: " + string.Join("; ", parts) + ".";
    }
}
