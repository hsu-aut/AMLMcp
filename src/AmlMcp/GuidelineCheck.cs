using System.Xml.Linq;

namespace AmlMcp;

/// <summary>
/// The rules that are about the document rather than about a name, and the orchestration that
/// decides which of them have a subject in this document at all.
///
/// Nothing here refuses anything. The schema and the reference check are the gates; these are
/// conventions, and a server that refused a legal CAEX document over a convention would be the
/// first thing anyone turns off.
/// </summary>
public static class GuidelineCheck
{
    private static XNamespace C => AmlModel.C;

    private static readonly string[] ClassKinds = ["RoleClass", "InterfaceClass", "SystemUnitClass"];

    /// <summary>The six fields A_NM_01 asks a library to identify itself with.</summary>
    private static readonly string[] OriginFields =
        ["OriginID", "OriginName", "OriginVersion", "LastWritingDateTime", "OriginVendor", "OriginVendorURL"];

    /// <summary>
    /// A library file holds libraries and no instances. A document that models a plant and keeps
    /// its own classes beside it is a project: the rules about how a published library is named and
    /// identified have no subject there.
    /// </summary>
    public static bool IsLibraryFile(AmlModel m) =>
        GuidelineNames.Libraries(m).Any() && !m.Root.Elements(C + "InstanceHierarchy").Any();

    /// <summary>A_NM_01: what a library says about where it comes from.</summary>
    internal static IEnumerable<Finding> Identification(AmlModel m)
    {
        // V1.4.6 asks the same six fields of a single library and of a collection of them, so a
        // file with several libraries is checked as that collection. Storing several independent
        // collections in one document is not allowed, which is why one entry is enough.
        var libraries = GuidelineNames.Libraries(m).ToList();
        if (libraries.Count == 0) yield break;

        var file = Path.GetFileName(m.FilePath);
        var origin = m.Root.Elements(C + "SourceDocumentInformation").FirstOrDefault();
        if (origin is null)
        {
            yield return new Finding("A_NM_01", file, "the document has no SourceDocumentInformation",
                "one SourceDocumentInformation carrying " + string.Join(", ", OriginFields));
            yield break;
        }

        var missing = OriginFields
            .Where(f => string.IsNullOrWhiteSpace((string?)origin.Attribute(f)))
            .ToList();
        if (missing.Count > 0)
            yield return new Finding("A_NM_01", file,
                "SourceDocumentInformation does not fill " + string.Join(", ", missing),
                "all of " + string.Join(", ", OriginFields));
    }

    /// <summary>A_V_01, A_V_02 and A_V_03: that a library and its classes are versioned, and how.</summary>
    internal static IEnumerable<Finding> Versions(AmlModel m)
    {
        foreach (var library in GuidelineNames.Libraries(m))
        {
            var name = AmlModel.NameOf(library);
            foreach (var finding in Version(library, "A_V_01", name, "the library")) yield return finding;

            foreach (var cls in library.Descendants().Where(e => ClassKinds.Contains(e.Name.LocalName)))
                foreach (var finding in Version(cls, "A_V_02", AmlModel.DisplayPathOf(cls), "the class"))
                    yield return finding;

            // An attribute type is versioned under A_AE_ME_05 rather than A_V_02, but a version it
            // does carry has to read like one.
            foreach (var type in library.Descendants().Where(e => e.Name.LocalName == "AttributeType"))
            {
                var version = type.Elements(C + "Version").FirstOrDefault()?.Value;
                if (!string.IsNullOrWhiteSpace(version) && !GuidelineNames.IsSemanticVersion(version.Trim()))
                    yield return new Finding("A_V_03", GuidelineNames.Where(type),
                        $"the version reads '{version.Trim()}'",
                        "major.minor.patch, with an optional pre-release tag such as 1.0.0-alpha0.1");
            }
        }
    }

