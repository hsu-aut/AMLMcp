using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmlMcp;

// Machine-readable shapes returned next to the human-readable text of a tool, so
// that clients and programs can consume the answers without parsing prose.

public sealed record ExternalReferenceInfo(string Alias, string Path, bool Loaded, string? ResolvedFrom, string? Problem, bool OutsideContainer);

public sealed record ContainerPartInfo(string Path, long Size, string? Role);

public sealed record LibraryInfo(string Name, int Classes, bool External);

/// <summary><paramref name="ByClass"/> is bounded like every other list the server returns;
/// <paramref name="DistinctClasses"/> says how many there are in all.</summary>
public sealed record HierarchyInfo(string Name, string? Id, int Elements, int Mirrors, string? Description,
    IReadOnlyList<ClassCountInfo> ByClass, int DistinctClasses);

public sealed record ClassCountInfo(string Class, int Count);

public sealed record HierarchyConnectionInfo(string From, string To, string Kind, int Count);

public sealed record DocumentInfo(
    string Path,
    string FileName,
    string SchemaVersion,
    long SizeBytes,
    bool IsContainer,
    string? RootPart,
    IReadOnlyList<ContainerPartInfo> ContainerParts,
    IReadOnlyList<ExternalReferenceInfo> ExternalReferences,
    IReadOnlyList<LibraryInfo> Libraries,
    IReadOnlyList<HierarchyInfo> Hierarchies,
    int Links,
    int CrossHierarchyLinks,
    int UnresolvedLinks,
    int References,
    int CrossHierarchyReferences,
    int DanglingReferences,
    int DuplicateIds,
    IReadOnlyList<HierarchyConnectionInfo> HierarchyConnections);

public sealed record ElementRef(string Id, string Name, string Path, string? Hierarchy, string? Class, bool IsMirror);

public sealed record AttributeInfo(string Path, string? Value, string? Unit, bool IsDefault, string? InheritedFrom);

public sealed record InterfaceInfo(string Id, string Name, string? Class, string? MirrorOf);

public sealed record ConnectionInfo(string Kind, string Detail, string TargetId, string TargetPath, string? TargetHierarchy, bool CrossHierarchy);

public sealed record ElementInfo(
    string Id,
    string Name,
    string Kind,
    string Path,
    string? Hierarchy,
    ElementRef? MirrorOf,
    string? Class,
    bool ClassResolved,
    string? ClassDescription,
    IReadOnlyList<string> Roles,
    string? Description,
    IReadOnlyList<AttributeInfo> Attributes,
    IReadOnlyList<InterfaceInfo> Interfaces,
    IReadOnlyList<ElementRef> Children,
    IReadOnlyList<ConnectionInfo> Connections,
    IReadOnlyList<string> DanglingReferences,
    int HiddenPresentationAttributes);

public sealed record ElementListInfo(int Total, int Shown, IReadOnlyList<ElementRef> Elements, int InClassLibraries);

public sealed record PathStepInfo(string Kind, string Detail, ElementRef To);

public sealed record PathInfo(bool Found, ElementRef? From, ElementRef? To, int Steps, IReadOnlyList<PathStepInfo> Path, string? Reason);

public sealed record ClassDetailInfo(
    string Key,
    string Kind,
    string Library,
    bool External,
    string SourceFile,
    string? Description,
    IReadOnlyList<string> InheritsFrom,
    IReadOnlyList<AttributeInfo> Attributes,
    IReadOnlyList<string> Interfaces,
    IReadOnlyList<string> SupportedRoles,
    IReadOnlyList<string> Subclasses,
    int UsedByElements,
    int UsedByClasses);

public sealed record ClassListInfo(int Total, int Shown, IReadOnlyList<ClassSummaryInfo> Classes);

public sealed record ClassMatchesInfo(int Total, IReadOnlyList<ClassDetailInfo> Classes);

public sealed record TreeNodeInfo(
    string Id,
    string Name,
    string Path,
    string? Class,
    string? MirrorOf,
    int CrossHierarchyConnections,
    int HiddenChildren,
    IReadOnlyList<TreeNodeInfo> Children);

public sealed record TreeInfo(string? Root, int Depth, bool Truncated, IReadOnlyList<TreeNodeInfo> Nodes);

