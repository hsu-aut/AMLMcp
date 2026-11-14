using System.Globalization;
using System.Xml.Linq;

namespace AmlMcp;

public sealed record FpbBounds(double X, double Y, double Width, double Height);

/// <summary>
/// One validity limit of a characteristic, as FPB.js's AML importer hands it to its model checker:
/// the texts as the document holds them, "" for one that is missing. <paramref name="Characteristic"/>
/// is the position of the characteristic among those the importer reads, from 0; the short and long
/// name are those of its category.
/// </summary>
public sealed record FpbValidityLimit(int Characteristic, string ShortName, string LongName, string LimitType, string From, string To);

/// <summary>One object of a process description: a system limit, state, operator, resource or a process itself.</summary>
public sealed record FpbObject(
    XElement Element, string Part, string Id, string Name, string Path, FpbBounds? Bounds,
    string? UniqueIdent, string? ShortName, string? LongName, string? Version, string? Revision,
    string? RefObj, string? RefProcess)
{
    /// <summary>The validity limits of the object's characteristics, in document order.</summary>
    public IReadOnlyList<FpbValidityLimit> ValidityLimits { get; init; } = [];
}

/// <summary>A flow or usage between two objects, directed from source to target.</summary>
public sealed record FpbConnection(XElement Link, string Kind, FpbObject Source, FpbObject Target);

public sealed class FpbProcessView
{
    public FpbProcessView(FpbObject process) => Process = process;

    public FpbObject Process { get; }
    public IReadOnlyList<FpbObject> SystemLimits { get; internal set; } = Array.Empty<FpbObject>();
    public IReadOnlyList<FpbObject> States { get; internal set; } = Array.Empty<FpbObject>();
    public IReadOnlyList<FpbObject> Operators { get; internal set; } = Array.Empty<FpbObject>();
    public IReadOnlyList<FpbObject> Resources { get; internal set; } = Array.Empty<FpbObject>();
    public IReadOnlyList<FpbConnection> Flows { get; internal set; } = Array.Empty<FpbConnection>();
    public IReadOnlyList<FpbConnection> Usages { get; internal set; } = Array.Empty<FpbConnection>();

    /// <summary>
    /// The links in this process, or between its objects and those of a process, that were not read
    /// as a flow or a usage: an end that does not resolve, is on no object of a process, or has an
    /// interface class the pack does not know. No rule sees them.
    /// </summary>
    public IReadOnlyList<XElement> LinksNotRead { get; internal set; } = Array.Empty<XElement>();

    public FpbObject? ParentOperator { get; internal set; }
    public FpbProcessView? Parent { get; internal set; }
    internal Dictionary<string, FpbProcessView> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The child process of each operator, keyed by the operator's id.</summary>
    public IReadOnlyDictionary<string, FpbProcessView> ChildOf => Children;
}

/// <summary>
/// Reads the processes of a document into a view of objects and connections. It only reads: odd
/// input (missing attributes, unresolved links, cycles of decomposition) gives fewer objects or
/// connections, never an exception.
/// </summary>
public static class FpbReader
{
    private static readonly XNamespace C = AmlModel.C;

    /// <summary>
    /// The start of the key of an object without an ID (IDs are optional in CAEX 3.0). XML 1.0
    /// cannot carry U+0001, so no ID of a document can ever equal such a key.
    /// </summary>
    private const string WithoutId = "\u0001without ID ";

    public static IReadOnlyList<FpbProcessView> Read(AmlModel model, FpbPack pack)
    {
        var views = new List<FpbProcessView>();
        var objects = new Dictionary<XElement, FpbObject>();
        var viewOfElement = new Dictionary<XElement, FpbProcessView>();

        // Every object without an ID gets a key of its own, so that two of them are never one object.
        var withoutId = 0;
        FpbObject Make(XElement e, string part)
        {
            var id = AmlModel.NormId(AmlModel.IdOf(e));
            return Build(e, part, pack,
                id.Length > 0 ? id : WithoutId + (++withoutId).ToString(CultureInfo.InvariantCulture));
        }

        foreach (var hierarchy in model.Hierarchies)
        {
            foreach (var element in hierarchy.Elements(C + "InternalElement"))
            {
                if (pack.PartOf(AmlModel.SystemUnitClassOf(element)) != "process") continue;
                var process = Make(element, "process");
                var view = new FpbProcessView(process);
                var limits = new List<FpbObject>(); var states = new List<FpbObject>();
                var operators = new List<FpbObject>(); var resources = new List<FpbObject>();
                objects[element] = process;
                viewOfElement[element] = view;
                foreach (var child in element.Elements(C + "InternalElement"))
                {
                    var part = pack.PartOf(AmlModel.SystemUnitClassOf(child));
                    if (part is null or "process") continue;
                    var obj = Make(child, part);
                    objects[child] = obj;
                    switch (part)
                    {
                        case "systemLimit": limits.Add(obj); break;
                        case "operator": operators.Add(obj); break;
                        case "resource": resources.Add(obj); break;
                        default: states.Add(obj); break;
                    }
                }
                view.SystemLimits = limits; view.States = states; view.Operators = operators; view.Resources = resources;
                views.Add(view);
            }
        }

        Connect(model, pack, views, objects, viewOfElement);
        Link(views);
        return views;
    }

