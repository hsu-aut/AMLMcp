namespace AmlMcp;

/// <summary>How hard the association states a rule.</summary>
public enum RulePriority
{
    Mandatory,
    Recommendation,
}

/// <summary>
/// One rule of the AutomationML library conventions.
/// </summary>
/// <param name="Id">The rule's ID as the source document prints it.</param>
/// <param name="Area">The table the rule stands in, for grouping an answer.</param>
/// <param name="Requirement">What the rule asks for, in one sentence.</param>
/// <param name="Priority">Mandatory or Recommendation, as the document grades it.</param>
/// <param name="Source">The document and section the wording was taken from.</param>
/// <param name="NotCheckable">Why the server does not decide this rule, or null when it does.</param>
/// <param name="Decidable">
/// True for a rule the server does not check although the file holds the answer. Saying "cannot be
/// decided" about one of those would be the same lie as leaving it out.
/// </param>
/// <param name="Limits">What the server does not look at inside a rule it does check.</param>
public sealed record GuidelineRule(
    string Id,
    string Area,
    string Requirement,
    RulePriority Priority,
    string Source,
    string? NotCheckable,
    bool Decidable = false,
    string? Limits = null);

/// <summary>
/// The rule set of the AutomationML library conventions, including the rules this server does not
/// decide. Those carry the reason instead of an implementation, so the gap between what the
/// association asks and what the server checks stays visible.
///
/// The source is the German "AutomationML Guideline fuer Bibliotheksentwicklung" V1.4.6 of
/// February 2025, in full. The English "Conventions for modelling AutomationML libraries" V1.0.0
/// of November 2023 is the older edition of the same document; where the two differ, V1.4.6 wins,
/// and several of its rules (the extension families, the version references, the globally unique
/// ID) do not exist in the English text at all.
///
/// The IDs are printed as the document prints them, with one exception it forces: V1.4.6 numbers
/// both its structuring rules (section 1.4) and its saving rules (section 2.3) A_S_01 and upwards.
/// The saving rules therefore keep the single-digit spelling A_S_1 to A_S_4 that the English
/// edition gives them, and each of those entries says so. Renumbering anything else would make a
/// finding impossible to look up.
/// </summary>
public static class GuidelineRules
{
    public const string Sources =
        "AutomationML Guideline fuer Bibliotheksentwicklung V1.4.6 (2025-02), the English edition of " +
        "which is Conventions for modelling AutomationML libraries V1.0.0 (2023-11)";

    private const string S = "V1.4.6";

    private const string NotAStandardLibraryQuestion =
        "Nothing in a file says whether a library is an AutomationML standard library.";
    private const string NotAnExtensionQuestion =
        "Whether a library is an extension is only visible through an ExtensionReference in another " +
        "document, which this server does not follow.";
    private const string NoSignatures = "The server does not read signatures.";
    private const string NoOtherVersion = "The other version of the library is not in this document.";

