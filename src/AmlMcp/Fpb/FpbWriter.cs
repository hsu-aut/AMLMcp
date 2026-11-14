using ModelContextProtocol;

namespace AmlMcp;

/// <summary>
/// Writes a process description: settles which library it is written against, translates it
/// and hands the result to the writer that every document goes through, with its fences,
/// schema check, reference check and atomic write. What it adds is the library: the one place
/// where a path from the caller meets the read fence, so a library the server may not read is
/// refused by name and never replaced by another copy.
/// </summary>
public static class FpbWriter
{
    public static string PackFile => Path.Combine(AppContext.BaseDirectory, "packs", "vdi3682", "pack.json");

    public static WriteOutcome Write(DocumentStore store, string path, FpbProcessSpec process, bool preview, bool overwrite)
    {
        var faults = FpbSpec.Faults(process);
        if (faults.Count > 0)
            throw new McpException("This process description cannot be written:" + Environment.NewLine +
                                   string.Join(Environment.NewLine, faults.Select(f => "  " + f)));

        if (!File.Exists(PackFile))
            throw new McpException($"The vocabulary file '{PackFile}' is missing from this installation of the server.");
        var pack = FpbPack.Load(PackFile);
        var library = LibraryFile(store.Options, pack, process.Library);

        var target = Path.GetFullPath(path);
        var relative = Path.GetRelativePath(Path.GetDirectoryName(target)!, library).Replace('\\', '/');
        return DocumentWriter.Write(store, path, FpbTranslator.Translate(process, pack, relative), preview, overwrite);
    }

    /// <summary>The line the answer starts with: what was described, in numbers.</summary>
    public static string Summary(FpbProcessSpec process)
    {
        static string Count(int n, string noun) => $"{n} {noun}{(n == 1 ? "" : "s")}";
        return $"FPB process '{process.Name}': {Count(process.Operators.Count, "operator")}, " +
               $"{Count(process.States.Count, "state")}, {Count(process.Resources?.Count ?? 0, "resource")}.";
    }

    private static string LibraryFile(ServerOptions options, FpbPack pack, string given)
    {
        var full = Path.GetFullPath(given);
        if (Directory.Exists(full)) full = Path.Combine(full, pack.LibraryFileName);

        Readable(options, full, "The library");
        var directory = Path.GetDirectoryName(full)!;
        // The library names its own dependencies by relative path; the document refers to the same files.
        foreach (var (_, file) in pack.Dependencies) Readable(options, Path.Combine(directory, file), "The library's dependency");

        var missing = pack.Verify(AmlModel.Load(full, options));
        if (missing.Count > 0)
            throw new McpException($"The library '{full}' lacks what the vocabulary of VDI 3682 names:" + Environment.NewLine +
                                   string.Join(Environment.NewLine, missing.Select(m => "  " + m)));
        return full;
    }

    private static void Readable(ServerOptions options, string file, string what)
    {
        if (!options.Allows(file))
            throw new McpException($"{what} '{file}' is outside the directories this server may read ({options.RootsDescription}). " +
                                   "Copy the library into one of them or ask the user to add its directory with --root.");
        if (!File.Exists(file))
            throw new McpException($"{what} '{file}' does not exist. Name the FPD library file, or the directory that holds it.");
    }
}