    /// <summary>
    /// One object's version: that it is there (A_V_01 or A_V_02) and that it reads as a version
    /// (A_V_03). OriginVersion is not checked here; it is the release of a collection, and
    /// A_NKD_02 compares it against the file name.
    /// </summary>
    private static IEnumerable<Finding> Version(XElement element, string presenceRule, string where, string what)
    {
        var version = element.Elements(C + "Version").FirstOrDefault()?.Value;
        if (string.IsNullOrWhiteSpace(version))
        {
            yield return new Finding(presenceRule, where, $"{what} carries no Version",
                "a Version element, for instance 1.0.0");
            yield break;
        }

        if (!GuidelineNames.IsSemanticVersion(version.Trim()))
            yield return new Finding("A_V_03", where, $"the version reads '{version.Trim()}'",
                "major.minor.patch, with an optional pre-release tag such as 1.0.0-alpha0.1");
    }

    /// <summary>
    /// The rules whose subject is a library someone publishes. A document that models a plant and
    /// keeps a few classes of its own beside it is not that, and nagging it about the file name of
    /// a library it never claimed to be would be the noise that gets a checker switched off.
    /// </summary>
    private static readonly HashSet<string> AboutAPublishedLibrary = new(StringComparer.Ordinal)
    {
        "A_NM_01", "A_NKL_01", "A_NKL_04", "A_NKL_05", "A_NKD_01", "A_NKD_02", "A_NKD_03",
        "A_V_01", "A_AE_ME_05",
    };

    private const string ExternalLibraryFolder = "_AMLExternalLibraries";

    /// <summary>A_S_1, A_S_2 and A_S_3: where the libraries this document borrows from live.</summary>
    internal static IEnumerable<Finding> ExternalLibraries(AmlModel m)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Inside an AMLX container the libraries travel with the document, which the rule names as
        // the alternative to keeping copies in a folder.
        if (m.IsContainer) yield break;

