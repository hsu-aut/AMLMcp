using System.Text.Json;

namespace AmlMcp;

/// <summary>The interface classes that carry one kind of flow, out of its source and into its target.</summary>
public sealed record FpbFlowKind(string Out, string In);

/// <summary>
/// The attributes FPB.js's AML importer reads the validity limits of a characteristic by
/// (CaexToFpbJson.js parseCharacteristics and readValidityLimits): the container on an object, the
/// characteristics in it, their category with its short and long name, the descriptive element with
/// its list of limits, and in each limit its type and its two bounds. A name is matched exactly, case
/// included; the two prefixes match the start of a name.
/// </summary>
public sealed record FpbCharacteristicNames(
    string Characteristics, string CharacteristicPrefix, string Category, string ShortName, string LongName,
    string DescriptiveElement, string ValidityLimits, string ValidityLimitPrefix, string LimitType, string From, string To);

/// <summary>
/// The vocabulary of a process description standard: which class plays which part. It is read
/// from a pack file so that no class name of the standard has to appear in the engine, and a
/// new library version is a new pack, not a new server. The parts are English words of this
/// server; the classes behind them are whatever the library calls them.
/// </summary>
public sealed class FpbPack
{
    private readonly Dictionary<string, (string Class, string Role)> _parts;
    private readonly Dictionary<string, FpbFlowKind> _flows;
    private readonly Dictionary<string, string> _attributeTypes;

    private FpbPack(string libraryFile, string libraryAlias, IReadOnlyList<(string, string)> dependencies,
                    Dictionary<string, (string, string)> parts, Dictionary<string, FpbFlowKind> flows,
                    Dictionary<string, string> attributeTypes, IReadOnlyList<string> refObjAttributes,
                    FpbCharacteristicNames characteristicAttributes)
    {
        LibraryFileName = libraryFile;
        LibraryAlias = libraryAlias;
        Dependencies = dependencies;
        _parts = parts;
        _flows = flows;
        _attributeTypes = attributeTypes;
        RefObjAttributes = refObjAttributes;
        CharacteristicAttributes = characteristicAttributes;
    }

    public string LibraryFileName { get; }

    /// <summary>The alias the written document gives the library; it stands in front of every class path.</summary>
    public string LibraryAlias { get; }

    public IReadOnlyList<(string Alias, string FileName)> Dependencies { get; }

    /// <summary>
    /// The attributes that name the object an element stands for (a copy its original, a child
    /// process its operator), in the order they are read: the first with a value wins. FPB.js's
    /// importer reads refObj and the types derived from it this way.
    /// </summary>
    public IReadOnlyList<string> RefObjAttributes { get; }

    /// <summary>The attributes the validity limits of a characteristic are read by (rule E5).</summary>
    public FpbCharacteristicNames CharacteristicAttributes { get; }

    public static FpbPack Load(string packFile) => Parse(File.ReadAllText(packFile));