public sealed record NeighborInfo(int Hop, string Kind, string Detail, ElementRef From, ElementRef To, bool CrossHierarchy);

public sealed record NeighborsInfo(ElementRef From, int Depth, int Total, IReadOnlyList<NeighborInfo> Neighbors);

public sealed record ClassSummaryInfo(string Key, string Kind, string Library, bool External, string? Description);

public sealed record ProblemInfo(string Kind, string Message);

public sealed record CheckInfo(
    string Document,
    bool Ok,
    IReadOnlyList<ProblemInfo> Problems,
    IReadOnlyList<ProblemInfo> Notes,
    int Classes,
    int Links,
    int References,
    int Ids);

/// <summary>What a write produced, for a client that reads the structured half.</summary>
public sealed record WriteResultInfo(
    string? WrittenTo,
    bool Preview,
    DocumentInfo Document,
    CheckInfo Check);

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}

/// <summary>
/// What an edit changed, or would change, on the model: elements by their path, attributes with
/// their values, links by the interfaces they join. <paramref name="Touched"/> is the number of
/// entries over all six lists, so a caller can tell "nothing changed" from "something did".
/// </summary>
public sealed record DiffInfo(
    IReadOnlyList<string> AddedElements,
    IReadOnlyList<string> RemovedElements,
    IReadOnlyList<string> RenamedElements,
    IReadOnlyList<string> ChangedAttributes,
    IReadOnlyList<string> AddedLinks,
    IReadOnlyList<string> RemovedLinks,
    IReadOnlyList<string> ChangedClasses,
    IReadOnlyList<string> ChangedRoles,
    IReadOnlyList<string> AddedInterfaces,
    IReadOnlyList<string> RemovedInterfaces,
    IReadOnlyList<string> AddedClasses,
    IReadOnlyList<string> RemovedClasses,
    int Touched);

/// <summary>
/// The structured half of an edit: where it went (null for a preview), what was applied, what
/// changed on the model, and the document and its check afterwards.
/// </summary>
public sealed record EditResultInfo(
    string? WrittenTo,
    bool Preview,
    IReadOnlyList<string> Applied,
    DiffInfo Diff,
    DocumentInfo Document,
    CheckInfo Check,
    string? Note);

/// <summary>One place in a document that does not follow one rule of the library conventions.</summary>
public sealed record GuidelineFindingInfo(
    string Rule,
    string Priority,
    string Requirement,
    string Where,
    string Problem,
    string Expected,
    string? Limits);

/// <summary>
/// What a document makes of the AutomationML library conventions. The counts matter as much as the
/// findings: a clean result over sixteen rules is not a clean document, and the rules the server
/// cannot decide are named in the catalogue rather than quietly left out.
/// </summary>
public sealed record GuidelineInfo(
    string Document,
    string Scope,
    bool Ok,
    int RulesChecked,
    int RulesNotCheckable,
    int RulesDecidableUnchecked,
    int Mandatory,
    int Recommendations,
    IReadOnlyList<GuidelineFindingInfo> Findings,
    string Source);

/// <summary>One finding of a process check against the VDI 3682 rule catalogue.</summary>
public sealed record FpbFindingInfo(
    string Rule,
    string Severity,
    string Title,
    string Where,
    string Message,
    IReadOnlyList<string> Involved,
    string? Limits);

/// <summary>
/// What a document makes of the VDI 3682 rules. As with the library conventions, the counts matter
/// as much as the findings: the rules not checked are counted, not left out, and so is what the
/// rules could not look at. <see cref="ObjectsWithoutGeometry"/> counts the states, operators and
/// resources that B1, B2, B3 and B6 skipped because they have no geometry or the system limit of
/// their process has none; <see cref="LinksNotRead"/> the links in a process, or between objects
/// of processes, that were not read as a flow or a usage.
/// </summary>
public sealed record FpbCheckInfo(
    string Document,
    bool Ok,
    int Processes,
    int RulesChecked,
    int RulesNotCheckable,
    int RulesDecidableUnchecked,
    int Errors,
    int Warnings,
    int Infos,
    int ObjectsWithoutGeometry,
    int LinksNotRead,
    IReadOnlyList<FpbFindingInfo> Findings,
    string Source);
