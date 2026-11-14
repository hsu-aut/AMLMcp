using System.Text.Json;
using System.Xml.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The server half of the rule oracle. Every document of <see cref="FpbFaultyDocuments"/> is committed
/// in test/fpb-oracle/faulty; the Node half runs FPB.js's importer and model checker on each and writes
/// what FPB.js reports into faulty/manifest.json. Here check_fpb must report exactly that, rule for
/// rule and as often. Where they differ the fix goes into the checker, never into the manifest.
///
/// Generating, in this order: FPB_WRITE_GOLDEN=1 dotnet test (writes a faulty document that is
/// missing), then FPB_WRITE_MANIFEST=1 npx vitest run in test/fpb-oracle (writes the manifest), then
/// both suites without the variables. Read what was written before committing it.
///
/// A document whose fault FPB.js cannot see is not in the manifest but in known-differences.json,
/// written by hand: what FPB.js reports, what check_fpb must report, and why they differ.
/// </summary>
public sealed class FpbOracleManifestTests
{
    private static FpbPack Pack => FpbPack.Default();

    private static string ManifestPath => Path.Combine(FpbFaultyDocuments.FaultyDir, "manifest.json");

    private static string KnownPath => Path.Combine(FpbFaultyDocuments.FaultyDir, "known-differences.json");

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed record Entry(string File, string Mutation, string[] Rules);

    private sealed record KnownDifference(string File, string Mutation, string[] Fpbjs, string[] CheckFpb, string Reason);

    private static IReadOnlyList<Entry> Manifest()
    {
        Assert.True(File.Exists(ManifestPath),
            $"{ManifestPath} is missing. Run the Node half once with FPB_WRITE_MANIFEST=1, read the file, commit it.");
        return JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(ManifestPath), Web)!;
    }

    private static IReadOnlyList<KnownDifference> Known()
    {
        Assert.True(File.Exists(KnownPath), $"{KnownPath} is missing.");
        return JsonSerializer.Deserialize<List<KnownDifference>>(File.ReadAllText(KnownPath), Web)!;
    }

    public static IEnumerable<object[]> Documents() => FpbFaultyDocuments.All.Select(d => new object[] { d.File });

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

    private static string List(IEnumerable<string> rules) => "[" + string.Join(", ", rules) + "]";

    [Fact]
    public void The_faulty_documents_have_distinct_names()
    {
        var files = FpbFaultyDocuments.All.Select(d => d.File).ToList();
        Assert.Equal(files.Count, files.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void The_committed_document_is_the_one_the_mutation_writes(string file)
    {
        var document = FpbFaultyDocuments.All.Single(d => d.File == file);
        var target = Path.Combine(FpbFaultyDocuments.FaultyDir, file);
        if (!File.Exists(target) && Environment.GetEnvironmentVariable("FPB_WRITE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(FpbFaultyDocuments.FaultyDir);
            FpbFaultyDocuments.Save(document.Build(), target);
        }

        Assert.True(File.Exists(target), $"{target} is missing. Run once with FPB_WRITE_GOLDEN=1, read the file, commit it.");
        Assert.Equal(Normalized(XElement.Load(target)), Normalized(document.Build()));
    }

    [Fact]
    public void Every_faulty_document_is_in_the_manifest_or_a_known_difference_with_its_mutation()
    {
        var manifest = Manifest();
        var known = Known();
        Assert.Empty(manifest.Select(e => e.File).Intersect(known.Select(k => k.File), StringComparer.Ordinal));
        Assert.Equal(FpbFaultyDocuments.All.Select(d => d.File).Order(StringComparer.Ordinal),
            manifest.Select(e => e.File).Concat(known.Select(k => k.File)).Order(StringComparer.Ordinal));
        foreach (var document in FpbFaultyDocuments.All)
            Assert.Equal(document.Mutation,
                manifest.SingleOrDefault(e => e.File == document.File)?.Mutation ?? known.Single(k => k.File == document.File).Mutation);
        Assert.All(known, k => Assert.False(string.IsNullOrWhiteSpace(k.Reason), k.File));
    }

    private static List<string> CheckFpb(string file) =>
        FpbCheck.Run(AmlModel.Load(Path.Combine(FpbFaultyDocuments.FaultyDir, file)), Pack)
            .Findings.Select(f => f.Rule).Order(StringComparer.Ordinal).ToList();

    [Theory]
    [MemberData(nameof(Documents))]
    public void Check_fpb_reports_what_FPB_js_reports(string file)
    {
        if (Known().SingleOrDefault(k => k.File == file) is { } difference)
        {
            // FPB.js cannot see this fault; check_fpb is held to what the file says by hand.
            var expected = difference.CheckFpb.Order(StringComparer.Ordinal).ToList();
            var found = CheckFpb(file);
            Assert.True(expected.SequenceEqual(found),
                $"{file} ({difference.Mutation}): check_fpb must report {List(expected)} (FPB.js reports {List(difference.Fpbjs)}: " +
                $"{difference.Reason}), check_fpb reports {List(found)}.");
            return;
        }

        var entry = Manifest().SingleOrDefault(e => e.File == file);
        Assert.True(entry is not null, $"{file} is not in manifest.json. Run the Node half once with FPB_WRITE_MANIFEST=1.");
        var reported = entry.Rules.Order(StringComparer.Ordinal).ToList();
        var checkFpb = CheckFpb(file);
        Assert.True(reported.SequenceEqual(checkFpb),
            $"{file} ({entry.Mutation}): FPB.js reports {List(reported)}, check_fpb reports {List(checkFpb)}.");
    }

    [Fact]
    public void The_faulty_documents_reach_every_checked_rule_A2_only_through_the_known_differences()
    {
        // FPB.js's AML importer keeps only the first system limit and empties a process without one,
        // so no imported document lets its checker report A2: that rule is reached through the
        // hand-written known differences, and only that rule.
        Assert.True(Known().Any(k => k.CheckFpb.Contains("A2") && !k.Fpbjs.Contains("A2")),
            "No known difference holds check_fpb to an A2 that FPB.js cannot report.");

        var reached = Manifest().SelectMany(e => e.Rules).Append("A2").ToHashSet(StringComparer.Ordinal);
        var missing = FpbRules.Checkable.Select(r => r.Id).Where(id => !reached.Contains(id)).ToList();
        Assert.True(missing.Count == 0,
            $"No faulty document makes FPB.js report {List(missing)}, and the known differences (A2 only, which FPB.js's importer cannot show) do not either.");
        Assert.Equal(24, FpbRules.Checkable.Count());
        Assert.Contains("E5", reached);
    }
}