    /// <summary>The VDI 3682 pack that travels inside the server.</summary>
    public static FpbPack Default()
    {
        using var stream = typeof(FpbPack).Assembly.GetManifestResourceStream("AmlMcp.Pack.vdi3682.json")
            ?? throw new InvalidOperationException("The VDI 3682 pack is missing from the server assembly.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    private static FpbPack Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var library = root.GetProperty("library");

        var dependencies = root.GetProperty("dependencies").EnumerateArray()
            .Select(d => (d.GetProperty("alias").GetString()!, d.GetProperty("file").GetString()!))
            .ToList();
        var parts = root.GetProperty("parts").EnumerateObject()
            .ToDictionary(p => p.Name, p => (p.Value.GetProperty("class").GetString()!, p.Value.GetProperty("role").GetString()!),
                          StringComparer.Ordinal);
        var flows = root.GetProperty("flows").EnumerateObject()
            .ToDictionary(p => p.Name, p => new FpbFlowKind(p.Value.GetProperty("out").GetString()!, p.Value.GetProperty("in").GetString()!),
                          StringComparer.Ordinal);
        var types = root.GetProperty("attributeTypes").EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal);
        var refObj = root.TryGetProperty("refObjAttributes", out var names) && names.ValueKind == JsonValueKind.Array
            ? names.EnumerateArray().Select(n => n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "").ToList()
            : new List<string>();
        if (refObj.Count == 0 || refObj.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException(
                "The pack has no 'refObjAttributes': it has to list the attributes that name the object an element " +
                "stands for, in the order they are read, for example [\"refObj\"].");

        return new FpbPack(library.GetProperty("file").GetString()!, library.GetProperty("alias").GetString()!,
                           dependencies, parts, flows, types, refObj, CharacteristicNames(root));
    }

    private static readonly string[] CharacteristicKeys =
    [
        "characteristics", "characteristicPrefix", "category", "shortName", "longName", "descriptiveElement",
        "validityLimits", "validityLimitPrefix", "limitType", "from", "to",
    ];

    private static FpbCharacteristicNames CharacteristicNames(JsonElement root)
    {
        var names = root.TryGetProperty("characteristicAttributes", out var found) && found.ValueKind == JsonValueKind.Object
            ? found : default;
        string? Name(string key) =>
            names.ValueKind == JsonValueKind.Object && names.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

        var missing = CharacteristicKeys.Where(k => Name(k) is null).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException(
                $"The pack's 'characteristicAttributes' does not name {string.Join(", ", missing)}: it has to name, as texts, the " +
                "attributes the validity limits of a characteristic are read by, for example \"from\": \"from\".");
        var n = CharacteristicKeys.Select(k => Name(k)!).ToArray();
        return new FpbCharacteristicNames(n[0], n[1], n[2], n[3], n[4], n[5], n[6], n[7], n[8], n[9], n[10]);
    }

    /// <summary>The part whose class the path names, once its alias is stripped; null when the pack knows none.</summary>
    public string? PartOf(string? classPath)
    {
        if (string.IsNullOrWhiteSpace(classPath)) return null;
        var plain = AmlModel.SplitClassPath(classPath).Plain;
        foreach (var (part, (cls, _)) in _parts)
            if (string.Equals(cls, plain, StringComparison.Ordinal)) return part;
        return null;
    }

    /// <summary>
    /// The kind of flow an interface class carries and whether the interface is its out side; for a
    /// usage both sides count as out. Null when the pack knows no such interface class.
    /// </summary>
    public (string Kind, bool Out)? FlowOf(string? interfaceClassPath)
    {
        if (string.IsNullOrWhiteSpace(interfaceClassPath)) return null;
        var plain = AmlModel.SplitClassPath(interfaceClassPath).Plain;
        foreach (var (kind, flow) in _flows)
        {
            if (string.Equals(flow.Out, plain, StringComparison.Ordinal)) return (kind, true);
            if (string.Equals(flow.In, plain, StringComparison.Ordinal)) return (kind, false);
        }
        return null;
    }

    public string ClassOf(string part) => Part(part).Class;

    public string RoleOf(string part) => Part(part).Role;

    public FpbFlowKind Flow(string kind) =>
        _flows.TryGetValue(kind, out var flow) ? flow
            : throw new ArgumentException($"The pack has no flow kind '{kind}'. It knows {string.Join(", ", _flows.Keys)}.");

    public string AttributeTypeOf(string name) =>
        _attributeTypes.TryGetValue(name, out var path) ? path
            : throw new ArgumentException($"The pack has no attribute type '{name}'. It knows {string.Join(", ", _attributeTypes.Keys)}.");

    /// <summary>
    /// Every path the pack names that the library does not have. Exact, never tolerant: the
    /// reader resolves a path to a class of the same plain name in another library, which is
    /// what a typo in a pack must not get away with.
    /// </summary>
    public IReadOnlyList<string> Verify(AmlModel library)
    {
        var missing = new List<string>();
        void Check(string what, string path)
        {
            if (!library.Classes.ContainsKey(path)) missing.Add($"{what}: '{path}'");
        }

        foreach (var (part, (cls, role)) in _parts)
        {
            Check($"class of {part}", cls);
            Check($"role of {part}", role);
        }
        foreach (var (kind, flow) in _flows)
        {
            Check($"flow {kind} out", flow.Out);
            Check($"flow {kind} in", flow.In);
        }
        foreach (var (name, path) in _attributeTypes) Check($"attribute type {name}", path);
        return missing;
    }

    private (string Class, string Role) Part(string part) =>
        _parts.TryGetValue(part, out var found) ? found
            : throw new ArgumentException($"The pack has no part '{part}'. It knows {string.Join(", ", _parts.Keys)}.");
}
