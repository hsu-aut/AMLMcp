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
/// <param name="Source">The document version the wording was taken from.</param>
/// <param name="NotCheckable">Why the server cannot decide this rule, or null when it can.</param>
public sealed record GuidelineRule(
    string Id,
    string Area,
    string Requirement,
    RulePriority Priority,
    string Source,
    string? NotCheckable);

/// <summary>
/// The complete rule set of the AutomationML library conventions, including the rules this server
/// cannot decide. Those carry the reason instead of an implementation, so the gap between what the
/// association asks and what the server checks stays visible.
///
/// Two documents are the source. The naming rules (sections 1.2 to 1.4) come from the German
/// "AutomationML Guideline für Bibliotheksentwicklung" V1.4.6 of February 2025, which is the newer
/// statement but is published only up to that point. Everything from versioning onwards comes from
/// the English "Conventions for modelling AutomationML libraries" V1.0.0 of November 2023, which is
/// complete.
///
/// The IDs are printed as the documents print them, including the association's own collision
/// between the structuring rules A_S_01 to A_S_03 and the saving rules A_S_1 to A_S_3. Renumbering
/// them here would make a finding impossible to look up.
/// </summary>
public static class GuidelineRules
{
    public const string Sources =
        "AutomationML Guideline fuer Bibliotheksentwicklung V1.4.6 (2025-02, sections 1.2 to 1.4) and " +
        "Conventions for modelling AutomationML libraries V1.0.0 (2023-11)";

    private const string German = "V1.4.6";
    private const string English = "V1.0.0";

    private const string NotAStandardLibraryQuestion =
        "Nothing in a file says whether a library is an AutomationML standard library.";
    private const string NotAnExtensionQuestion =
        "Whether a library extends another one is not written in the file.";
    private const string NoSignatures = "The server does not read signatures.";