    private static void Connect(AmlModel model, FpbPack pack, List<FpbProcessView> views,
                                Dictionary<XElement, FpbObject> objects, Dictionary<XElement, FpbProcessView> viewOfElement)
    {
        var flows = views.ToDictionary(v => v, _ => new List<FpbConnection>());
        var usages = views.ToDictionary(v => v, _ => new List<FpbConnection>());
        var notRead = views.ToDictionary(v => v, _ => new List<XElement>());

        // The process an element lies in, or is.
        FpbProcessView? ProcessOf(XElement? e)
        {
            for (; e is not null; e = e.Parent)
                if (viewOfElement.TryGetValue(e, out var found)) return found;
            return null;
        }

        foreach (var link in model.Links)
        {
            var ownerA = link.InterfaceA is null ? null : Owner(link.InterfaceA, link.OwnerA, objects);
            var ownerB = link.InterfaceB is null ? null : Owner(link.InterfaceB, link.OwnerB, objects);
            var flowA = pack.FlowOf((string?)link.InterfaceA?.Attribute("RefBaseClassPath"));
            var flowB = pack.FlowOf((string?)link.InterfaceB?.Attribute("RefBaseClassPath"));
            if (ownerA is not null && ownerB is not null && flowA is { } a && flowB is { } b)
            {
                // As FPB.js's importer reads a link (CaexToFpbJson.js:466-472): side A is the source when
                // it is an out side, else side B; the kind is the source side's. Interfaces of two kinds,
                // or of the same direction, still connect their owners.
                var (source, target, kind) = a.Out ? (ownerA, ownerB, a.Kind) : (ownerB, ownerA, b.Kind);
                if (ProcessOf(source.Element) is { } home)
                {
                    (kind == "usage" ? usages : flows)[home].Add(new FpbConnection(link.Link, kind, source, target));
                    continue;
                }
            }

            // No rule sees this link. It is counted when it lies in a process or joins objects of processes.
            var at = ProcessOf(link.Link) ?? (ownerA is not null && ownerB is not null ? ProcessOf(ownerA.Element) : null);
            if (at is not null) notRead[at].Add(link.Link);
        }
        foreach (var v in views) { v.Flows = flows[v]; v.Usages = usages[v]; v.LinksNotRead = notRead[v]; }
    }

    private static FpbObject? Owner(XElement port, XElement? declared, Dictionary<XElement, FpbObject> objects)
    {
        for (var e = port.Parent; e is not null; e = e.Parent)
            if (objects.TryGetValue(e, out var owner)) return owner;
        return declared is not null && objects.TryGetValue(declared, out var found) ? found : null;
    }

    private static void Link(List<FpbProcessView> views)
    {
        var operators = views.SelectMany(v => v.Operators.Select(o => (View: v, Operator: o))).ToList();

        foreach (var view in views)
        {
            (FpbProcessView View, FpbObject Operator)? found = null;
            if (!string.IsNullOrEmpty(view.Process.RefObj))
            {
                var hit = operators.FirstOrDefault(o => Same(o.Operator.Id, view.Process.RefObj));
                if (hit.Operator is not null) found = hit;
            }
            if (found is null)
            {
                var hit = operators.FirstOrDefault(o => Same(o.Operator.RefProcess, view.Process.Id));
                if (hit.Operator is not null) found = hit;
            }
            if (found is { } f && f.View != view)
            {
                view.ParentOperator = f.Operator;
                view.Parent = f.View;
            }
        }

        // A parent chain that comes back to its own process is no decomposition: cut it there.
        foreach (var view in views.Where(v => v.Parent is not null).ToList())
        {
            var seen = new HashSet<FpbProcessView> { view };
            for (var up = view.Parent; up is not null; up = up.Parent)
            {
                if (up == view) { view.Parent = null; view.ParentOperator = null; break; }
                if (!seen.Add(up)) break;
            }
        }

        foreach (var view in views)
            if (view.Parent is not null && view.ParentOperator is not null)
                view.Parent.Children.TryAdd(view.ParentOperator.Id, view);
    }

