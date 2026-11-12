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
        // A_NM_02 governs a document with several library collections, and which libraries form a
        // collection is not written down anywhere, so only the single-library case is decidable.
        var libraries = GuidelineNames.Libraries(m).ToList();
        if (libraries.Count != 1) yield break;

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
