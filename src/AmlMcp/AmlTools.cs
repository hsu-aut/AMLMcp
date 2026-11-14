using System.ComponentModel;
using System.Text;
using System.Xml.Linq;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using static AmlMcp.AmlModel;

namespace AmlMcp;

/// <summary>
/// MCP tools over AutomationML (CAEX 3.0 and 2.15) documents. Ten of them read;
/// write_aml_document creates a document, and only where --write allows it. Every
/// answer names element IDs and paths so a client can verify each statement in
/// the model itself.
/// </summary>
[McpServerToolType]
public static class AmlTools
{
    private const string DocumentParameter =
        "Optional path of an .aml or .amlx file. Omit to use the document named or opened last.";

    private static CallToolResult Answer(string text, object? data) => new()
    {
        Content = [new TextContentBlock { Text = text }],
        StructuredContent = data is null ? null : System.Text.Json.JsonSerializer.SerializeToElement(data, Json.Options),
    };

    /// <summary>
    /// A refusal is an answer, not a crash. Left to escape, it reaches the client all the
    /// same, but the server logs it with a stack trace, and a user reading the log of their
    /// assistant sees "threw an unhandled exception" where the model only asked for an
    /// element that is not there. Anything else is left alone: that one is a defect.
    /// </summary>
    private static CallToolResult Guard(Func<CallToolResult> answer)
    {
        try
        {
            return answer();
        }
        catch (McpException ex)
        {
            return new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = ex.Message }] };
        }
    }

    [McpServerTool(Name = "open_aml_document", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Opens an AutomationML document (.aml with CAEX 3.0 or 2.15, or an .amlx container) and returns an overview: " +
                 "for containers the root document and all packaged parts with their roles, external library references " +
                 "and whether they resolve, class libraries, instance hierarchies with element counts by class, and " +
                 "how the hierarchies are connected (InternalLinks, references and mirror objects across hierarchies). " +
                 "Call this first. The document stays open for the other tools and is reloaded automatically when the file changes. " +
                 "Omit the path to read the document the user currently has open in their AutomationML editor. " +
                 "Run check_references for the details behind any warning in the overview.")]
    public static CallToolResult OpenAmlDocument(

        DocumentStore store,
        [Description("Path to the .aml or .amlx file. Prefer an absolute one: a relative path is resolved against the working directory of the server process, which the client decides. Omit it to use the document open in the editor.")] string? path = null)
    {
        return Guard(() =>
        {
            // One model for both halves; the store may have moved on under a concurrent call.
            var m = string.IsNullOrWhiteSpace(path) ? store.Get(null) : store.Open(path);
            return Answer(OpenDocumentText(m), Structured.Document(m));
        });
    }

    [McpServerTool(Name = "get_tree", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Shows the containment tree below an instance hierarchy or element, with class, ID, mirror objects and a " +
                 "marker for elements that are connected to other hierarchies. Use it to orient yourself in a hierarchy.")]
    public static CallToolResult GetTree(
        DocumentStore store,
        [Description("Hierarchy name, element ID, path (Hierarchy/Parent/Child) or unique element name. Omit for all hierarchies.")] string? element = null,
        [Description("How many levels to show (1 to 6).")] int depth = 3,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            var nodes = new List<TreeNodeInfo>();
            var clamped = Math.Clamp(depth, 1, 6);
            var truncated = false;
            var text = TreeText(m, element, clamped, nodes, out truncated);
            return Answer(text, new TreeInfo(string.IsNullOrWhiteSpace(element) ? null : element.Trim(), clamped, truncated, nodes));
        });
    }

    public static string TreeText(DocumentStore store, string? element = null, int depth = 3, string? document = null) =>
        TreeText(store.Get(document), element, Math.Clamp(depth, 1, 6), null, out _);

    /// <summary>One walk that renders the tree and, when asked, records it for the structured half.</summary>
    public static string TreeText(AmlModel m, string? element, int depth, List<TreeNodeInfo>? collect, out bool truncated)
    {
        var roots = string.IsNullOrWhiteSpace(element) ? m.Hierarchies : new List<XElement> { m.ResolveElement(element) };
        var sb = new StringBuilder();
        var budget = 400;

        foreach (var root in roots)
        {
            var node = Write(root, 0);
            if (node is not null) collect?.Add(node);
        }
        truncated = budget <= 0;
        if (truncated) sb.AppendLine("... output truncated; narrow down with a smaller depth or a sub-element.");
        return sb.ToString();

        TreeNodeInfo? Write(XElement e, int level)
        {
            if (budget <= 0) return null;
            budget--;
            var cross = m.EdgesOf(e, includeContainment: false)
                .Count(x => HierarchyNameOf(x.Target) != HierarchyNameOf(e));
            var cls = ShortClass(m.ClassOf(e));
            var master = m.MirrorMasterOf(e);
            sb.Append(new string(' ', level * 2))
              .Append(NameOf(e))
              .Append(cls.Length > 0 ? $"  [{cls}]" : e.Name.LocalName == "InstanceHierarchy" ? "  [InstanceHierarchy]" : "")
              .Append(master is not null ? $"  (mirror of {PathOf(master)})" : "")
              .Append(cross > 0 ? $"  <{cross} cross-hierarchy connection(s)>" : "")
              .AppendLine(IdSuffix(e));

            var children = e.Elements(C + "InternalElement").ToList();
            var childNodes = new List<TreeNodeInfo>();
            var hidden = 0;
            if (level + 1 >= depth)
            {
                hidden = children.Count;
                if (children.Count > 0) sb.AppendLine($"{new string(' ', (level + 1) * 2)}... {children.Count} child element(s)");
            }
            else
            {
                foreach (var child in children)
                {
                    var node = Write(child, level + 1);
                    if (node is null) hidden++;
                    else childNodes.Add(node);
                }
            }

            return new TreeNodeInfo(IdOf(e), NameOf(e), PathOf(e), m.ClassOf(e), master is null ? null : PathOf(master),
                cross, hidden, childNodes);
        }
    }

    // ------------------------------------------------------------------ search

    [McpServerTool(Name = "find_elements", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Searches internal elements by text in name, description, ID, class or role, optionally restricted " +
                 "to a class, a role or one instance hierarchy. Class and role filters follow inheritance: filtering " +
                 "for a base class also finds instances of its subclasses. Returns path, class and ID per hit. " +
                 "It searches the instance hierarchies; matches inside the templates of system unit classes are " +
                 "counted, not listed. To look up classes themselves use list_classes.")]
    public static CallToolResult FindElements(

        DocumentStore store,
        [Description("Text to search for (case-insensitive). May be empty when filtering by class or role only.")] string? query = null,
        [Description("Only elements whose system unit class or one of its base classes contains this text, e.g. Drill or the full path of a class.")] string? classContains = null,
        [Description("Only elements with a role requirement whose role class or one of its base classes contains this text.")] string? roleContains = null,
        [Description("Only elements in this instance hierarchy.")] string? hierarchy = null,
        [Description("Maximum number of results.")] int limit = 30,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            return Answer(FindElementsText(m, query, classContains, roleContains, hierarchy, limit),
                Structured.Search(m, query, classContains, roleContains, hierarchy, Math.Clamp(limit, 1, 200)));
        });
    }

    [McpServerTool(Name = "get_element", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Returns a compact card for one element: path, hierarchy, class (resolved against the libraries), roles, " +
                 "description, own attributes, attributes inherited from the class chain, interfaces, children, and all " +
                 "connections: InternalLinks, references and mirror relations in both directions, each with the partner's " +
                 "path, hierarchy and ID. Diagram layout attributes are hidden unless requested. An interface ID answers about " +
                 "the element that owns it and says so. For connections more than one hop away use get_neighbors.")]
    public static CallToolResult GetElement(

        DocumentStore store,
        [Description("Element ID (braces optional), path (Hierarchy/Parent/Child) or unique element name.")] string element,
        [Description("Include diagram layout attributes (positions, bounds, waypoints).")] bool includeLayout = false,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            return Answer(ElementCard(m, element, includeLayout), Structured.Element(m, m.ResolveElement(element), includeLayout));
        });
    }

    [McpServerTool(Name = "get_neighbors", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Follows connections from an element up to a given depth: InternalLinks, references (refObj family " +
                 "and similar) and mirror relations in both directions, and optionally parent/child containment. Use " +
                 "crossHierarchyOnly to see how two views of the same plant are tied together. Use it after get_element when " +
                 "you need to follow connections beyond the first hop; get_element already lists the first.")]
    public static CallToolResult GetNeighbors(
        DocumentStore store,
        [Description("Element ID, path or unique name.")] string element,
        [Description("How many hops to follow (1 to 4).")] int depth = 1,
        [Description("Also follow parent/child containment.")] bool includeContainment = false,
        [Description("Only report connections that end in a different instance hierarchy.")] bool crossHierarchyOnly = false,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            var found = new List<NeighborInfo>();
            var clamped = Math.Clamp(depth, 1, 4);
            var start = m.ResolveElement(element);
            var text = NeighborsText(m, start, clamped, includeContainment, crossHierarchyOnly, found);
            return Answer(text, new NeighborsInfo(Structured.Ref(m, start), clamped, found.Count, found));
        });
    }

    public static string NeighborsText(DocumentStore store, string element, int depth = 1,
        bool includeContainment = false, bool crossHierarchyOnly = false, string? document = null)
    {
        var m = store.Get(document);
        return NeighborsText(m, m.ResolveElement(element), Math.Clamp(depth, 1, 4), includeContainment, crossHierarchyOnly, null);
    }

    /// <summary>One traversal that renders the neighbours and, when asked, records them.</summary>
    public static string NeighborsText(AmlModel m, XElement start, int depth, bool includeContainment,
        bool crossHierarchyOnly, List<NeighborInfo>? collect)
    {
        var startId = IdOf(start) is { Length: > 0 } id ? $" (id={id})" : "";
        var sb = new StringBuilder($"Neighbours of {PathOf(start)}{startId}, depth {depth}:\n");
        // The hop an element was first reached at. Edges are reported even when the partner
        // was reached before at the same hop, because two elements can be connected twice
        // and in both directions. An edge that leads back to an earlier hop is the way the
        // walk came, and saying so again only repeats what the hop before said.
        var firstSeen = new Dictionary<XElement, int> { [start] = 0 };
        var walked = new HashSet<(XElement From, XElement To, string Kind, string Detail)>();
        var frontier = new List<XElement> { start };
        var reported = 0;

        for (var level = 1; level <= depth && frontier.Count > 0; level++)
        {
            var next = new List<XElement>();
            foreach (var node in frontier)
            {
                foreach (var edge in m.EdgesOf(node, includeContainment))
                {
                    if (!walked.Add((node, edge.Target, edge.Kind, edge.Detail))) continue;
                    if (firstSeen.TryGetValue(edge.Target, out var reachedAt) && reachedAt < level) continue;
                    if (firstSeen.TryAdd(edge.Target, level)) next.Add(edge.Target);
                    var cross = HierarchyNameOf(edge.Target) != HierarchyNameOf(node);
                    if (crossHierarchyOnly && !cross) continue;
                    collect?.Add(new NeighborInfo(level, edge.Kind, edge.Detail,
                        Structured.Ref(m, AnchorOf(node)), Structured.Ref(m, AnchorOf(edge.Target)), cross));
                    if (reported++ >= 150) continue;
                    sb.AppendLine($"{new string(' ', level * 2)}hop {level} from {NameOf(node)}: {FormatEdge(m, node, edge)}");
                }
            }
            frontier = next;
        }

        if (reported == 0) return sb.Append("  none").ToString();
        if (reported > 150) sb.AppendLine($"... {reported - 150} more");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ path

    [McpServerTool(Name = "find_path", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Finds the shortest chain of connections between two elements (links, references, mirror relations and, " +
                 "unless disabled, containment). Answers how two elements are related. A containment step says only that one " +
                 "element sits inside another, which is not a connection between them: disable containment to see " +
                 "whether they are connected at all.")]
    public static CallToolResult FindPath(

        DocumentStore store,
        [Description("Start element: ID, path or unique name.")] string from,
        [Description("Target element: ID, path or unique name.")] string to,
        [Description("Allow parent/child steps. Disable to see only semantic connections.")] bool includeContainment = true,
        [Description("Maximum number of steps (1 to 20).")] int maxSteps = 12,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            return Answer(FindPathText(m, from, to, includeContainment, maxSteps),
                Structured.PathBetween(m, m.ResolveElement(from), m.ResolveElement(to), includeContainment, Math.Clamp(maxSteps, 1, 20)));
        });
    }

    [McpServerTool(Name = "get_class", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Looks up a class from the role, system unit, interface or attribute type libraries (embedded or " +
                 "referenced externally): description, inheritance chain, own and inherited attributes with defaults, " +
                 "interfaces, supported roles, subclasses, and how many elements in the document use it. Accepts a full " +
                 "path or a class name; a name shared by a role and a system unit class returns both.")]
    public static CallToolResult GetClass(

        DocumentStore store,
        [Description("Class path (Library/Class, or Alias@Library/Class for a class from an external library) or just the class name.")] string classPath,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            var matches = Structured.Classes(m, classPath);
            // Wrapped in an object: MCP structured content is not an array.
            return Answer(ClassCard(m, classPath),
                new ClassMatchesInfo(matches.Count, matches.Select(c => Structured.Class(m, c)).ToList()));
        });
    }

    [McpServerTool(Name = "list_classes", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Lists classes from all libraries available to the document, optionally filtered by library, kind " +
                 "(RoleClass, SystemUnitClass, InterfaceClass, AttributeType) or text.")]
    public static CallToolResult ListClasses(
        DocumentStore store,
        [Description("Only classes whose library name contains this text.")] string? library = null,
        [Description("RoleClass, SystemUnitClass, InterfaceClass or AttributeType. Short forms such as role work too.")] string? kind = null,
        [Description("Only classes whose path or description contains this text.")] string? query = null,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            var list = MatchingClasses(m, library, kind, query);
            return Answer(ListClassesText(m, library, kind, query),
                new ClassListInfo(list.Count, Math.Min(list.Count, 150), list.Take(150)
                    .Select(c => new ClassSummaryInfo(c.Key, c.Kind, c.Library, c.External, DescriptionOf(c.Element)))
                    .ToList()));
        });
    }

    public static string ListClassesText(DocumentStore store, string? library = null, string? kind = null,
        string? query = null, string? document = null) => ListClassesText(store.Get(document), library, kind, query);

    public static string ListClassesText(AmlModel m, string? library, string? kind, string? query)
    {
        var list = MatchingClasses(m, library, kind, query);
        if (list.Count == 0) return "No matching classes.";
        var sb = new StringBuilder($"{list.Count} class(es){(list.Count > 150 ? ", showing 150" : "")}:\n");
        foreach (var c in list.Take(150))
            sb.AppendLine($"  {c.Key}  ({c.Kind}){(DescriptionOf(c.Element) is { } d ? "  " + Shorten(d, 90) : "")}");
        return sb.ToString();
    }

    /// <summary>
    /// The four kinds CAEX has, however they are written. "No matching classes" for a kind
    /// that does not exist would read as a statement about the document.
    /// </summary>
    private static string KindOf(string kind) =>
        AmlModel.TryClassKind(kind, out var wanted)
            ? wanted
            : throw new McpException(
                $"Unknown kind '{kind}'. Use RoleClass, SystemUnitClass, InterfaceClass or AttributeType.");

    private static List<ClassInfo> MatchingClasses(AmlModel m, string? library, string? kind, string? query)
    {
        var wanted = string.IsNullOrWhiteSpace(kind) ? null : KindOf(kind.Trim());
        return m.Classes.Values
            .GroupBy(c => c.PlainPath).Select(g => g.OrderBy(c => c.External).First())
            .Where(c => string.IsNullOrWhiteSpace(library) || c.Library.Contains(library, StringComparison.OrdinalIgnoreCase))
            .Where(c => wanted is null || c.Kind.Equals(wanted, StringComparison.Ordinal))
            .Where(c => string.IsNullOrWhiteSpace(query)
                        || c.Key.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || (DescriptionOf(c.Element)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(c => c.Library).ThenBy(c => c.PlainPath)
            .ToList();
    }

    // ------------------------------------------------------------------ checks

    [McpServerTool(Name = "show_in_editor", ReadOnly = false, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Points the AutomationML Editor the user is working in at one element: it is expanded and selected in " +
                 "the tree, so the user sees what you are talking about instead of looking up an ID by hand. Needs the " +
                 "editor panel that ships with this server; without it the call is refused. AutomationML, CAEX, show, " +
                 "select, highlight, navigate to element.")]
    public static CallToolResult ShowInEditor(
        DocumentStore store,
        [Description("Element ID, path (Hierarchy/Parent/Child) or unique name.")] string element,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            if (store.Options.SelectFile is not { } file)
                throw new McpException("No editor is attached. Open the AmlMcp panel in the AutomationML Editor and press Register, then restart the assistant.");

            var m = store.Get(document);
            var found = m.ResolveElement(element);
            var id = IdOf(found);
            if (id.Length == 0)
                throw new McpException($"'{PathOf(found)}' has no ID, so the editor cannot select it.");

            ShowRequest request;
            try
            {
                request = EditorHandshake.Write(file, m.FilePath, id, PathOf(found));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new McpException($"Could not tell the editor which element to show: {ex.Message}");
            }

            // Only the editor's answer proves that anything happened. Writing a file does not.
            var ack = EditorHandshake.WaitForAck(file, request.Nonce)
                ?? throw new McpException("No AutomationML Editor answered. Is it running with the AmlMcp panel open? " +
                                          $"Nothing was shown; the element is {PathOf(found)}, id {id}.");

            if (ack.Status != "selected")
                throw new McpException($"The editor did not show it: {ack.Detail ?? ack.Status}.");

            var text = $"Showing {PathOf(found)} in the editor, confirmed.\n  id: {id}\n  hierarchy: {HierarchyNameOf(found)}";
            return Answer(text, Structured.Ref(m, found));
        });
    }

    [McpServerTool(Name = "check_references", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Checks the document's referential integrity: class paths that do not resolve against embedded or " +
                 "external libraries, InternalLinks with missing partners, dangling references, mirror objects whose " +
                 "master is missing, duplicate IDs, external libraries that could not be loaded, and interfaces shared by several links. " +
                 "AutomationML, CAEX, validate, consistency, integrity, broken links.")]
    public static CallToolResult CheckReferences(

        DocumentStore store,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            return Answer(CheckText(m), Structured.Check(m));
        });
    }

    [McpServerTool(Name = "check_guidelines", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Checks a document against the AutomationML association's conventions for modelling libraries: " +
                 "how libraries, files, classes and attributes are named and cased, what a library says about its " +
                 "origin, how it is versioned, whether attributes are derived from attribute types, whether units " +
                 "fit their data types, and where external libraries are kept. Every finding names the rule it comes " +
                 "from, so it can be looked up and argued with. These are conventions, not the standard: nothing here " +
                 "refuses a write or an edit, and the answer says how many of the rules the server cannot decide from " +
                 "the file alone. A document without class libraries is checked as a project, against the rules that " +
                 "apply to any document. AutomationML, library, conventions, naming, casing, style, review.")]
    public static CallToolResult CheckGuidelines(

        DocumentStore store,
        [Description(DocumentParameter)] string? document = null,
        [Description("Check this document as a library even though it carries instance hierarchies, or as a project although it does not.")] bool? library = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            var result = GuidelineCheck.Run(m, library);
            return Answer(GuidelineText(result), result);
        });
    }

    /// <summary>
    /// What the guideline check says: one line per rule rather than per place, because a library
    /// with ninety untyped attributes has one problem and not ninety.
    /// </summary>
    public static string GuidelineText(GuidelineInfo result)
    {
        var sb = new StringBuilder($"Library conventions for {result.Document}, checked as a {result.Scope}\n");

        if (result.Findings.Count == 0)
            sb.AppendLine($"  The document follows all {result.RulesChecked} rule(s) the server checks.");

        foreach (var group in result.Findings.GroupBy(f => f.Rule))
        {
            var first = group.First();
            sb.AppendLine($"  {group.Key} ({first.Priority}): {first.Requirement}");
            sb.AppendLine($"    {group.Count()} place(s): {string.Join(", ", group.Take(5).Select(f => f.Where))}" +
                          (group.Count() > 5 ? ", ..." : ""));
            sb.AppendLine($"    {first.Problem}; expected: {first.Expected}");
            if (first.Limits is { } limits) sb.AppendLine($"    not checked: {limits}");
        }

        sb.AppendLine();
        sb.AppendLine($"  {result.RulesChecked} rule(s) checked, {result.Mandatory} mandatory and " +
                      $"{result.Recommendations} recommended finding(s).");
        sb.AppendLine($"  {result.RulesNotCheckable} further rule(s) the server does not check, " +
                      $"{result.RulesDecidableUnchecked} of which the file would answer; the rest need a signature, " +
                      "another version of the library, its publication state or a judgement.");
        sb.Append($"  Source: {result.Source}.");
        return sb.ToString();
    }

    /// <summary>
    /// The one line a write or an edit says about the conventions. It points at the tool instead of
    /// listing anything: the gates are the schema and the reference check, and a convention that
    /// stopped a write would be the first thing anyone turns off.
    /// </summary>
    public static string? GuidelineNote(AmlModel m)
    {
        if (!GuidelineCheck.IsLibraryFile(m)) return null;
        var result = GuidelineCheck.Run(m);
        if (result.Mandatory == 0) return null;

        // Findings, not rules: ninety places against one rule are one broken rule. Naming the
        // rules is what lets the model decide whether it can do anything about them.
        var rules = result.Findings.Where(f => f.Priority == "mandatory")
            .Select(f => f.Rule).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return $"The document has {result.Mandatory} mandatory finding(s) against the AutomationML library " +
               $"conventions ({string.Join(", ", rules)}). It was written all the same; check_guidelines lists them.";
    }

    [McpServerTool(Name = "check_fpb", ReadOnly = true, Idempotent = true, Destructive = false, OpenWorld = false)]
    [Description("Checks the processes of a document against the rules of VDI 3682 that the server can decide from the file: " +
                 "the system limit, the ends of a flow, branches, names, connections, geometry, decomposition, copies of a " +
                 "state on several layers and the validity limits of a characteristic. Every finding names the rule it comes from. The document has to be written against the " +
                 "VDI_FPD library v0.7 or later, as write_fpb_process does. Nothing here refuses a write or an edit, and the " +
                 "answer says how many rules the server does not check. FPB, FPD, VDI 3682, process, flow, state, operator, " +
                 "system limit, review.")]
    public static CallToolResult CheckFpb(

        DocumentStore store,
        [Description(DocumentParameter)] string? document = null)
    {
        return Guard(() =>
        {
            var m = store.Get(document);
            var result = FpbCheck.Run(m, FpbPack.Default());
            return Answer(FpbCheckText(result), result);
        });
    }

    /// <summary>
    /// What the process check says: one block per rule rather than per place, in the layout of
    /// <see cref="GuidelineText"/>.
    /// </summary>
    public static string FpbCheckText(FpbCheckInfo result)
    {
        if (result.Processes == 0)
            return $"No FPD process found in {result.Document}. check_fpb checks documents written against the VDI_FPD library v0.7 or later.";

        var sb = new StringBuilder($"VDI 3682 process check for {result.Document}, {result.Processes} process(es)\n");
        var unseen = result.ObjectsWithoutGeometry + result.LinksNotRead > 0;
        if (result.Findings.Count == 0)
            sb.AppendLine(unseen
                ? $"  No finding against the {result.RulesChecked} rule(s) the server checks, but not every rule saw everything:"
                : $"  The document follows all {result.RulesChecked} rule(s) the server checks.");

        foreach (var group in result.Findings.GroupBy(f => f.Rule))
        {
            var first = group.First();
            sb.AppendLine($"  {group.Key} ({first.Severity}): {first.Title}");
            sb.AppendLine($"    {group.Count()} place(s): {string.Join(", ", group.Take(5).Select(f => f.Where))}" +
                          (group.Count() > 5 ? ", ..." : ""));
            sb.AppendLine($"    {first.Message}");
            if (first.Limits is { } limits) sb.AppendLine($"    not checked: {limits}");
        }

        // What the rules could not look at, said whether or not anything was found.
        if (result.ObjectsWithoutGeometry > 0)
            sb.AppendLine($"  {result.ObjectsWithoutGeometry} object(s) have no geometry or lie in a process whose system limit " +
                          "has none, so B1, B2, B3 and B6 did not look at them.");
        if (result.LinksNotRead > 0)
            sb.AppendLine($"  {result.LinksNotRead} link(s) in the processes were not read as a flow or a usage (an end that does " +
                          "not resolve, is on no object of a process, or has an interface class the pack does not know), " +
                          "so no rule looked at them.");

        var unchecked_ = string.Join(", ", FpbRules.DecidableButUnchecked.Select(r => r.Id));
        sb.AppendLine();
        sb.AppendLine($"  {result.RulesChecked} rule(s) checked, {result.Errors} error(s), {result.Warnings} warning(s), {result.Infos} note(s).");
        sb.AppendLine($"  {result.RulesNotCheckable} further rule(s) the server does not check, " +
                      $"{result.RulesDecidableUnchecked} of which the file would answer: {unchecked_}.");
        sb.Append($"  Source: {result.Source}.");
        return sb.ToString();
    }

    [McpServerTool(Name = "write_aml_document", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false)]
    [Description("Creates a new AutomationML document from a description. You do not write CAEX: you say which class " +
                 "libraries, instance hierarchies, elements, attributes, interfaces and links the document should have, " +
                 "with the Description, Version and origin a published library needs and the attribute type an attribute derives from, " +
                 "and the server renders the XML, generates every ID from the element's path, writes link partners in the " +
                 "form that resolves, and adds the classes you use when you name no library. Every document is validated " +
                 "against the CAEX 3.0 schema before it lands; a description that would not resolve or would not " +
                 "validate is refused and nothing is written. Call it with preview first: that renders and " +
                 "checks without touching the disk and gives you the same overview and reference check you would get " +
                 "after the write, so the user can judge it. Writing needs a directory the server was started with " +
                 "(--write); an existing file is kept unless you ask for it to be replaced.")]
    public static CallToolResult WriteAmlDocument(

        DocumentStore store,
        [Description("Path of the .aml file to write. Prefer an absolute one; it has to lie inside a directory the server may write.")] string path,
        [Description("The document to write: file name, schema version, description, external libraries, class libraries and instance hierarchies.")] DocumentSpec document,
        [Description("Render and check without writing anything, and report what would be written.")] bool preview = false,
        [Description("Replace the file if it already exists.")] bool overwrite = false)
    {
        return Guard(() =>
        {
            // One outcome feeds both halves, as everywhere else in this server.
            var outcome = DocumentWriter.Write(store, path, document, preview, overwrite);
            return Answer(WriteText(outcome), new WriteResultInfo(
                outcome.WrittenTo, preview, Structured.Document(outcome.Model), outcome.Check));
        });
    }

    [McpServerTool(Name = "write_fpb_process", ReadOnly = false, Idempotent = true, Destructive = true, OpenWorld = false)]
    [Description("Writes a process in the words of VDI 3682, as AutomationML that FPB.js opens and draws. You do not write " +
                 "CAEX and you do not place anything: you name the states (Product, Energy or Information), the operators " +
                 "with the states each takes and gives (normal, parallel or alternative flow) and the technical resources " +
                 "each uses, and the server renders the system limit, identification, geometry, interfaces and links. A flow " +
                 "exists because a state is named by an operator; a state produced by nobody is a boundary state coming in, " +
                 "one consumed by nobody a boundary state going out. The description is written against the FPD library whose " +
                 "path you give, which the server has to be allowed to read together with the three libraries beside it. " +
                 "The document goes through the same checks as write_aml_document: call it with preview first, show the " +
                 "user the overview, then write. Writing needs a directory the server was started with (--write); an " +
                 "existing file is kept unless you ask for it to be replaced.")]
    public static CallToolResult WriteFpbProcess(
        DocumentStore store,
        [Description("Path of the .aml file to write. Prefer an absolute one; it has to lie inside a directory the server may write.")] string path,
        [Description("The process: its name, the path of the FPD library file (or the directory holding it), its states, its operators and its resources.")] FpbProcessSpec process,
        [Description("Render and check without writing anything, and report what would be written.")] bool preview = false,
        [Description("Replace the file if it already exists.")] bool overwrite = false)
    {
        return Guard(() =>
        {
            var outcome = FpbWriter.Write(store, path, process, preview, overwrite);
            var note = FpbCheck.Note(outcome.Model, FpbPack.Default());
            return Answer(FpbWriter.Summary(process) + Environment.NewLine + WriteText(outcome) +
                          (note is null ? "" : Environment.NewLine + note), new WriteResultInfo(
                outcome.WrittenTo, preview, Structured.Document(outcome.Model), outcome.Check));
        });
    }

    [McpServerTool(Name = "edit_aml_document", ReadOnly = false, Idempotent = false, Destructive = true, OpenWorld = false)]
    [Description("Changes an existing CAEX 3.0 document. You pass a list of operations, not XML: addElement, " +
                 "removeElement, renameElement, setClass, setRole, addLibraryClass, setAttribute, removeAttribute, " +
                 "addInterface, removeInterface, addLink, removeLink, setDescription, setVersion. They are applied in order and all or none: the " +
                 "first one that cannot be applied ends the call with its number and the reason, and the file is not " +
                 "touched. Everything the operations did not touch stays byte for byte as it was, and a document the " +
                 "server cannot reproduce exactly is refused rather than rewritten. The result is validated against " +
                 "the CAEX 3.0 schema and run through the reference check before it lands. The answer is a diff on " +
                 "the model, not on the XML. Call it with preview first and show the user that diff. Writing needs a " +
                 "directory the server was started with (--write); the document an editor has open is refused.")]
    public static CallToolResult EditAmlDocument(
        DocumentStore store,
        [Description("Path of the .aml file to change. It has to lie inside a directory the server may write.")] string path,
        [Description("The operations to apply, in order.")] IReadOnlyList<EditOperation> operations,
        [Description("Apply and check without writing anything, and report what would change.")] bool preview = false)
    {
        return Guard(() =>
        {
            var outcome = DocumentEditor.Edit(store, path, operations, preview);
            return Answer(EditText(outcome), new EditResultInfo(
                outcome.WrittenTo, preview, outcome.Applied, outcome.Diff,
                Structured.Document(outcome.Model), outcome.Check, outcome.Note));
        });
    }

    /// <summary>
    /// What an edit says: what it did, what changed on the model, and the check of the document
    /// afterwards. The diff comes before the overview, because the change is what was asked about.
    /// </summary>
    public static string EditText(DocumentEditor.EditOutcome outcome)
    {
        var sb = new StringBuilder(outcome.WrittenTo is null
            ? "Preview: nothing was written. This is what would change."
            : $"Edited: {outcome.WrittenTo}");
        sb.AppendLine();
        sb.AppendLine();
        foreach (var line in outcome.Applied) sb.AppendLine("  " + line);
        if (outcome.Note is { } note)
        {
            sb.AppendLine();
            sb.AppendLine(note);
        }
        sb.AppendLine();
        sb.AppendLine(outcome.Diff.Touched == 0 && outcome.Applied.Count > 0
            ? "Nothing of this shows up on the model: the operations above changed no element, " +
              "attribute, interface, link or class."
            : EditDiff.Text(outcome.Diff));
        sb.AppendLine();
        sb.Append(CheckText(outcome.Model));
        if (GuidelineNote(outcome.Model) is { } guidelines)
        {
            sb.AppendLine();
            sb.Append(guidelines);
        }
        return sb.ToString();
    }

    /// <summary>
    /// What a write says: where it went, then the overview and the check of the document, in
    /// the words the read side uses for a document that was already there.
    /// </summary>
    public static string WriteText(WriteOutcome outcome)
    {
        var sb = new StringBuilder(outcome.WrittenTo is null
            ? "Preview: nothing was written. This is the document that would be written."
            : $"Written: {outcome.WrittenTo}");
        sb.AppendLine();
        if (outcome.Note is { } note) sb.AppendLine(note);
        sb.AppendLine();
        sb.AppendLine(OpenDocumentText(outcome.Model));
        if (GuidelineNote(outcome.Model) is { } guidelines) sb.AppendLine(guidelines);
        sb.Append(CheckText(outcome.Model));
        return sb.ToString();
    }


    // ------------------------------------------------------------------ open

    public static string OpenDocumentText(DocumentStore store, string path) => OpenDocumentText(store.Open(path));

    public static string OpenDocumentText(AmlModel m)
    {
        var sb = new StringBuilder();

        sb.AppendLine(m.IsContainer
            ? $"Document: {Path.GetFileName(m.FilePath)}  (AMLX container, root document {m.RootPart}, CAEX {m.SchemaVersion}, {FormatSize(m.FileSize)})"
            : $"Document: {Path.GetFileName(m.FilePath)}  (CAEX {m.SchemaVersion}, {FormatSize(m.FileSize)})");
        sb.AppendLine($"Path: {m.FilePath}");

        if (m.IsContainer)
        {
            sb.AppendLine($"\nContainer parts ({m.ContainerParts.Count}):");
            foreach (var part in m.ContainerParts.Take(40))
                sb.AppendLine($"  {part.Path}  ({part.Role ?? "no declared role"}, {FormatSize(part.Size)})");
            if (m.ContainerParts.Count > 40) sb.AppendLine($"  ... {m.ContainerParts.Count - 40} more");
            var other = m.ContainerParts.Count(p => !p.Path.EndsWith(".aml", StringComparison.OrdinalIgnoreCase));
            if (other > 0)
                sb.AppendLine($"  {other} part(s) are not AutomationML (e.g. geometry, logic, documents); their content is not read.");
        }

        if (m.ExternalRefs.Count > 0)
        {
            sb.AppendLine($"\nExternal references ({m.ExternalRefs.Count}):");
            foreach (var r in m.ExternalRefs)
            {
                var state = !r.Loaded ? "NOT loaded: " + r.Problem
                    : r.OutsideContainer ? "loaded from disk, NOT from the container"
                    : m.IsContainer ? "loaded from the container"
                    : "loaded";
                sb.AppendLine($"  {r.Alias} -> {r.Path}  [{state}]");
            }
        }

        var local = m.Classes.Values.Where(c => !c.External).GroupBy(c => c.Library).ToList();
        var external = m.Classes.Values.Where(c => c.External).GroupBy(c => c.Library).ToList();
        sb.AppendLine($"\nClass libraries: {local.Count} embedded, {external.Count} from external files");
        foreach (var g in local.Concat(external))
            sb.AppendLine($"  {g.Key}: {g.Count()} classes{(g.First().External ? " (external)" : "")}");

        sb.AppendLine($"\nInstance hierarchies ({m.Hierarchies.Count}):");
        foreach (var ih in m.Hierarchies)
        {
            var elements = ih.Descendants(C + "InternalElement").ToList();
            var mirrors = elements.Count(e => m.MirrorReferenceOf(e) is not null);
            var groups = elements.GroupBy(e => ShortClass(m.ClassOf(e)) is { Length: > 0 } s ? s : "(no class)")
                .OrderByDescending(g => g.Count()).ToList();
            var byClass = groups.Take(6).Select(g => $"{g.Key} {g.Count()}").ToList();
            // The list is cut to keep the overview readable; say so rather than let a
            // reader take the six for all of them.
            if (groups.Count > byClass.Count)
                byClass.Add($"... {groups.Count - byClass.Count} more class(es), ask list_classes");
            sb.AppendLine($"  {NameOf(ih)}: {elements.Count} elements{(mirrors > 0 ? $", {mirrors} of them mirrors" : "")}  [{string.Join(", ", byClass)}]");
            if (DescriptionOf(ih) is { } d) sb.AppendLine($"    {Shorten(d, 160)}");
        }

        var crossLinks = m.Links.Count(l => l.CrossHierarchy);
        var unresolvedLinks = m.Links.Count(l => !l.Resolved);
        // Class libraries carry links of their own, inside the templates. Counting those
        // with the links of the plant would overstate how connected the plant is.
        var inTemplates = m.Links.Count(l => IsInClassLibrary(l.Link));
        var resolvedRefs = m.Refs.Where(r => r.Resolved).ToList();
        var crossRefs = resolvedRefs.Count(r => HierarchyNameOf(r.Source) != HierarchyNameOf(r.Target));
        sb.AppendLine($"\nInternalLinks: {m.Links.Count} total, {crossLinks} across hierarchies, {unresolvedLinks} unresolved"
                      + (inTemplates > 0 ? $"  ({inTemplates} of them inside class library templates)" : ""));
        sb.AppendLine($"References (refObj family and similar): {resolvedRefs.Count} resolved ({crossRefs} across hierarchies), {m.Refs.Count - resolvedRefs.Count} dangling");

        var crossPairs = m.Links.Where(l => l.CrossHierarchy).Select(l => (l.HierarchyA!, l.HierarchyB!, "link"))
            .Concat(resolvedRefs.Where(r => HierarchyNameOf(r.Source) != HierarchyNameOf(r.Target))
                .Select(r => (HierarchyNameOf(r.Source)!, HierarchyNameOf(r.Target)!, "reference")))
            .Concat(m.Root.Descendants(C + "InternalElement")
                .Select(e => (Mirror: e, Master: m.MirrorMasterOf(e)))
                .Where(x => x.Master is not null && HierarchyNameOf(x.Mirror) != HierarchyNameOf(x.Master))
                .Select(x => (HierarchyNameOf(x.Mirror)!, HierarchyNameOf(x.Master)!, "mirror")))
            .GroupBy(p => (Order(p.Item1, p.Item2), p.Item3))
            .ToList();
        if (crossPairs.Count > 0)
        {
            sb.AppendLine("\nHow the hierarchies connect:");
            foreach (var g in crossPairs)
                sb.AppendLine($"  {g.Key.Item1.Item1} <-> {g.Key.Item1.Item2}: {g.Count()} {g.Key.Item2}(s)");
        }

        if (m.DuplicateIds.Count > 0)
            sb.AppendLine($"\nWarning: {m.DuplicateIds.Count} duplicate IDs in the document.");

        sb.AppendLine("\nNext: get_tree for structure, find_elements to search, get_element for details, get_neighbors / find_path to follow connections.");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ tree

    public static string FindElementsText(DocumentStore store, string? query = null, string? classContains = null,
        string? roleContains = null, string? hierarchy = null, int limit = 30, string? document = null) =>
        FindElementsText(store.Get(document), query, classContains, roleContains, hierarchy, limit);

    public static string FindElementsText(AmlModel m, string? query = null, string? classContains = null,
        string? roleContains = null, string? hierarchy = null, int limit = 30)
    {
        limit = Math.Clamp(limit, 1, 200);
        var q = query?.Trim() ?? "";

        var hits = m.Root.Descendants(C + "InternalElement").Where(e =>
        {
            if (!string.IsNullOrWhiteSpace(hierarchy) && !string.Equals(HierarchyNameOf(e), hierarchy, StringComparison.OrdinalIgnoreCase)) return false;
            var cls = m.ClassOf(e) ?? "";
            if (!string.IsNullOrWhiteSpace(classContains) && !MatchesWithInheritance(m, cls, classContains)) return false;
            var roles = RolesOf(e).ToList();
            if (!string.IsNullOrWhiteSpace(roleContains) && !roles.Any(r => MatchesWithInheritance(m, r, roleContains))) return false;
            if (q.Length == 0) return true;
            return NameOf(e).Contains(q, StringComparison.OrdinalIgnoreCase)
                   || (DescriptionOf(e)?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
                   || IdOf(e).Contains(q, StringComparison.OrdinalIgnoreCase)
                   || cls.Contains(q, StringComparison.OrdinalIgnoreCase)
                   || roles.Any(r => r.Contains(q, StringComparison.OrdinalIgnoreCase));
        }).ToList();

        // A class template is not an element of the plant. Searching the libraries along
        // with the hierarchies buried 694 real elements under 9086 templates.
        var inHierarchies = hits.Where(e => !IsInClassLibrary(e)).ToList();
        var templates = hits.Count - inHierarchies.Count;
        var alsoInLibraries = templates == 0 ? "" :
            $"{templates} further match(es) are templates inside class libraries; ask list_classes or get_class for those.\n";

        if (inHierarchies.Count == 0) return "No matching elements.\n" + alsoInLibraries;
        var sb = new StringBuilder($"{inHierarchies.Count} match(es){(inHierarchies.Count > limit ? $", showing {limit}" : "")}:\n");
        foreach (var e in inHierarchies.Take(limit))
            sb.AppendLine($"  {PathOf(e)}  [{ShortClass(m.ClassOf(e))}]{(m.MirrorReferenceOf(e) is not null ? "  (mirror)" : "")}  id={IdOf(e)}");
        return sb + alsoInLibraries;
    }

    // ------------------------------------------------------------------ element

    public static string ElementCard(DocumentStore store, string element, bool includeLayout = false, string? document = null) =>
        ElementCard(store.Get(document), element, includeLayout);

    public static string ElementCard(AmlModel m, string element, bool includeLayout = false)
    {
        var e = m.ResolveElement(element);
        var sb = new StringBuilder();

        // An interface ID resolves to its owner. Say so, or the answer looks like the
        // wrong object, and show what the interface itself carries.
        var asked = m.ById.GetValueOrDefault(NormId(element.Trim()));
        var askedInterface = asked?.Name.LocalName == "ExternalInterface" ? asked : null;

        sb.AppendLine($"{NameOf(e)}  ({e.Name.LocalName})");
        sb.AppendLine($"  id: {IdOf(e)}");
        sb.AppendLine($"  path: {DisplayPathOf(e)}");
        sb.AppendLine(IsInClassLibrary(e)
            ? "  this is a template inside a class library, not an element of a hierarchy"
            : $"  hierarchy: {HierarchyNameOf(e)}");
        if (m.ElementsByDuplicateId.GetValueOrDefault(NormId(IdOf(e))) is { Count: > 1 } sameId)
            sb.AppendLine($"  note: {sameId.Count} elements carry this ID. This card is about {DisplayPathOf(sameId[0])}; " +
                          $"the others are {string.Join(", ", sameId.Skip(1).Select(DisplayPathOf))} and cannot be addressed by ID");

        if (askedInterface is not null)
        {
            sb.AppendLine($"  the ID names the interface {NameOf(askedInterface)} [{InterfaceClassLabel(m, askedInterface)}] " +
                          "of this element; this card is about the element that owns it");
            var own = new List<string>();
            var hiddenOnInterface = 0;
            CollectAttributes(m, askedInterface, "", includeLayout, own, ref hiddenOnInterface);
            if (own.Count > 0)
            {
                sb.AppendLine($"  attributes of the interface {NameOf(askedInterface)}:");
                foreach (var line in own.Take(30)) sb.AppendLine("    " + line);
                if (own.Count > 30) sb.AppendLine($"    ... {own.Count - 30} more");
            }
        }

        if (m.MirrorReferenceOf(e) is { } masterId)
        {
            var master = m.MirrorMasterOf(e);
            sb.AppendLine(master is null
                ? $"  mirror of: {masterId}  (master NOT found in the document)"
                : $"  mirror of: {PathOf(master)}  id={IdOf(master)}  [{HierarchyNameOf(master)}]  (a mirror represents the master object; ask get_element for the master's full data)");
        }

        if (m.ClassOf(e) is { } suc)
        {
            var info = m.ResolveClass(suc);
            sb.AppendLine($"  class: {suc}{(info is null ? "  (NOT resolved)" : "")}");
            if (info is not null && DescriptionOf(info.Element) is { } cd) sb.AppendLine($"    class meaning: {Shorten(cd, 220)}");
        }
        foreach (var role in RolesOf(e))
            sb.AppendLine($"  role: {role}{(m.ResolveClass(role) is null ? "  (NOT resolved)" : "")}");
        if (DescriptionOf(e) is { } d) sb.AppendLine($"  description: {Shorten(d, 400)}");

        var lines = new List<string>();
        var hiddenLayout = 0;
        CollectAttributes(m, e, "", includeLayout, lines, ref hiddenLayout);
        if (lines.Count > 0)
        {
            sb.AppendLine("  attributes:");
            foreach (var line in lines.Take(60)) sb.AppendLine("    " + line);
            if (lines.Count > 60) sb.AppendLine($"    ... {lines.Count - 60} more");
        }
        if (hiddenLayout > 0) sb.AppendLine($"  ({hiddenLayout} layout attribute group(s) hidden, use includeLayout=true)");

        AppendInherited(sb, m, e, includeLayout);

        var interfaces = e.Elements(C + "ExternalInterface").ToList();
        if (interfaces.Count > 0)
        {
            sb.AppendLine("  interfaces:");
            foreach (var i in interfaces.Take(40))
                sb.AppendLine($"    {NameOf(i)}  [{InterfaceClassLabel(m, i)}]  id={IdOf(i)}");
            if (interfaces.Count > 40) sb.AppendLine($"    ... {interfaces.Count - 40} more");
        }

        var children = e.Elements(C + "InternalElement").ToList();
        if (children.Count > 0)
        {
            sb.AppendLine($"  children ({children.Count}):");
            foreach (var c in children.Take(30)) sb.AppendLine($"    {NameOf(c)}  [{ShortClass(m.ClassOf(c))}]  id={IdOf(c)}");
            if (children.Count > 30) sb.AppendLine($"    ... {children.Count - 30} more");
        }

        var connections = m.EdgesOf(e, includeContainment: false).ToList();
        // A link whose two sides belong to this element has no partner to list, but it
        // is in the document and used to disappear entirely.
        var selfLinks = m.Links.Where(l => l.OwnerA is not null && l.OwnerA == l.OwnerB && l.OwnerA == e).ToList();
        if (connections.Count > 0)
        {
            sb.AppendLine($"  connections ({connections.Count}):");
            foreach (var c in connections.Take(60)) sb.AppendLine("    " + FormatEdge(m, e, c));
            if (connections.Count > 60) sb.AppendLine($"    ... {connections.Count - 60} more");
        }
        else if (selfLinks.Count == 0)
        {
            sb.AppendLine("  connections: none");
        }
        foreach (var l in selfLinks)
            sb.AppendLine($"  link {l.Name} runs between two interfaces of this element: {NameOf(l.InterfaceA)} -> {NameOf(l.InterfaceB)}");

        foreach (var r in m.Refs.Where(r => !r.Resolved && AnchorOf(r.Source) == e))
            sb.AppendLine($"  dangling reference: {r.AttributePath} = {r.Value}");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ neighbours

    public static string FindPathText(DocumentStore store, string from, string to,
        bool includeContainment = true, int maxSteps = 12, string? document = null) =>
        FindPathText(store.Get(document), from, to, includeContainment, maxSteps);

    public static string FindPathText(AmlModel m, string from, string to, bool includeContainment = true, int maxSteps = 12)
    {
        var source = m.ResolveElement(from);
        var target = m.ResolveElement(to);
        maxSteps = Math.Clamp(maxSteps, 1, 20);
        if (source == target) return "Start and target are the same element.";

        var previous = new Dictionary<XElement, (XElement From, Edge Edge)>();
        var queue = new Queue<(XElement Node, int Steps)>();
        queue.Enqueue((source, 0));
        var visited = new HashSet<XElement> { source };

        while (queue.Count > 0)
        {
            var (node, steps) = queue.Dequeue();
            if (node == target) break;
            if (steps >= maxSteps) continue;
            foreach (var edge in m.EdgesOf(node, includeContainment))
            {
                if (!visited.Add(edge.Target)) continue;
                previous[edge.Target] = (node, edge);
                queue.Enqueue((edge.Target, steps + 1));
            }
        }

        if (!previous.ContainsKey(target))
            return $"No connection within {maxSteps} steps between {PathOf(source)} and {PathOf(target)}" +
                   (includeContainment ? "." : " without containment steps. Try includeContainment=true.");

        var chain = new List<(XElement From, Edge Edge)>();
        for (var cur = target; cur != source; cur = previous[cur].From) chain.Add(previous[cur]);
        chain.Reverse();

        var sb = new StringBuilder($"Path with {chain.Count} step(s):\n");
        sb.AppendLine($"  {PathOf(source)}  [{HierarchyNameOf(source)}]{IdSuffix(source)}");
        foreach (var (_, edge) in chain)
            sb.AppendLine($"    {EdgeVerb(edge)}  {PathOf(edge.Target)}  [{HierarchyNameOf(edge.Target)}]{IdSuffix(edge.Target)}");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ classes

    public static string ClassCard(DocumentStore store, string classPath, string? document = null) =>
        ClassCard(store.Get(document), classPath);

    public static string ClassCard(AmlModel m, string classPath)
    {
        var exact = m.ResolveClass(classPath);
        var matches = exact is not null
            ? new List<ClassInfo> { exact }
            : m.Classes.Values
                .Where(c => c.PlainPath.EndsWith("/" + classPath.Trim(), StringComparison.OrdinalIgnoreCase))
                .GroupBy(c => c.PlainPath).Select(g => g.OrderBy(c => c.External).First()).ToList();

        if (matches.Count == 0)
            throw new McpException($"Class '{classPath}' not found. Use list_classes to browse.");
        if (matches.Count > 4)
            throw new McpException($"'{classPath}' matches {matches.Count} classes, give a full path:" + Environment.NewLine +
                                   string.Join(Environment.NewLine, matches.Select(c => "  " + c.Key)));

        var sb = new StringBuilder();
        if (matches.Count > 1)
        {
            sb.AppendLine($"'{classPath}' names {matches.Count} classes (e.g. a role and a system unit class):");
            sb.AppendLine();
        }
        foreach (var info in matches) AppendClassCard(sb, m, info);
        return sb.ToString();
    }

    public static string CheckText(DocumentStore store, string? document = null) => CheckText(store.Get(document));

    public static string CheckText(AmlModel m)
    {
        var sb = new StringBuilder($"Reference check for {Path.GetFileName(m.FilePath)}\n");
        var problems = 0;

        // Mirror objects carry an ID instead of a class path and are checked separately.
        var unresolvedClasses = ClassReferences(m)
            .Where(x => m.ResolveClass(x.Value, x.Element) is null)
            .GroupBy(x => x.Value).ToList();

        // Class paths that fail only because their library file is missing are
        // reported under that library, not as separate problems.
        var missingAliases = m.ExternalRefs.Where(r => !r.Loaded).Select(r => r.Alias).ToHashSet();
        foreach (var r in m.ExternalRefs.Where(r => !r.Loaded))
        {
            var affected = unresolvedClasses.Where(g => g.Key.StartsWith(r.Alias + "@", StringComparison.Ordinal)).ToList();
            if (r.Remote)
            {
                sb.AppendLine($"  note: remote library not downloaded: {r.Alias} -> {r.Path}");
                if (affected.Count > 0)
                    sb.AppendLine($"    {affected.Count} class path(s) used {affected.Sum(g => g.Count())}x from it are not checked; put a copy next to the document to check them");
                continue;
            }
            problems++;
            sb.AppendLine($"  external library not loaded: {r.Alias} -> {r.Path} ({r.Problem})");
            if (affected.Count > 0)
                sb.AppendLine($"    consequence: {affected.Count} class path(s) used {affected.Sum(g => g.Count())}x cannot be resolved, e.g. {affected[0].Key}");
        }

        foreach (var r in m.ExternalRefs.Where(r => r.Loaded && r.Remote))
            sb.AppendLine($"  note: remote library {r.Alias} -> {r.Path} was read from the local copy {r.ResolvedFile}");

        foreach (var r in m.NestedLibraryProblems)
        {
            if (r.Remote)
            {
                sb.AppendLine($"  note: an external library refers to a remote library that was not downloaded: {r.Alias} -> {r.Path}");
                continue;
            }
            problems++;
            sb.AppendLine($"  library of an external library not loaded: {r.Alias} -> {r.Path} ({r.Problem})");
        }

        foreach (var r in m.ExternalRefs.Where(r => r.OutsideContainer))
            sb.AppendLine($"  note: {r.Alias} -> {r.Path} is not inside the container and was loaded from disk next to it; " +
                          "the container is not self-contained and will break when passed on alone");

        foreach (var g in unresolvedClasses.Where(g => !missingAliases.Any(a => g.Key.StartsWith(a + "@", StringComparison.Ordinal))))
        {
            problems++;
            sb.AppendLine($"  unresolved class path: {g.Key}  (used {g.Count()}x, e.g. by {DisplayPathOf(g.First().Element)})");
        }

        // An alias that does not carry the class is a modelling error, even where the
        // plain path happens to match another library of the same name.
        foreach (var g in ClassReferences(m).GroupBy(x => x.Value))
        {
            if (m.ResolvedPastItsAlias(g.Key) is not { } match) continue;
            problems++;
            var alias = SplitClassPath(g.Key).Alias!;
            sb.AppendLine($"  alias does not carry the class: {g.Key}  (used {g.Count()}x, e.g. by " +
                          $"{DisplayPathOf(g.First().Element)}); the library behind {alias} has no {match.PlainPath}, " +
                          $"so {match.Key} from {match.Library} was read instead");
        }

        foreach (var dm in m.DanglingMirrors)
        {
            problems++;
            sb.AppendLine(m.ClassByName(dm.MasterId) is { } likely
                ? $"  class path without library: {PathOf(dm.Mirror)} refers to {dm.MasterId}, which is neither an ID in this " +
                  $"document nor a full class path. Did you mean {likely.Key}?"
                : $"  mirror without master: {PathOf(dm.Mirror)} refers to {dm.MasterId}, which is not in the document");
        }

        foreach (var l in m.Links.Where(l => !l.Resolved))
        {
            problems++;
            sb.AppendLine($"  link without partner: {l.Name} A={(l.InterfaceA is null ? "missing " + l.SideA : "ok")} B={(l.InterfaceB is null ? "missing " + l.SideB : "ok")}");
        }

        foreach (var r in m.Refs.Where(r => !r.Resolved))
        {
            problems++;
            sb.AppendLine($"  dangling reference: {PathOf(r.Source)}.{r.AttributePath} = {r.Value}");
        }

        foreach (var id in m.DuplicateIds.Distinct())
        {
            problems++;
            var all = m.ElementsByDuplicateId.GetValueOrDefault(NormId(id)) ?? new List<XElement>();
            sb.AppendLine($"  duplicate ID: {id}" + (all.Count == 0
                ? ""
                : $"  ({string.Join(", ", all.Select(DisplayPathOf))}; answers about this ID are about {DisplayPathOf(all[0])})"));
        }

        foreach (var id in m.CaseVariantIds.Distinct())
            sb.AppendLine($"  note: {id} appears with different letter case; both are treated as the same object");

        var shared = m.Links.Where(l => l.Resolved)
            .SelectMany(l => new[] { l.InterfaceA!, l.InterfaceB! })
            .GroupBy(i => i).Where(g => g.Count() > 1).ToList();
        foreach (var g in shared)
            sb.AppendLine($"  note: interface {DisplayPathOf(g.Key)} is used by {g.Count()} links");

        sb.AppendLine(problems == 0 ? "  no problems found" : $"  {problems} problem(s)");
        sb.AppendLine($"  checked: {m.Classes.Count} library classes, {m.Links.Count} links, {m.Refs.Count} references, {m.ById.Count} IDs");
        return sb.ToString();
    }

    // ------------------------------------------------------------------ formatting helpers

    /// <summary>Every class reference of the document, without the mirror slots.</summary>
    private static IEnumerable<(XElement Element, string Attribute, string Value)> ClassReferences(AmlModel m) =>
        m.Root.Descendants()
            .SelectMany(e => ClassReferenceAttributes.Select(a => (Element: e, Attribute: a, Value: (string?)e.Attribute(a))))
            .Where(x => !string.IsNullOrWhiteSpace(x.Value))
            .Where(x => !IsMirrorSlot(x.Element, x.Attribute))
            .Select(x => (x.Element, x.Attribute, Value: x.Value!));

    /// <summary>The slot that holds either a mirror's master ID or a class name without its
    /// library. Both are checked separately from the class paths.</summary>
    private static bool IsMirrorSlot(XElement element, string attribute) =>
        BaseReferenceWithoutPath(element) is not null &&
        ((attribute == "RefBaseSystemUnitPath" && element.Name.LocalName == "InternalElement") ||
         (attribute == "RefBaseClassPath" && element.Name.LocalName == "ExternalInterface"));

    private static void AppendClassCard(StringBuilder sb, AmlModel m, ClassInfo info)
    {
        var cls = info.Element;
        sb.AppendLine($"{info.Key}  ({info.Kind})");
        sb.AppendLine($"  library: {info.Library}{(info.External ? $"  (external file {Path.GetFileName(info.SourceFile)})" : "")}");
        if (DescriptionOf(cls) is { } d) sb.AppendLine($"  description: {Shorten(d, 600)}");

        var baseRef = (string?)cls.Attribute("RefBaseClassPath");
        if (!string.IsNullOrWhiteSpace(baseRef))
        {
            var chain = m.ClassChain(baseRef).ToList();
            var labels = chain.Select(c => c.Key).ToList();
            var unresolvedTail = chain.Count == 0 ? baseRef : (string?)chain[^1].Element.Attribute("RefBaseClassPath");
            if (!string.IsNullOrWhiteSpace(unresolvedTail)) labels.Add(unresolvedTail + " (NOT resolved)");
            sb.AppendLine($"  inherits from: {string.Join("  ->  ", labels)}");
        }

        var attributeLines = new List<string>();
        var hidden = 0;
        CollectAttributes(m, cls, "", includeLayout: false, attributeLines, ref hidden);
        if (attributeLines.Count > 0)
        {
            sb.AppendLine("  attributes:");
            foreach (var line in attributeLines.Take(50)) sb.AppendLine("    " + line);
            if (attributeLines.Count > 50) sb.AppendLine($"    ... {attributeLines.Count - 50} more");
        }
        if (hidden > 0) sb.AppendLine($"  ({hidden} layout attribute group(s) not shown)");
        AppendInherited(sb, m, cls, includeLayout: false);

        foreach (var i in cls.Elements(C + "ExternalInterface"))
            sb.AppendLine($"  interface: {NameOf(i)} [{(string?)i.Attribute("RefBaseClassPath")}]");
        foreach (var r in cls.Elements(C + "SupportedRoleClass"))
            sb.AppendLine($"  supported role: {(string?)r.Attribute("RefRoleClassPath")}");

        var subclasses = m.Classes.Values
            .Where(c => m.ResolveClass((string?)c.Element.Attribute("RefBaseClassPath"))?.Element == cls)
            .Select(c => c.PlainPath).Distinct().ToList();
        if (subclasses.Count > 0)
            sb.AppendLine($"  subclasses: {string.Join(", ", subclasses.Take(20))}"
                          + (subclasses.Count > 20 ? $", ... {subclasses.Count - 20} more" : ""));

        var (byElements, byClasses) = m.UsersOf(cls);
        sb.AppendLine($"  used by {byElements} element(s) in this document"
                      + (byClasses > 0 ? $", and by {byClasses} class(es) in the libraries" : ""));
        sb.AppendLine();
    }

    private static void AppendInherited(StringBuilder sb, AmlModel m, XElement element, bool includeLayout)
    {
        var inherited = m.InheritedAttributes(element, includeLayout)
            .Where(a => ValueOf(a.Attribute) is not null || !a.Attribute.Elements(C + "Attribute").Any())
            .ToList();
        if (inherited.Count == 0) return;

        sb.AppendLine("  inherited from the class (not set on the element itself):");
        foreach (var a in inherited.Take(40))
        {
            var value = ValueOf(a.Attribute);
            var unit = (string?)a.Attribute.Attribute("Unit");
            var shown = value is null ? "(no value)" : $"= {Shorten(value, 120)}{(string.IsNullOrEmpty(unit) ? "" : " " + unit)}";
            sb.AppendLine($"    {a.Path} {shown}  (from {a.ClassKey})");
        }
        if (inherited.Count > 40) sb.AppendLine($"    ... {inherited.Count - 40} more");
    }

    private static void CollectAttributes(AmlModel model, XElement owner, string prefix, bool includeLayout, List<string> lines, ref int hiddenLayout)
    {
        foreach (var attribute in owner.Elements(C + "Attribute"))
        {
            if (!includeLayout && model.IsPresentationAttribute(attribute))
            {
                hiddenLayout++;
                continue;
            }
            var path = prefix.Length == 0 ? NameOf(attribute) : prefix + "/" + NameOf(attribute);
            var value = (string?)attribute.Element(C + "Value");
            var defaultValue = (string?)attribute.Element(C + "DefaultValue");
            var unit = (string?)attribute.Attribute("Unit");
            if (value is not null)
                lines.Add($"{path} = {Shorten(value, 160)}{(string.IsNullOrEmpty(unit) ? "" : " " + unit)}");
            else if (defaultValue is not null)
                lines.Add($"{path} = {Shorten(defaultValue, 160)}{(string.IsNullOrEmpty(unit) ? "" : " " + unit)} (default)");
            else if (!attribute.Elements(C + "Attribute").Any())
                lines.Add($"{path} (no value)");
            CollectAttributes(model, attribute, path, includeLayout, lines, ref hiddenLayout);
        }
    }

    private static bool MatchesWithInheritance(AmlModel m, string classReference, string text)
    {
        if (classReference.Contains(text, StringComparison.OrdinalIgnoreCase)) return true;
        return m.ClassChain(classReference).Any(c => c.Key.Contains(text, StringComparison.OrdinalIgnoreCase)
                                                  || c.PlainPath.Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>CAEX 2.15 leaves an InstanceHierarchy without an ID; an empty "id=" says nothing.</summary>
    private static string IdSuffix(XElement e) => IdOf(e) is { Length: > 0 } id ? $"  id={id}" : "";

    private static string InterfaceClassLabel(AmlModel m, XElement @interface)
    {
        var master = m.MirrorMasterOf(@interface);
        if (master is not null) return $"mirror of {PathOf(master)}";
        var label = ShortClass((string?)@interface.Attribute("RefBaseClassPath"));
        if (label.Length > 0) return label;
        // An interface class belongs in RefBaseClassPath. Some tools write the other one.
        return (string?)@interface.Attribute("RefBaseSystemUnitPath") is { Length: > 0 } wrong
            ? $"no interface class; RefBaseSystemUnitPath={wrong} is the wrong attribute for an interface"
            : "no interface class";
    }

    private static string FormatEdge(AmlModel m, XElement from, Edge edge)
    {
        var there = HierarchyNameOf(edge.Target);
        var here = HierarchyNameOf(from);
        // Named in full, because at the second hop "from" is no longer the element asked about.
        var crossMarker = there != here ? $"  [crosses from {here} to {there}]" : "";
        return $"{EdgeVerb(edge)}  {PathOf(edge.Target)}  [{ShortClass(m.ClassOf(edge.Target))}]  id={IdOf(edge.Target)}{crossMarker}";
    }

    private static string EdgeVerb(Edge edge) => edge.Kind switch
    {
        "link" => $"--link {edge.Detail}-->",
        "reference" => $"--{edge.Detail}-->",
        "referenced-by" => $"<--{edge.Detail}--",
        "mirror-of" => edge.Detail.Length > 0 ? $"--mirror of (interface {edge.Detail})-->" : "--mirror of-->",
        "mirrored-by" => edge.Detail.Length > 0 ? $"<--mirrored by (interface {edge.Detail})--" : "<--mirrored by--",
        "parent" => "--contained in-->",
        "child" => "--contains-->",
        _ => $"--{edge.Kind}-->"
    };

    private static (string, string) Order(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024} KB",
        _ => $"{bytes / (1024 * 1024.0):0.0} MB"
    };

    private static string Shorten(string text, int max)
    {
        var flat = string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return flat.Length <= max ? flat : flat[..max] + "...";
    }
}
