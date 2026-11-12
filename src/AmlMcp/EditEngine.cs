using System.Xml.Linq;
using ModelContextProtocol;

namespace AmlMcp;

/// <summary>
/// Applies a batch of <see cref="EditOperation"/> to a loaded document. Three rules carry the
/// whole class. It works on a clone, so a refusal cannot leave the caller holding a half-changed
/// tree. It rebuilds the read model after every operation, so the second operation of a batch sees
/// what the first one did, which is how a model writes them. And it refuses with the number of the
/// operation that failed, because a batch of eight is useless to debug otherwise.
///
/// What it does not do: decide whether the result is a valid document. The schema and the reference
/// check do that, after the batch, exactly as when a document is written from nothing.
/// </summary>
public static class EditEngine
{
    public sealed record Applied(XElement Root, IReadOnlyList<string> Lines);

    private static XNamespace C => AmlModel.C;

    private static readonly string[] ClassKinds = ["RoleClass", "InterfaceClass", "SystemUnitClass", "AttributeType"];

    /// <summary>
    /// The order the CAEX schema fixes for the children of an element. A new child goes in at its
    /// place rather than at the end, where the schema would reject it.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, int> Order = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["Description"] = 1, ["Version"] = 2, ["Revision"] = 3, ["Copyright"] = 4, ["AdditionalInformation"] = 5,
        ["SourceObjectInformation"] = 6,
        ["DefaultValue"] = 7, ["Value"] = 8, ["RefSemantic"] = 9, ["Constraint"] = 10,
        ["Attribute"] = 11, ["ExternalInterface"] = 12, ["InternalElement"] = 13,
        ["SupportedRoleClass"] = 14, ["InternalLink"] = 15, ["RoleRequirements"] = 16,
        ["RoleClass"] = 17, ["InterfaceClass"] = 17, ["SystemUnitClass"] = 17, ["AttributeType"] = 17,
        ["MappingObject"] = 18,
    };

    public static Applied Apply(XElement root, string path, IReadOnlyList<EditOperation> operations,
        ServerOptions? options = null)
    {
        if (operations.Count == 0)
            throw new McpException("There is nothing to do: name at least one operation.");

        var faults = new List<string>();
        for (var i = 0; i < operations.Count; i++)
            foreach (var fault in operations[i].Faults())
                faults.Add($"operation {i + 1}: {fault}");
        if (faults.Count > 0)
            throw new McpException("This batch was not applied:" + Environment.NewLine +
                                   string.Join(Environment.NewLine, faults.Select(f => "  " + f)));

        var working = new XElement(root);
        var lines = new List<string>();
        for (var i = 0; i < operations.Count; i++)
        {
            var model = AmlModel.FromTree(working, path, options);
            lines.Add(One(model, working, operations[i], i + 1));
        }

        return new Applied(working, lines);
    }

    private static string One(AmlModel model, XElement root, EditOperation op, int index) => op.Op switch
    {
        "addElement" => AddElement(model, root, op, index),
        "removeElement" => RemoveElement(model, root, op, index),
        "renameElement" => RenameElement(model, root, op, index),
        "setClass" => SetClass(model, root, op, index),
        "setRole" => SetRole(model, root, op, index),
        "addLibraryClass" => AddLibraryClass(root, op, index),
        "setAttribute" => SetAttribute(model, root, op, index),
        "removeAttribute" => RemoveAttribute(model, root, op, index),
        "addInterface" => AddInterface(model, root, op, index),
        "removeInterface" => RemoveInterface(model, root, op, index),
        "addLink" => AddLink(model, root, op, index),
        "removeLink" => RemoveLink(model, root, op, index),
        "setDescription" => SetInfo(model, root, op, index, "Description"),
        "setVersion" => SetInfo(model, root, op, index, "Version"),
        _ => throw Fail(op, index, "there is no such operation."),
    };

    // ------------------------------------------------------------------ the operations

    private static string AddElement(AmlModel model, XElement root, EditOperation op, int index)
    {
        var parent = Target(model, root, op.Parent!, op, index);
        if (parent.Elements(C + "InternalElement")
            .Any(e => string.Equals(AmlModel.NameOf(e), op.Name, StringComparison.OrdinalIgnoreCase)))
            throw Fail(op, index,
                $"'{AmlModel.NameOf(parent)}' already has an element called '{op.Name}'. Two of them would make " +
                "the path ambiguous, and every later operation on it would be refused.");

        var added = new XElement(C + "InternalElement",
            new XAttribute("Name", op.Name!),
            new XAttribute("ID", IdFor(parent, op.Name!, "element")));
        if (!string.IsNullOrWhiteSpace(op.Class))
            added.Add(new XAttribute("RefBaseSystemUnitPath", op.Class!));
        Insert(parent, added);
        return $"added element '{op.Name}' under {Where(parent)}, id {(string?)added.Attribute("ID")}";
    }

    private static string RemoveElement(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        if (target.Name == C + "InstanceHierarchy")
            throw Fail(op, index, "that is an instance hierarchy, not an element. Removing a whole view is not an edit this server makes.");
        var links = RemoveLinksTo(root, InterfaceIds(target));
        var name = AmlModel.NameOf(target);
        Drop(target);
        return links == 0
            ? $"removed element '{name}'"
            : $"removed element '{name}' and {links} link(s) that used its interfaces";
    }

    private static string RenameElement(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        var was = AmlModel.NameOf(target);
        target.SetAttributeValue("Name", op.Name!);
        return $"renamed '{was}' to '{op.Name}', id {AmlModel.IdOf(target)} unchanged";
    }

    private static string SetClass(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        target.SetAttributeValue("RefBaseSystemUnitPath", op.Class!);
        return $"'{AmlModel.NameOf(target)}' now points at the class {op.Class}";
    }

    private static string SetRole(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        var requirement = target.Elements(C + "RoleRequirements").FirstOrDefault();
        if (requirement is null)
        {
            requirement = new XElement(C + "RoleRequirements");
            Insert(target, requirement);
        }
        requirement.SetAttributeValue("RefBaseRoleClassPath", op.Role!);
        return $"'{AmlModel.NameOf(target)}' now requires the role {op.Role}";
    }

    private static string AddLibraryClass(XElement root, EditOperation op, int index)
    {
        var kind = ClassKinds.FirstOrDefault(k => string.Equals(k, op.Kind, StringComparison.OrdinalIgnoreCase))
            ?? throw Fail(op, index, $"'{op.Kind}' is no kind of class. The kinds are: {string.Join(", ", ClassKinds)}.");
        var library = root.Elements(C + kind + "Lib")
            .FirstOrDefault(l => string.Equals(AmlModel.NameOf(l), op.Library, StringComparison.OrdinalIgnoreCase))
            ?? throw Fail(op, index, $"there is no {kind}Lib called '{op.Library}' in this document.");

        var added = new XElement(C + kind,
            new XAttribute("Name", op.Name!),
            new XAttribute("ID", IdFor(library, op.Name!, kind)));
        if (kind == "AttributeType") added.Add(new XAttribute("AttributeDataType", "xs:string"));
        if (!string.IsNullOrWhiteSpace(op.Class))
            added.Add(new XAttribute(kind == "AttributeType" ? "RefAttributeType" : "RefBaseClassPath", op.Class!));
        Insert(library, added);
        return $"added {kind} '{op.Name}' to {op.Library}";
    }

    /// <summary>
    /// The Description or the Version of any CAEX object: a library, a class, an attribute type or
    /// an element. Both are what the library conventions ask for and what nothing else here could
    /// put into a document that already exists.
    /// </summary>
    private static string SetInfo(AmlModel model, XElement root, EditOperation op, int index, string field)
    {
        var subject = Subject(model, root, op, index);
        var existing = subject.Elements(C + field).FirstOrDefault();

        if (existing is not null)
        {
            existing.Value = op.Value!;
            return $"set the {field.ToLowerInvariant()} of '{AmlModel.NameOf(subject)}'";
        }

        Insert(subject, new XElement(C + field, op.Value!));
        return $"gave '{AmlModel.NameOf(subject)}' a {field.ToLowerInvariant()}";
    }

    /// <summary>
    /// What an operation works on when it may be more than an element: a library by its name, a
    /// class or attribute type by its path, or anything Target finds.
    /// </summary>
    private static XElement Subject(AmlModel model, XElement root, EditOperation op, int index)
    {
        var name = op.Target!.Trim();

        var library = root.Elements().FirstOrDefault(e =>
            GuidelineNames.LibraryKinds.Contains(e.Name.LocalName)
            && string.Equals(AmlModel.NameOf(e), name, StringComparison.OrdinalIgnoreCase));
        if (library is not null) return library;

        if (model.ResolveClass(name) is { } cls) return cls.Element;

        return Target(model, root, name, op, index);
    }

    private static string SetAttribute(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        var attribute = target.Elements(C + "Attribute")
            .FirstOrDefault(a => string.Equals(AmlModel.NameOf(a), op.Name, StringComparison.OrdinalIgnoreCase));
        var added = attribute is null;
        if (attribute is null)
        {
            attribute = new XElement(C + "Attribute", new XAttribute("Name", op.Name!));
            Insert(target, attribute);
        }
        if (op.Unit is not null) attribute.SetAttributeValue("Unit", op.Unit);
        if (op.Value is not null)
        {
            var value = attribute.Elements(C + "Value").FirstOrDefault();
            if (value is null) Insert(attribute, new XElement(C + "Value", op.Value));
            else value.Value = op.Value;
        }
        return $"{(added ? "added" : "changed")} attribute '{op.Name}' of '{AmlModel.NameOf(target)}'" +
               (op.Value is null ? "" : $" to {op.Value}");
    }

    private static string RemoveAttribute(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        var attribute = target.Elements(C + "Attribute")
            .FirstOrDefault(a => string.Equals(AmlModel.NameOf(a), op.Name, StringComparison.OrdinalIgnoreCase))
            ?? throw Fail(op, index, $"'{AmlModel.NameOf(target)}' has no attribute '{op.Name}'.");
        Drop(attribute);
        return $"removed attribute '{op.Name}' from '{AmlModel.NameOf(target)}'";
    }

    private static string AddInterface(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        var added = new XElement(C + "ExternalInterface",
            new XAttribute("Name", op.Name!),
            new XAttribute("ID", IdFor(target, op.Name!, "interface")));
        if (!string.IsNullOrWhiteSpace(op.Class))
            added.Add(new XAttribute("RefBaseClassPath", op.Class!));
        Insert(target, added);
        return $"added interface '{op.Name}' to '{AmlModel.NameOf(target)}'";
    }

    private static string RemoveInterface(AmlModel model, XElement root, EditOperation op, int index)
    {
        var target = Target(model, root, op.Target!, op, index);
        var @interface = target.Elements(C + "ExternalInterface")
            .FirstOrDefault(i => string.Equals(AmlModel.NameOf(i), op.Name, StringComparison.OrdinalIgnoreCase))
            ?? throw Fail(op, index, $"'{AmlModel.NameOf(target)}' has no interface '{op.Name}'.");
        var links = RemoveLinksTo(root, [AmlModel.IdOf(@interface)]);
        Drop(@interface);
        return links == 0
            ? $"removed interface '{op.Name}' from '{AmlModel.NameOf(target)}'"
            : $"removed interface '{op.Name}' from '{AmlModel.NameOf(target)}' and {links} link(s) that used it";
    }

    private static string AddLink(AmlModel model, XElement root, EditOperation op, int index)
    {
        var from = Interface(model, root, op.From!, op, index);
        var to = Interface(model, root, op.To!, op, index);

        // Where a link may sit: the schema gives InstanceHierarchy no InternalLink, so it goes into
        // the innermost element that holds both sides, and otherwise into the one side A belongs to.
        // The same rule the writer follows for a document it creates from nothing.
        var host = Host(from, to)
            ?? throw Fail(op, index, $"'{op.From}' belongs to no element, so a link has nowhere to sit.");

        var name = op.Name ?? $"{AmlModel.NameOf(from)}_to_{AmlModel.NameOf(to)}";
        var link = new XElement(C + "InternalLink",
            new XAttribute("Name", name),
            new XAttribute("ID", IdFor(host, name, "link")),
            new XAttribute("RefPartnerSideA", AmlModel.IdOf(from)),
            new XAttribute("RefPartnerSideB", AmlModel.IdOf(to)));
        Insert(host, link);
        return $"linked {op.From} to {op.To} as '{name}', in '{AmlModel.NameOf(host)}'";
    }

    private static string RemoveLink(AmlModel model, XElement root, EditOperation op, int index)
    {
        // By ID or name, because a link whose partner is gone cannot be named by its two sides,
        // and removing exactly those is the first repair this feature was built for.
        if (!string.IsNullOrWhiteSpace(op.Target))
        {
            var named = root.Descendants(C + "InternalLink").Where(l =>
                AmlModel.NormId(AmlModel.IdOf(l)) == AmlModel.NormId(op.Target!) ||
                string.Equals(AmlModel.NameOf(l), op.Target, StringComparison.OrdinalIgnoreCase)).ToList();
            if (named.Count == 0)
                throw Fail(op, index, $"there is no link '{op.Target}' in this document.");
            foreach (var link in named) Drop(link);
            return $"removed {named.Count} link(s) called '{op.Target}'";
        }

        var from = AmlModel.IdOf(Interface(model, root, op.From!, op, index));
        var to = AmlModel.IdOf(Interface(model, root, op.To!, op, index));
        var links = root.Descendants(C + "InternalLink").Where(l => Joins(l, from, to)).ToList();
        if (links.Count == 0)
            throw Fail(op, index, $"no link joins {op.From} and {op.To}.");
        foreach (var link in links) Drop(link);
        return $"removed {links.Count} link(s) between {op.From} and {op.To}";
    }

    // ------------------------------------------------------------------ helpers

    private static bool Joins(XElement link, string a, string b)
    {
        var sideA = AmlModel.NormId((string?)link.Attribute("RefPartnerSideA") ?? "");
        var sideB = AmlModel.NormId((string?)link.Attribute("RefPartnerSideB") ?? "");
        return (sideA == AmlModel.NormId(a) && sideB == AmlModel.NormId(b)) ||
               (sideA == AmlModel.NormId(b) && sideB == AmlModel.NormId(a));
    }

    private static int RemoveLinksTo(XElement root, IReadOnlyCollection<string> interfaceIds)
    {
        if (interfaceIds.Count == 0) return 0;
        var ids = interfaceIds.Select(AmlModel.NormId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var links = root.Descendants(C + "InternalLink").Where(l =>
            ids.Contains(AmlModel.NormId((string?)l.Attribute("RefPartnerSideA") ?? "")) ||
            ids.Contains(AmlModel.NormId((string?)l.Attribute("RefPartnerSideB") ?? ""))).ToList();
        foreach (var link in links) Drop(link);
        return links.Count;
    }

    private static List<string> InterfaceIds(XElement element) =>
        element.DescendantsAndSelf(C + "ExternalInterface").Select(AmlModel.IdOf)
            .Where(id => id.Length > 0).ToList();

    /// <summary>
    /// The element a link between two interfaces belongs in: the innermost InternalElement that
    /// contains both, or else the one side A hangs on. Never the instance hierarchy, which the
    /// schema gives no InternalLink.
    /// </summary>
    private static XElement? Host(XElement from, XElement to)
    {
        var owner = AmlModel.OwnerOf(from);
        var common = from.Ancestors(C + "InternalElement")
            .FirstOrDefault(a => to.Ancestors(C + "InternalElement").Contains(a));
        return common ?? owner;
    }

    /// <summary>An element, an instance hierarchy, or a refusal that names the operation.</summary>
    private static XElement Target(AmlModel model, XElement root, string query, EditOperation op, int index)
    {
        var hierarchy = root.Elements(C + "InstanceHierarchy")
            .FirstOrDefault(h => string.Equals(AmlModel.NameOf(h), query, StringComparison.OrdinalIgnoreCase));
        if (hierarchy is not null) return hierarchy;

        // Two elements may carry the same ID. The read side answers about the first of them; an
        // edit must not change the first of them, because the user cannot see which one that is.
        if (model.ElementsByDuplicateId.TryGetValue(AmlModel.NormId(query), out var twins) && twins.Count > 1)
            throw Fail(op, index,
                $"'{query}' is the ID of {twins.Count} elements, so it says nothing about which one to change:" +
                Environment.NewLine +
                string.Join(Environment.NewLine, twins.Take(15).Select(e => $"    {AmlModel.DisplayPathOf(e)}")) +
                Environment.NewLine + "  Give a path instead, or repair the duplicate IDs first.");

        try
        {
            return model.ResolveElement(query);
        }
        catch (McpException ex)
        {
            throw Fail(op, index, ex.Message);
        }
    }

    private static XElement Interface(AmlModel model, XElement root, string side, EditOperation op, int index)
    {
        var cut = side.LastIndexOf('/');
        if (cut <= 0)
            throw Fail(op, index, $"'{side}' names no interface. Write it as element/interface.");
        var owner = Target(model, root, side[..cut], op, index);
        var name = side[(cut + 1)..];
        return owner.Elements(C + "ExternalInterface")
            .FirstOrDefault(i => string.Equals(AmlModel.NameOf(i), name, StringComparison.OrdinalIgnoreCase))
            ?? throw Fail(op, index, $"'{AmlModel.NameOf(owner)}' has no interface '{name}'.");
    }

    private static string IdFor(XElement parent, string name, string kind) =>
        SpecIds.IdFor(SpecIds.KeyOf(AmlModel.DisplayPathOf(parent) + "/" + name, kind));

    private static McpException Fail(EditOperation op, int index, string message) =>
        new($"operation {index} ({op.Op}): {message} Nothing was written.");

    private static string Where(XElement node) =>
        node.Name == C + "InstanceHierarchy" ? $"the hierarchy '{AmlModel.NameOf(node)}'" : $"'{AmlModel.NameOf(node)}'";

    /// <summary>Removes a node and the indentation that was written for it.</summary>
    private static void Drop(XElement node)
    {
        if (node.PreviousNode is XText before && before.Value.Trim().Length == 0) before.Remove();
        node.Remove();
    }

    /// <summary>
    /// Adds a child at the place the schema gives it, with the indentation its siblings use, so a
    /// change reads as a change and not as a reflow.
    /// </summary>
    private static void Insert(XElement parent, XElement node)
    {
        var rank = Rank(node.Name.LocalName);
        var before = parent.Elements().FirstOrDefault(e => Rank(e.Name.LocalName) > rank);
        var indent = Indent(parent);

        if (before is not null)
        {
            // The existing indentation in front of the sibling now belongs to the new node, and
            // the new indentation carries the sibling. The other way round leaves a line of
            // spaces behind and glues the sibling to the node, and does it again on every edit.
            before.AddBeforeSelf(node, new XText(indent));
            return;
        }

        var last = parent.Elements().LastOrDefault();
        if (last is not null)
        {
            last.AddAfterSelf(new XText(indent), node);
            return;
        }

        // An empty element: give it a line of its own and close it on the parent's own indentation.
        var closing = parent.PreviousNode is XText own && own.Value.Contains('\n') ? own.Value : "\n";
        parent.Add(new XText(indent), node, new XText(closing));
    }

    private static int Rank(string localName) => Order.TryGetValue(localName, out var rank) ? rank : 50;

    private static string Indent(XElement parent)
    {
        if (parent.Elements().FirstOrDefault()?.PreviousNode is XText first && first.Value.Contains('\n'))
            return first.Value;
        var own = parent.PreviousNode is XText text && text.Value.Contains('\n') ? text.Value : "\n";
        return own + "  ";
    }
}
