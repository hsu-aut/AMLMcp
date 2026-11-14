using System.Text.Json;

namespace AmlMcp;

/// <summary>How hard a rule of the process description standard is graded.</summary>
public enum FpbSeverity
{
    Error,
    Warning,
    Info,
}

/// <summary>One rule of the process description catalogue.</summary>
/// <param name="Id">The rule's ID as the catalogue prints it.</param>
/// <param name="Severity">Error, warning or info.</param>
/// <param name="Title">What the rule asks for, in a few words.</param>
/// <param name="NotCheckable">Why the server does not decide the rule, or null when it does.</param>
/// <param name="Decidable">True for a rule the file could answer but the server does not check yet.</param>
/// <param name="Limits">What the server leaves out inside a rule it checks only in part.</param>
public sealed record FpbRule(string Id, FpbSeverity Severity, string Title, string? NotCheckable, bool Decidable, string? Limits);

/// <summary>
/// The rule catalogue of the FPB.js model checker, read from the embedded rules.json so that the
/// wording of the standard stays data. Rules the server does not decide stay in the list with
/// their reason, so the gap between what the standard asks and what is checked stays visible.
/// </summary>
public static class FpbRules
{
    public const string Sources =
        "VDI 3682 Blatt 1 and Blatt 2, rule catalogue of the FPB.js model checker";

    public static IReadOnlyList<FpbRule> All { get; } = Load();

    private static readonly Dictionary<string, FpbRule> ByIdMap = All.ToDictionary(r => r.Id, StringComparer.Ordinal);

    /// <summary>The rules the server decides.</summary>
    public static IEnumerable<FpbRule> Checkable => All.Where(r => r.NotCheckable is null);

    /// <summary>Rules the file could answer that the server does not check; counted apart from the undecidable ones.</summary>
    public static IEnumerable<FpbRule> DecidableButUnchecked => All.Where(r => r.NotCheckable is not null && r.Decidable);

    /// <summary>The rule behind a finding. An ID nothing answers is a defect, not an empty result.</summary>
    public static FpbRule ById(string id) =>
        ByIdMap.TryGetValue(id, out var rule) ? rule : throw new KeyNotFoundException($"There is no rule '{id}'.");

    private static IReadOnlyList<FpbRule> Load()
    {
        using var stream = typeof(FpbRules).Assembly.GetManifestResourceStream("AmlMcp.Rules.vdi3682.json")
            ?? throw new InvalidOperationException("The VDI 3682 rule catalogue is missing from the server assembly.");
        using var document = JsonDocument.Parse(stream);
        return document.RootElement.EnumerateArray().Select(e =>
        {
            string? Text(string name) => e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            var severity = Text("severity") switch
            {
                "error" => FpbSeverity.Error,
                "warning" => FpbSeverity.Warning,
                "info" => FpbSeverity.Info,
                var other => throw new InvalidOperationException($"Unknown severity '{other}'."),
            };
            return new FpbRule(Text("id")!, severity, Text("title")!, Text("notCheckable"),
                e.TryGetProperty("decidable", out var d) && d.GetBoolean(), Text("limits"));
        }).ToList();
    }
}
