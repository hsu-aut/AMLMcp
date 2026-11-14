using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The server half of the acceptance test. For every description in test/fpb-oracle/cases the
/// document the server writes today is compared with the committed one; the Node half imports
/// the committed documents through FPB.js and compares what it reads with a hand-written
/// expectation. Together they say: this server writes what FPB.js reads as the described plan.
/// A golden file that is missing is written when FPB_WRITE_GOLDEN=1 is set, and read before it is committed.
/// </summary>
public sealed class FpbGoldenTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "test", "fpb-oracle"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("The repository root was not found above the test output.");
        }
    }

    private static string CasesDir => Path.Combine(RepoRoot, "test", "fpb-oracle", "cases");

    public static IEnumerable<object[]> Cases() =>
        Directory.GetFiles(CasesDir, "*.json").Where(f => !f.EndsWith(".expected.json"))
            .Select(f => new object[] { Path.GetFileNameWithoutExtension(f) }).OrderBy(c => (string)c[0], StringComparer.Ordinal);

    /// <summary>The document without what changes from one run to the next: the time and the version of the server.</summary>
    private static string Normalized(XElement document)
    {
        var copy = new XElement(document);
        foreach (var information in copy.Descendants(AmlModel.C + "SourceDocumentInformation"))
        {
            information.Attribute("LastWritingDateTime")?.Remove();
            information.Attribute("OriginVersion")?.Remove();
        }
        return copy.ToString();
    }

    [Fact]
    public void The_cases_are_all_there()
    {
        var names = Cases().Select(c => (string)c[0]).ToList();
        foreach (var expected in new[] { "one-operator", "chain", "alternative", "parallel", "resource", "boundary-states" })
            Assert.Contains(expected, names);
        Assert.All(names, n => Assert.True(File.Exists(Path.Combine(CasesDir, n + ".expected.json")), n));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_server_writes_the_committed_document(string name)
    {
        var spec = JsonSerializer.Deserialize<FpbProcessSpec>(File.ReadAllText(Path.Combine(CasesDir, name + ".json")),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        // The library is named relative to the cases, so the committed documents hold a relative reference.
        spec = spec with { Library = Path.GetFullPath(Path.Combine(CasesDir, spec.Library)) };
        var target = Path.Combine(CasesDir, name + ".aml");
        var store = new DocumentStore(ServerOptions.Parse(new[] { "--root", RepoRoot, "--write", CasesDir }, _ => null));

        if (!File.Exists(target) && Environment.GetEnvironmentVariable("FPB_WRITE_GOLDEN") == "1")
            FpbWriter.Write(store, target, spec, preview: false, overwrite: false);

        Assert.True(File.Exists(target), $"{target} is missing. Run once with FPB_WRITE_GOLDEN=1, read the file, commit it.");
        var written = FpbWriter.Write(store, target, spec, preview: true, overwrite: false);

        Assert.Empty(written.Check.Problems);
        Assert.Equal(Normalized(XElement.Load(target)), Normalized(written.Model.Root));
    }
}