        foreach (var reference in m.ExternalRefs)
        {
            var where = reference.Alias.Length > 0 ? reference.Alias : reference.Path;

            // A VersionReference names a file that need not exist, and A_S_4 asks for the server
            // path an offline copy came from. Both are absolute on purpose.
            if (IsVersionOrExtensionReference(m, reference.Alias)) continue;

            if (!seen.Add(reference.Alias))
            {
                yield return new Finding("A_S_2", where,
                    $"the alias '{reference.Alias}' is used by more than one external reference",
                    "an alias no other reference in the document carries");
                continue;
            }

            // A remote address breaks one rule, not three: it is neither in the folder nor
            // relative, and saying so twice would not tell anyone anything new.
            if (reference.Remote || IsAbsolute(reference.Path))
            {
                yield return new Finding("A_S_3", where,
                    $"the path '{reference.Path}' is not relative to the document",
                    $"a relative path, such as {ExternalLibraryFolder}/TheLibrary.aml");
                continue;
            }

            // Only the leading "./" goes; the dots that matter are the ones that climb out.
            var normalised = reference.Path.Replace('\\', '/');
            while (normalised.StartsWith("./", StringComparison.Ordinal)) normalised = normalised[2..];
            // The rule's own figure keeps the author's libraries in a folder beside
            // _AMLExternalLibraries, and nothing in a file says which of the two a library is. What
            // is left is a reference that climbs out of the document folder: that one is a copy of
            // somebody else's library, wherever it was fetched from.
            if (normalised.StartsWith("..", StringComparison.Ordinal))
                yield return new Finding("A_S_1", where,
                    $"the path '{reference.Path}' leads out of the document folder",
                    $"a copy under {ExternalLibraryFolder} beside the document, referenced from there");
        }
    }

    /// <summary>
    /// A reference that does not stand for a library to load: a VersionReference (Description
    /// VersionRef, sections 1.7.5) or an ExtensionReference (Version Extension, section 1.6.3).
    /// </summary>
    private static bool IsVersionOrExtensionReference(AmlModel m, string alias)
    {
        var element = m.Root.Elements(C + "ExternalReference")
            .FirstOrDefault(e => string.Equals((string?)e.Attribute("Alias"), alias, StringComparison.Ordinal));
        if (element is null) return false;

        var description = element.Elements(C + "Description").FirstOrDefault()?.Value.Trim();
        var version = element.Elements(C + "Version").FirstOrDefault()?.Value.Trim();
        return string.Equals(description, "VersionRef", StringComparison.OrdinalIgnoreCase)
            || version is not null
            && (version.Equals("Extension", StringComparison.OrdinalIgnoreCase)
                || version.Equals("NewVersion", StringComparison.OrdinalIgnoreCase)
                || version.Equals("OldVersion", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsAbsolute(string path) =>
        path.Length > 0 && (Path.IsPathRooted(path) || path.Contains(':'));

    /// <summary>A_AE_ME_07: every library, class and attribute type carries a unique ID.</summary>
    internal static IEnumerable<Finding> Identity(AmlModel m)
    {
        var kinds = ClassKinds.Append("AttributeType").ToArray();
        var subjects = GuidelineNames.Libraries(m)
            .Concat(m.Root.Descendants().Where(e => kinds.Contains(e.Name.LocalName)))
            .ToList();

        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var subject in subjects)
        {
            var where = AmlModel.DisplayPathOf(subject);
            var id = ((string?)subject.Attribute("ID") ?? "").Trim();

            if (id.Length == 0)
            {
                yield return new Finding("A_AE_ME_07", where,
                    $"the {subject.Name.LocalName} carries no ID",
                    "a globally unique ID, which referring by ID instead of by path depends on");
                continue;
            }

            if (seen.TryGetValue(id, out var other))
                yield return new Finding("A_AE_ME_07", where,
                    $"the ID {id} is already carried by {other}",
                    "an ID no other library, class or attribute type carries");
            else
                seen[id] = where;
        }
    }

    /// <summary>
    /// Every rule that has a subject in this document, collected and sorted. The scope decides
    /// whether the rules about a published library apply; <paramref name="library"/> overrides
    /// what the document looks like, for a library that is still being built inside a project.
    /// </summary>
    public static GuidelineInfo Run(AmlModel m, bool? library = null)
    {
        var asLibrary = library ?? IsLibraryFile(m);

        var findings = Identification(m)
            .Concat(GuidelineNames.LibraryNames(m))
            .Concat(asLibrary ? GuidelineNames.FileName(m) : [])
            .Concat(GuidelineNames.ClassNames(m))
            .Concat(GuidelineNames.AttributeNames(m))
            .Concat(Versions(m))
            .Concat(Structure(m))
            .Concat(AttributeRules(m))
            .Concat(Identity(m))
            .Concat(ExternalLibraries(m))
            .Where(f => asLibrary || !AboutAPublishedLibrary.Contains(f.Rule))
            .Select(f => new GuidelineFindingInfo(f.Rule,
                GuidelineRules.ById(f.Rule).Priority == RulePriority.Mandatory ? "mandatory" : "recommendation",
                GuidelineRules.ById(f.Rule).Requirement, f.Where, f.Problem, f.Expected,
                GuidelineRules.ById(f.Rule).Limits))
            .OrderBy(f => f.Priority, StringComparer.Ordinal)
            .ThenBy(f => f.Rule, StringComparer.Ordinal)
            .ThenBy(f => f.Where, StringComparer.Ordinal)
            .ToList();

        var checkedRules = GuidelineRules.Checkable
            .Count(r => asLibrary || !AboutAPublishedLibrary.Contains(r.Id));

        return new GuidelineInfo(
            Path.GetFileName(m.FilePath),
            asLibrary ? "library" : "project",
            findings.Count == 0,
            checkedRules,
            GuidelineRules.All.Count - checkedRules,
            GuidelineRules.DecidableButUnchecked.Count,
            findings.Count(f => f.Priority == "mandatory"),
            findings.Count(f => f.Priority == "recommendation"),
            findings,
            GuidelineRules.Sources);
    }

    /// <summary>The 44 built-in datatypes of XML Schema Part 2, which A_NKA_02 points at.</summary>
    private static readonly HashSet<string> BuiltInDataTypes = new(StringComparer.Ordinal)
    {
        "string", "boolean", "decimal", "float", "double", "duration", "dateTime", "time", "date",
        "gYearMonth", "gYear", "gMonthDay", "gDay", "gMonth", "hexBinary", "base64Binary", "anyURI",
        "QName", "NOTATION", "normalizedString", "token", "language", "NMTOKEN", "NMTOKENS", "Name",
        "NCName", "ID", "IDREF", "IDREFS", "ENTITY", "ENTITIES", "integer", "nonPositiveInteger",
        "negativeInteger", "long", "int", "short", "byte", "nonNegativeInteger", "unsignedLong",
        "unsignedInt", "unsignedShort", "unsignedByte", "positiveInteger",
    };

    /// <summary>The ones A_AE_ME_04 calls numeric, which are the ones that want a unit.</summary>
    private static readonly HashSet<string> NumericDataTypes = new(StringComparer.Ordinal)
    {
        "decimal", "float", "double", "integer", "nonPositiveInteger", "negativeInteger", "long",
        "int", "short", "byte", "nonNegativeInteger", "unsignedLong", "unsignedInt", "unsignedShort",
        "unsignedByte", "positiveInteger",
    };

    /// <summary>
    /// A data type names a built-in of XML Schema and carries a prefix. Which prefix is bound to
    /// the XSD namespace is the document's business, so xs: and xsd: are both fine; what has to be
    /// right is the name behind it.
    /// </summary>
    public static bool IsBuiltInDataType(string value)
    {
        var colon = value.IndexOf(':');
        return colon > 0 && BuiltInDataTypes.Contains(value[(colon + 1)..]);
    }

    private static bool IsNumeric(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        var colon = value.IndexOf(':');
        return NumericDataTypes.Contains(colon > 0 ? value[(colon + 1)..] : value);
    }

    /// <summary>
    /// A_NKA_02, A_NKA_03, A_NKA_04, A_AE_ME_01 to A_AE_ME_05: what an attribute, an attribute type
    /// and a library carry besides their name.
    /// </summary>
    internal static IEnumerable<Finding> AttributeRules(AmlModel m)
    {
        foreach (var library in GuidelineNames.Libraries(m))
        {
            // A_AE_ME_05 asks for a Description and a Version. A_V_01 already states the Version,
            // and saying the same thing under two rules would double the noise without adding one
            // fact, so this one reports the Description.
            if (string.IsNullOrWhiteSpace(library.Elements(C + "Description").FirstOrDefault()?.Value))
                yield return new Finding("A_AE_ME_05", AmlModel.NameOf(library),
                    "the library carries no Description",
                    "a Description element, in English for a library meant to be published");
        }

        // These rules govern what a library publishes. An attribute of an instance carries the
        // name, type and unit its class gave it, and the person reading the plant model cannot
        // change them there.
        foreach (var attribute in m.Root.Descendants()
                     .Where(e => e.Name.LocalName is "Attribute" or "AttributeType")
                     .Where(AmlModel.IsInClassLibrary))
        {
            var where = GuidelineNames.Where(attribute);
            var isType = attribute.Name.LocalName == "AttributeType";
            var dataType = (string?)attribute.Attribute("AttributeDataType");
            var unit = (string?)attribute.Attribute("Unit");
            var structured = attribute.Elements(C + "Attribute").Any();
            // A structure member takes its type and its unit from the attribute above it, which is
            // how the association's own base library writes Cardinality with MinOccur and MaxOccur.
            var member = attribute.Ancestors().TakeWhile(a => a.Name.LocalName is "Attribute" or "AttributeType")
                .Any(a => !string.IsNullOrWhiteSpace((string?)a.Attribute("RefAttributeType")));

            if (!string.IsNullOrWhiteSpace(dataType) && !IsBuiltInDataType(dataType))
                yield return new Finding("A_NKA_02", where,
                    $"the data type reads '{dataType}'",
                    "one of the XML Schema built-in datatypes with its prefix, such as xs:double");

            if (!string.IsNullOrWhiteSpace(unit))
            {
                if (unit.Any(IsSuperscript))
                    yield return new Finding("A_NKA_03", where,
                        $"the unit '{unit}' uses a superscript character",
                        "the exponent written out, such as m^2 instead of m²");
                else if (unit.Count(c => c == '/') > 1 && !unit.Contains('('))
                    yield return new Finding("A_NKA_04", where,
                        $"the unit '{unit}' divides twice without saying in which order",
                        "parentheses around the denominator, such as kg/(m*s)");
            }

            if (isType)
            {
                if (!attribute.Elements(C + "RefSemantic").Any())
                    yield return new Finding("A_AE_ME_01", where,
                        "the attribute type refers to no dictionary or standard",
                        "a RefSemantic pointing at the definition the type comes from, where one exists");

                // The unit belongs to A_AE_ME_04, which knows when a unit is wrong rather than
                // missing; asking for one here would contradict it for every string attribute.
                var missing = new List<string>();
                if (string.IsNullOrWhiteSpace(attribute.Elements(C + "Description").FirstOrDefault()?.Value))
                    missing.Add("Description");
                if (string.IsNullOrWhiteSpace(dataType) && !structured)
                    missing.Add("AttributeDataType");
                if (missing.Count > 0)
                    yield return new Finding("A_AE_ME_03", where,
                        "the attribute type carries no " + string.Join(" and no ", missing),
                        "a Description and a data type on every attribute type");
            }

            if (member)
            {
                // Its type and unit are the business of the attribute type above it.
            }
            else if (structured || IsStringType(dataType))
            {
                if (!string.IsNullOrWhiteSpace(unit))
                    yield return new Finding("A_AE_ME_04", where,
                        $"a {(structured ? "structured" : "string")} attribute carries the unit '{unit}'",
                        "the unit left empty, since it cannot be evaluated here");
            }
            // The other half of A_AE_ME_04, a numeric attribute that carries no unit, is not
            // reported: V1.4.6 asks for the unit "soweit verfuegbar", and whether a unit exists for
            // a count such as MaxOccur is not something the file says.

            // A_AE_ME_02 says "In CAEX 3.0", and an attribute inherits its type from the one it
            // overrides in a base class or from the attribute it is a member of.
            if (!isType && !member
                && m.SchemaVersion.StartsWith('3')
                && attribute.Ancestors().FirstOrDefault(a => a.Name.LocalName is "RoleClass" or "InterfaceClass") is not null
                && string.IsNullOrWhiteSpace((string?)attribute.Attribute("RefAttributeType"))
                && !InheritedFromABaseClass(m, attribute))
                yield return new Finding("A_AE_ME_02", where,
                    "the attribute is not derived from an attribute type",
                    "RefAttributeType pointing at an attribute type in an attribute type library");
        }
    }

    /// <summary>
    /// Whether a class the attribute's owner builds on already carries an attribute of that name.
    /// A derived class that only overrides a value writes no RefAttributeType, and that is what the
    /// AutomationML Editor produces.
    /// </summary>
    private static bool InheritedFromABaseClass(AmlModel m, XElement attribute)
    {
        if (attribute.Parent is not { } owner) return false;
        var basePath = (string?)owner.Attribute("RefBaseClassPath");
        if (string.IsNullOrWhiteSpace(basePath)) return false;

        var name = AmlModel.NameOf(attribute);
        return m.ClassChain(basePath, owner)
            .Any(c => c.Element.Elements(C + "Attribute")
                .Any(a => string.Equals(AmlModel.NameOf(a), name, StringComparison.Ordinal)));
    }

    private static bool IsStringType(string? dataType) =>
        !string.IsNullOrWhiteSpace(dataType)
        && dataType[(dataType.IndexOf(':') + 1)..] is "string" or "normalizedString" or "token";

    /// <summary>The superscript characters A_NKA_03 asks a unit to spell out.</summary>
    private static bool IsSuperscript(char c) =>
        c is '²' or '³' or '¹' or (>= '⁰' and <= '₟');

    /// <summary>A_S_02: a class inside a class says which class it builds on.</summary>
    internal static IEnumerable<Finding> Structure(AmlModel m)
    {
        foreach (var cls in m.Root.Descendants().Where(e => ClassKinds.Contains(e.Name.LocalName)))
        {
            if (cls.Parent is not { } parent || parent.Name.LocalName != cls.Name.LocalName) continue;
            if (!string.IsNullOrWhiteSpace((string?)cls.Attribute("RefBaseClassPath"))) continue;

            yield return new Finding("A_S_02", AmlModel.DisplayPathOf(cls),
                $"the class sits inside '{AmlModel.NameOf(parent)}' and references no base class",
                $"RefBaseClassPath pointing at '{AmlModel.NameOf(parent)}', or the class moved out of it");
        }
    }
}