    public static IReadOnlyList<GuidelineRule> All { get; } =
    [
        // 1.3 Self-identification of libraries and extensions
        new("A_NM_01", "Self-identification",
            "A library identifies itself: when the document holds one library, SourceDocumentInformation carries OriginID, OriginName, OriginVersion, LastWritingDateTime, OriginVendor and OriginVendorURL.",
            RulePriority.Mandatory, English, null),
        new("A_NM_02", "Self-identification",
            "When several related library collections share one document, each collection has its own SourceDocumentInformation entry with its own OriginVersion.",
            RulePriority.Mandatory, English,
            "Which libraries form one collection is the working group's decision and is not written in the file."),
        new("A_NM_03", "Self-identification",
            "Standard libraries are signed, and user-defined libraries should be.",
            RulePriority.Mandatory, English, NoSignatures),

        // 1.3.1 Naming conventions for libraries
        new("A_NKL_01", "Library names",
            "A library name is Prefix_Domain_Type, unique within the document, every component PascalCased and built from letters, digits and hyphens only.",
            RulePriority.Mandatory, German, null),
        new("A_NKL_02", "Library names",
            "An AutomationML standard library starts with the prefix AutomationML.",
            RulePriority.Mandatory, German, NotAStandardLibraryQuestion),
        new("A_NKL_03", "Library names",
            "A user-defined library starts with a prefix naming its source and never with AutomationML.",
            RulePriority.Mandatory, German, NotAStandardLibraryQuestion),
        new("A_NKL_04", "Library names",
            "The domain names the application the library was built for and may be split into sub-domains separated by a dot.",
            RulePriority.Mandatory, German, null),
        new("A_NKL_05", "Library names",
            "The type component is RoleClassLib, InterfaceClassLib, AttributeTypeLib or SystemUnitClassLib and says what the library holds.",
            RulePriority.Mandatory, German, null),
        new("A_NKL_06", "Library names",
            "A new version of a library keeps the name of the previous one.",
            RulePriority.Mandatory, German,
            "The previous version of the library is not in this document."),

        // 1.3.2 Naming conventions for library files
        new("A_NKD_01", "File names",
            "A file holding one library is named Prefix_Domain_Type_AMLEdition_LibVersion.aml.",
            RulePriority.Mandatory, German, null),
        new("A_NKD_02", "File names",
            "A file holding several libraries is named Prefix_Domain_Libraries_AMLEdition_ReleaseIdentifier.aml, with the release identifier of the collection.",
            RulePriority.Mandatory, German, null),
        new("A_NKD_03", "File names",
            "Every component of a library file name is PascalCased and built from letters, digits and hyphens only.",
            RulePriority.Mandatory, German, null),

        // 1.3.3 Naming conventions for classes
        new("A_NKK_01", "Class names",
            "Class names are PascalCased.",
            RulePriority.Mandatory, German, null),
        new("A_NKK_02", "Class names",
            "A class name does not carry its own type: Roboter, not Roboter_SUC.",
            RulePriority.Recommendation, German, null),
        new("A_NKK_03", "Class names",
            "A new version of a class is modelled in a new library and keeps its name.",
            RulePriority.Recommendation, English,
            "The guideline itself notes that this one cannot be tested automatically."),

        // 1.3.4 Naming conventions for attributes and attribute types
        new("A_NKA_01", "Attribute names",
            "Names of attributes and attribute types are camelCased.",
            RulePriority.Recommendation, German, null),
        new("A_NKA_02", "Attribute names",
            "An attribute's data type is one of the XML Schema built-in datatypes, written with its prefix, such as xs:double.",
            RulePriority.Mandatory, German, null),
        new("A_NKA_03", "Attribute names",
            "Units avoid superscript characters and follow SI: m^2, not m².",
            RulePriority.Recommendation, German, null),
        new("A_NKA_04", "Attribute names",
            "A composite unit separates numerator and denominator with a slash and uses parentheses where the expression would be ambiguous.",
            RulePriority.Mandatory, German, null),

        // 1.5 Versioning of classes and libraries
        new("A_V_01", "Versioning",
            "A library carries a Version.",
            RulePriority.Mandatory, English, null),
        new("A_V_02", "Versioning",
            "A class carries a Version.",
            RulePriority.Recommendation, English, null),
        new("A_V_03", "Versioning",
            "A version number follows semantic versioning: major.minor.patch, with an optional pre-release tag.",
            RulePriority.Mandatory, English, null),
        new("A_V_04", "Versioning",
            "An old and a new version of a library, type or class refer to each other through Revision/oldVersion and Revision/newVersion.",
            RulePriority.Mandatory, English,
            "The other version of the library is not in this document."),
        new("A_V_05", "Versioning",
            "A change to a standard library within an AutomationML edition is published as a new version.",
            RulePriority.Mandatory, English,
            "The published state of the library is not in this document."),
        new("A_V_06", "Versioning",
            "A library converted to a newer AutomationML edition starts its version numbering again.",
            RulePriority.Mandatory, English,
            "The library's history across AutomationML editions is not in this document."),
        new("A_V_07", "Versioning",
            "A new library version is saved in a new document and not beside the old one.",
            RulePriority.Mandatory, English,
            "What else was published beside this file is not in it."),

        // 1.6 Structuring of libraries
        new("A_S_01", "Structuring",
            "Classes are modelled as a flat list rather than as a tree that imitates the inheritance hierarchy.",
            RulePriority.Recommendation, German,
            "Whether a tree imitates the inheritance hierarchy or carries a meaning of its own is a judgement."),
        new("A_S_02", "Structuring",
            "A class nested in another class references that parent class as its base class.",
            RulePriority.Recommendation, German, null),
        new("A_S_03", "Structuring",
            "A published library holds only its own classes and references foreign libraries through CAEX ExternalReferences in separate files.",
            RulePriority.Mandatory, German,
            "The server cannot tell a library's own classes from a copy of someone else's."),

        // 1.7 Extension of libraries
        new("A_E_01", "Extensions",
            "A working group extending a standard library either publishes a new version of it or adds a separate extension library.",
            RulePriority.Mandatory, English, NotAnExtensionQuestion),
        new("A_E_02", "Extensions",
            "An extension library is named LibName_ExtPrefix_Extension.",
            RulePriority.Mandatory, English, NotAnExtensionQuestion),
        new("A_E_03", "Extensions",
            "An extension is not extended again; a further extension becomes a library of its own.",
            RulePriority.Mandatory, English, NotAnExtensionQuestion),
        new("A_E_04", "Extensions",
            "An extension library names both its own source and the library it extends in SourceDocumentInformation.",
            RulePriority.Mandatory, English, NotAnExtensionQuestion),

        // 1.8 Online-supported search
        new("A_OM_1", "Publication",
            "A published library is findable and reachable online.",
            RulePriority.Mandatory, English,
            "The server does not go online to look for the library."),
        new("A_OM_2", "Publication",
            "Attribute types, roles and libraries are globally referenceable, as IRDIs are.",
            RulePriority.Recommendation, English,
            "Whether a reference resolves globally cannot be decided from the file."),
        new("A_OM_3", "Publication",
            "An attribute type that already exists is reused instead of defined again.",
            RulePriority.Recommendation, English,
            "What exists elsewhere is not in this document."),
        new("A_OM_4", "Publication",
            "A class that already exists online is reused instead of defined again.",
            RulePriority.Recommendation, English,
            "What exists elsewhere is not in this document."),
        new("A_OM_5", "Publication",
            "A document using standard libraries stores the path to their original digital source.",
            RulePriority.Recommendation, English, NotAStandardLibraryQuestion),

        // 1.9 Modelling of libraries, classes and attribute types
        new("A_AE_ME_01", "Modelling",
            "An attribute type refers to the dictionary or standard it comes from, where one exists.",
            RulePriority.Recommendation, English, null),
        new("A_AE_ME_02", "Modelling",
            "In CAEX 3.0 every attribute of a role class or an interface class is derived from an attribute type.",
            RulePriority.Mandatory, English, null),
        new("A_AE_ME_03", "Modelling",
            "An attribute type carries a Description, a data type and a unit.",
            RulePriority.Recommendation, English, null),
        new("A_AE_ME_04", "Modelling",
            "A string or structured attribute leaves the unit empty; a numeric attribute sets one, or the marker ilb.",
            RulePriority.Mandatory, English, null),
        new("A_AE_ME_05", "Modelling",
            "A library carries a Description in English and a Version; this is mandatory for AutomationML standard libraries.",
            RulePriority.Recommendation, English, null),
        new("A_AE_ME_06", "Modelling",
            "Only signed standard libraries are used.",
            RulePriority.Recommendation, English, NoSignatures),

        // 1.10 Rights management
        new("A_R_1", "Rights",
            "A master library is changed only by authorised people.",
            RulePriority.Mandatory, English,
            "Who may change the library is not written in the file."),
        new("A_R_2", "Rights",
            "Libraries are protected against unwanted modification.",
            RulePriority.Mandatory, English,
            "Protection outside the document cannot be read from it."),

        // 1.11 Saving libraries and documents
        new("A_S_1", "Saving",
            "Third-party libraries live in the subfolder _AMLExternalLibraries of the document folder and are referenced from there.",
            RulePriority.Mandatory, English, null),
        new("A_S_2", "Saving",
            "Every alias of an external library is unique within the document.",
            RulePriority.Mandatory, English, null),
        new("A_S_3", "Saving",
            "The path of an external library is relative to the document folder.",
            RulePriority.Mandatory, English, null),
    ];

    private static readonly Dictionary<string, GuidelineRule> ByIdMap =
        All.ToDictionary(r => r.Id, StringComparer.Ordinal);

    /// <summary>The rules the server decides from the document and its file name.</summary>
    public static IReadOnlyList<GuidelineRule> Checkable { get; } =
        All.Where(r => r.NotCheckable is null).ToList();

    /// <summary>The rule behind a finding. An ID nothing answers is a defect, not an empty result.</summary>
    public static GuidelineRule ById(string id) =>
        ByIdMap.TryGetValue(id, out var rule) ? rule : throw new KeyNotFoundException($"There is no rule '{id}'.");
}