    /// <summary>
    /// The id a state ultimately stands for: follows <c>RefObj</c> until an object has none or the
    /// chain repeats, and returns the last id of the chain.
    /// </summary>
    public static string RootId(FpbObject state, IReadOnlyDictionary<string, FpbObject> byId)
    {
        var current = state;
        var last = state.Id;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { state.Id };
        while (!string.IsNullOrEmpty(current.RefObj))
        {
            var next = AmlModel.NormId(current.RefObj);
            if (next.Length == 0 || !seen.Add(next)) break;
            last = next;
            if (!byId.TryGetValue(next, out var o)) break;
            current = o;
        }
        return last;
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
        string.Equals(AmlModel.NormId(a), AmlModel.NormId(b), StringComparison.OrdinalIgnoreCase);

    private static FpbObject Build(XElement e, string part, FpbPack pack, string id)
    {
        var ident = Attr(e, "Identification");
        string? Member(string name) => ident is null ? null : Text(Attr(ident, name));
        var shortName = Member("shortName");
        var name = AmlModel.NameOf(e);
        var refObj = pack.RefObjAttributes.Select(n => Text(Attr(e, n))).FirstOrDefault(v => v is not null);
        var refProcess = Text(Attr(e, "refProcess"));
        return new FpbObject(e, part, id,
            string.IsNullOrWhiteSpace(shortName) ? name : shortName, AmlModel.DisplayPathOf(e), BoundsOf(e),
            Member("uniqueIdent"), shortName, Member("longName"), Member("versionNumber"), Member("revisionNumber"),
            refObj is null ? null : AmlModel.NormId(refObj), refProcess is null ? null : AmlModel.NormId(refProcess))
        {
            ValidityLimits = ValidityLimitsOf(e, pack.CharacteristicAttributes),
        };
    }

    /// <summary>
    /// The validity limits of an object's characteristics, read as FPB.js's AML importer reads them
    /// (CaexToFpbJson.js parseCharacteristics and readValidityLimits) and nothing more: an attribute is
    /// the first of its exact name, case included; every attribute whose name starts with the prefix is
    /// a characteristic or a limit, and each characteristic counts for the position whether it has limits
    /// or not; a text is the Value of its attribute as the document holds it, "" when the attribute or
    /// its Value is missing (a DefaultValue is not read). An attribute without a name in the container
    /// makes the importer fail as a whole (it calls startsWith on the missing name); here it is passed over.
    /// </summary>
    private static IReadOnlyList<FpbValidityLimit> ValidityLimitsOf(XElement e, FpbCharacteristicNames names)
    {
        var container = Named(e, names.Characteristics);
        if (container is null) return [];
        var limits = new List<FpbValidityLimit>();
        var position = 0;
        foreach (var characteristic in container.Elements(C + "Attribute").Where(a => Starts(a, names.CharacteristicPrefix)))
        {
            var category = Named(characteristic, names.Category);
            var list = Named(Named(characteristic, names.DescriptiveElement), names.ValidityLimits);
            foreach (var limit in list?.Elements(C + "Attribute").Where(a => Starts(a, names.ValidityLimitPrefix)) ?? [])
                limits.Add(new FpbValidityLimit(position, ValueText(category, names.ShortName), ValueText(category, names.LongName),
                    ValueText(limit, names.LimitType), ValueText(limit, names.From), ValueText(limit, names.To)));
            position++;
        }
        return limits;
    }

    /// <summary>The first attribute of exactly that name, as AmlEngine's <c>attribute.item(name)</c> finds it.</summary>
    private static XElement? Named(XElement? e, string name) =>
        e?.Elements(C + "Attribute").FirstOrDefault(a => string.Equals((string?)a.Attribute("Name"), name, StringComparison.Ordinal));

    private static bool Starts(XElement attribute, string prefix) =>
        ((string?)attribute.Attribute("Name"))?.StartsWith(prefix, StringComparison.Ordinal) == true;

    /// <summary>The Value of the named attribute, untrimmed; "" when the attribute or its Value is missing.</summary>
    private static string ValueText(XElement? e, string name) => (string?)Named(e, name)?.Element(C + "Value") ?? "";

    private static FpbBounds? BoundsOf(XElement e)
    {
        var view = Attr(e, "ViewInformation");
        var position = view is null ? null : Attr(view, "position");
        if (view is null || position is null) return null;
        var x = Number(Attr(position, "x")); var y = Number(Attr(position, "y"));
        var w = Number(Attr(view, "width")); var h = Number(Attr(view, "height"));
        return x is null || y is null || w is null || h is null ? null : new FpbBounds(x.Value, y.Value, w.Value, h.Value);
    }

    private static double? Number(XElement? attribute) =>
        double.TryParse(Text(attribute), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;

    private static string? Text(XElement? attribute)
    {
        var value = attribute is null ? null : AmlModel.ValueOf(attribute)?.Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static XElement? Attr(XElement e, string name) =>
        e.Elements(C + "Attribute").FirstOrDefault(a => string.Equals((string?)a.Attribute("Name"), name, StringComparison.OrdinalIgnoreCase));
}