    public static IReadOnlyList<GuidelineRule> All { get; } =
    [
        // 1.3.1 Naming conventions for libraries
        new("A_NKL_01", "Library names",
            "A library name is Prefix_Domain_Type, unique within the document, every component PascalCased and built from letters, digits and hyphens only.",
            RulePriority.Mandatory, S, null,
            Limits: "PascalCasing is decided by the first letter and the separators; whether a word boundary inside a component was capitalised cannot be seen in the name."),
        new("A_NKL_02", "Library names",
            "An AutomationML standard library starts with the prefix AutomationML.",
            RulePriority.Mandatory, S, NotAStandardLibraryQuestion),
        new("A_NKL_03", "Library names",
            "A user-defined library starts with a prefix naming its source and never with AutomationML.",
            RulePriority.Mandatory, S, NotAStandardLibraryQuestion),
        new("A_NKL_04", "Library names",
            "The domain names the application the library was built for and may be split into sub-domains separated by a dot.",
            RulePriority.Mandatory, S, null,
            Limits: "Whether the domain describes the application is the producer's judgement; only its form is checked."),
        new("A_NKL_05", "Library names",
            "The type component is RoleClassLib, InterfaceClassLib, AttributeTypeLib or SystemUnitClassLib and says what the library holds.",
            RulePriority.Mandatory, S, null),

        // 1.3.2 Naming conventions for library files
        new("A_NKD_01", "File names",
            "A file holding one library is named Prefix_Domain_Type_AMLEdition_LibVersion.aml.",
            RulePriority.Mandatory, S, null),
        new("A_NKD_02", "File names",
            "A file holding several libraries is named Prefix_Domain_Libraries_AMLEdition_ReleaseIdentifier.aml, with the release identifier of the collection.",
            RulePriority.Mandatory, S, null),
        new("A_NKD_03", "File names",
            "Every component of a library file name is PascalCased and built from letters, digits and hyphens only; mandatory for AutomationML standard libraries.",
            RulePriority.Recommendation, S, null,
            Limits: "Graded as a recommendation here, since nothing in a file says whether it is a standard library."),

        // 1.3.3 Naming conventions for classes
        new("A_NKK_01", "Class names",
            "Class names are PascalCased.",
            RulePriority.Mandatory, S, null,
            Limits: "Decided by the first letter and the separators. A prefix such as PT_ or EFL_ breaks the rule as written; whether that is worth changing is the library owner's call."),
        new("A_NKK_02", "Class names",
            "A class name does not carry its own type: Roboter, not Roboter_SUC.",
            RulePriority.Recommendation, S, null),

        // 1.3.4 Naming conventions for attributes and attribute types
        new("A_NKA_01", "Attribute names",
            "Names of attributes and attribute types are camelCased.",
            RulePriority.Recommendation, S, null,
            Limits: "Decided by the first letter and the separators; a name written entirely in capitals passes, since section 1.2 excludes acronyms."),
        new("A_NKA_02", "Attribute names",
            "An attribute's data type is one of the XML Schema built-in datatypes, written with its prefix, such as xs:double.",
            RulePriority.Mandatory, S, null),
        new("A_NKA_03", "Attribute names",
            "Units avoid superscript characters and follow SI: m^2, not m².",
            RulePriority.Recommendation, S, null,
            Limits: "Only the superscript characters are checked, not whether the unit is an SI unit."),
        new("A_NKA_04", "Attribute names",
            "A composite unit separates numerator and denominator with a slash and uses parentheses where the expression would be ambiguous.",
            RulePriority.Mandatory, S, null),

        // 1.4 Structuring of libraries
        new("A_S_01", "Structuring",
            "Classes are modelled as a flat list rather than as a tree that imitates the inheritance hierarchy.",
            RulePriority.Recommendation, S,
            "Whether a tree imitates the inheritance hierarchy or carries a meaning of its own is a judgement."),
        new("A_S_02", "Structuring",
            "A class nested in another class references a base class by default.",
            RulePriority.Recommendation, S, null,
            Limits: "Any base class counts; whether it is the surrounding class is not checked, since a nested class may legitimately build on another one."),
        new("A_S_03", "Structuring",
            "A published library holds only its own classes and references foreign libraries through CAEX ExternalReferences in separate files.",
            RulePriority.Mandatory, S,
            "The server cannot tell a library's own classes from a copy of someone else's."),

        // 1.5 Modelling of libraries, classes and attribute types
        new("A_AE_ME_01", "Modelling",
            "An attribute type refers to the dictionary or standard it comes from, where one exists.",
            RulePriority.Recommendation, S, null,
            Limits: "Whether a fitting definition exists elsewhere is not known here; the finding only says that no RefSemantic is set."),
        new("A_AE_ME_02", "Modelling",
            "In CAEX 3.0 every attribute of a role class or an interface class is derived from an attribute type.",
            RulePriority.Mandatory, S, null,
            Limits: "Checked for CAEX 3.0 only. An attribute inherits its type from the class it overrides and a structure member from the attribute above it; neither is reported."),
        new("A_AE_ME_03", "Modelling",
            "An attribute type carries a Description and a data type.",
            RulePriority.Recommendation, S, null),
        new("A_AE_ME_04", "Modelling",
            "A string or structured attribute leaves the unit empty; a numeric attribute carries a unit where one exists.",
            RulePriority.Mandatory, S, null,
            Limits: "Only the first half is reported. Whether a unit exists for a numeric attribute such as a count is not written in the file, and V1.4.6 asks for one only where it does."),
        new("A_AE_ME_05", "Modelling",
            "A library, class and attribute type carries a Description in English and a Version; mandatory for AutomationML standard libraries.",
            RulePriority.Recommendation, S, null,
            Limits: "Reported for libraries, where it is the Description that A_V_01 does not already ask for."),
        new("A_AE_ME_06", "Modelling",
            "Only signed standard libraries are referenced.",
            RulePriority.Recommendation, S, NoSignatures),
        new("A_AE_ME_07", "Modelling",
            "Every library, class and attribute type carries a globally unique ID.",
            RulePriority.Mandatory, S, null,
            Limits: "Presence and uniqueness within the document are checked; whether an ID is unique in the world is not."),

        // 1.6.1 Naming conventions for extension libraries
        new("A_NKE_01", "Extensions",
            "A working group extending a standard library either publishes a new version of it or adds a separate extension library with its own versioning.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_NKE_02", "Extensions",
            "An extension library is named LibName_ExtPrefix_Extension, where ExtPrefix may carry sub-prefixes separated by a dot.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_NKE_03", "Extensions",
            "An extension library only extends libraries that exist in the parent library.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_NKE_04", "Extensions",
            "A library an extension document adds that extends nothing follows the ordinary library naming rules.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_NKE_05", "Extensions",
            "An extension document may extend any number of the parent libraries, and the main prefix is the same for all of its extensions.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),

        // 1.6.2 Naming conventions for extension library files
        new("A_ENKD_01", "Extensions",
            "A file holding one extension library is named ExtensionLibName_AMLEdition_LibVersion.aml.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_ENKD_02", "Extensions",
            "A file holding several extension libraries is named Prefix_Domain_Libraries_ExtPrefix_Extension_AMLEdition_ReleaseIdentifier.aml.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),

        // 1.6.3 Modelling of extension libraries
        new("A_EKM_01", "Extensions",
            "An extension is not extended again; a further extension becomes a library of its own or a new version of the existing extension.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_EKM_02", "Extensions",
            "An extension library identifies itself in SourceDocumentInformation as section 2.1 describes.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_EKM_03", "Extensions",
            "An extension library references its parent library file through a CAEX ExternalReference carrying a Version element with the value Extension; the parent does not reference its extensions.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_EKM_04", "Extensions",
            "Every extension library references its parent library, as section 1.7.4 describes.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_EKM_05", "Extensions",
            "An extension only extends libraries of the same AutomationML edition and the same CAEX version.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_EKM_06", "Extensions",
            "A document that references an extension also references its parent library.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_EKM_07", "Extensions",
            "An extension holds only new classes or types, or derivations of classes of other libraries including the parent.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),
        new("A_EKM_08", "Extensions",
            "A document that references an extension does not also reference an older version of it.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),

        // 1.7.3 Versioning
        new("A_V_01", "Versioning",
            "A library carries a Version.",
            RulePriority.Mandatory, S, null),
        new("A_V_02", "Versioning",
            "A class carries a Version.",
            RulePriority.Recommendation, S, null),
        new("A_V_03", "Versioning",
            "A version number follows semantic versioning: major.minor.patch, with an optional pre-release tag.",
            RulePriority.Mandatory, S, null,
            Limits: "Checked on the Version of libraries, classes and attribute types; OriginVersion is the release of a collection and is compared against the file name by A_NKD_02."),
        new("A_V_04", "Versioning",
            "A new version of a class or an attribute type is modelled in a new library, since the signature of the original would otherwise become invalid.",
            RulePriority.Mandatory, S, NoOtherVersion),
        new("A_V_05", "Versioning",
            "A library, class or attribute type keeps its ID while its purpose is unchanged, and a new ID requires a new major version.",
            RulePriority.Recommendation, S, NoOtherVersion),
        new("A_V_06", "Versioning",
            "A library converted to a newer AutomationML edition versions independently of the original.",
            RulePriority.Mandatory, S,
            "The library's history across AutomationML editions is not in this document."),
        new("A_V_07", "Versioning",
            "A new library version is saved in a new document and not beside the old one.",
            RulePriority.Mandatory, S, NoOtherVersion),
        new("AV_V_08", "Versioning",
            "A patch or minor version keeps every class and type at its path, increments b or c, and neither deletes, renames nor moves anything.",
            RulePriority.Mandatory, S, NoOtherVersion),
        new("AV_V_09", "Versioning",
            "A major version increments a, may break compatibility, and may remove elements or mark them deleted with the CAEX ChangeMode.",
            RulePriority.Mandatory, S, NoOtherVersion),

        // 1.7.4 Referencing between versions
        new("A_RV_01", "Version references",
            "An old and a new version refer to each other through Revision/newVersion and Revision/oldVersion.",
            RulePriority.Mandatory, S, NoOtherVersion),
        new("A_RV_02", "Version references",
            "A reference in newVersion or oldVersion is written as alias@path.",
            RulePriority.Mandatory, S,
            "Decidable from the file; this server does not check it yet.", Decidable: true),
        new("A_RV_03", "Version references",
            "An extension library points at its parent library in Revision/oldVersion, and the parent does not point back.",
            RulePriority.Mandatory, S, NotAnExtensionQuestion),

        // 1.7.5 Version references
        new("A_VR_01", "Version references",
            "A VersionReference is an ExternalReference whose Description is VersionRef and whose Version element says NewVersion or OldVersion; the file it names need not exist.",
            RulePriority.Mandatory, S,
            "Decidable from the file; this server does not check it yet.", Decidable: true),
        new("A_VR_02", "Version references",
            "A document does not reference two different versions of the same library.",
            RulePriority.Mandatory, S,
            "Which referenced files are versions of one another is not written in this document."),

        // 2.1 Self-identification and signing
        new("A_NM_01", "Self-identification",
            "A published library file identifies itself: SourceDocumentInformation carries OriginID, OriginName, OriginVersion, LastWritingDateTime, OriginVendor and OriginVendorURL, for the single library or for the collection.",
            RulePriority.Mandatory, S, null),
        new("A_NM_02", "Self-identification",
            "Foreign AutomationML libraries are always used by reference, so that they stay separate and can be replaced independently.",
            RulePriority.Mandatory, S,
            "The server cannot tell a library's own classes from a copy of someone else's."),
        new("A_NM_03", "Self-identification",
            "Standard libraries are signed, and user-defined libraries should be.",
            RulePriority.Recommendation, S, NoSignatures),

        // 2.2 Online use
        new("A_OM_01", "Publication",
            "A published library is available online, findable online and reachable from the AutomationML Editor.",
            RulePriority.Mandatory, S,
            "The server does not go online to look for the library."),
        new("A_OM_02", "Publication",
            "An attribute type is globally referenceable through an AMLID in its RefSemantic.",
            RulePriority.Recommendation, S,
            "Whether a reference resolves globally cannot be decided from the file."),
        new("A_OM_03", "Publication",
            "An attribute type that already exists is reused instead of defined again.",
            RulePriority.Recommendation, S,
            "What exists elsewhere is not in this document."),
        new("A_OM_04", "Publication",
            "A class that already exists online is reused instead of defined again.",
            RulePriority.Recommendation, S,
            "What exists elsewhere is not in this document."),

        // 2.3 Saving referenced libraries. V1.4.6 numbers these A_S_01 to A_S_04 as well; they keep
        // the English edition's single-digit spelling here so that they stay distinct from the
        // structuring rules above.
        new("A_S_1", "Saving",
            "Third-party libraries downloaded for offline use are kept in the subfolder _AMLExternalLibraries of the document folder and referenced from there. V1.4.6 prints this as A_S_01 of section 2.3.",
            RulePriority.Mandatory, S, null,
            Limits: "The server cannot tell a third-party library from one the author wrote, which the rule's own figure keeps in a folder of its own, so only a reference that leaves the document folder is reported. Inside an AMLX container the rule does not apply."),
        new("A_S_2", "Saving",
            "Every alias of an external library is unique within the document. V1.4.6 prints this as A_S_02 of section 2.3.",
            RulePriority.Mandatory, S, null,
            Limits: "The recommendation that an alias match the library's name is not checked."),
        new("A_S_3", "Saving",
            "A local library integrated into a document is referenced by a path relative to the document folder. V1.4.6 prints this as A_S_03 of section 2.3.",
            RulePriority.Mandatory, S, null,
            Limits: "A VersionReference and the server path of an offline copy, which A_S_4 asks for, are not reported."),
        new("A_S_4", "Saving",
            "An offline copy of a published library carries the server path it came from as a CAEX ExternalReference. V1.4.6 prints this as A_S_04 of section 2.3.",
            RulePriority.Mandatory, S,
            "Whether a library was downloaded from a server is not written in the file."),

        // 2.4 Rights management
        new("A_R_01", "Rights",
            "A master library is changed only by authorised people.",
            RulePriority.Mandatory, S,
            "Who may change the library is not written in the file."),
        new("A_R_02", "Rights",
            "Libraries are protected against unwanted modification.",
            RulePriority.Mandatory, S,
            "Protection outside the document cannot be read from it."),
    ];

    private static readonly Dictionary<string, GuidelineRule> ByIdMap =
        All.ToDictionary(r => r.Id, StringComparer.Ordinal);

    /// <summary>The rules the server decides from the document and its file name.</summary>
    public static IReadOnlyList<GuidelineRule> Checkable { get; } =
        All.Where(r => r.NotCheckable is null).ToList();

    /// <summary>
    /// Rules the server does not check although the file holds the answer. They are counted apart
    /// from the ones nothing could decide, because the two say different things to a reader.
    /// </summary>
    public static IReadOnlyList<GuidelineRule> DecidableButUnchecked { get; } =
        All.Where(r => r.NotCheckable is not null && r.Decidable).ToList();

    /// <summary>The rule behind a finding. An ID nothing answers is a defect, not an empty result.</summary>
    public static GuidelineRule ById(string id) =>
        ByIdMap.TryGetValue(id, out var rule) ? rule : throw new KeyNotFoundException($"There is no rule '{id}'.");
}
