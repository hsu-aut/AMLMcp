using System.Globalization;
using System.Xml.Linq;

namespace AmlMcp;

public sealed record FpbBounds(double X, double Y, double Width, double Height);

/// <summary>One object of a process description: a system limit, state, operator, resource or a process itself.</summary>
public sealed record FpbObject(
    XElement Element, string Part, string Id, string Name, string Path, FpbBounds? Bounds,
    string? UniqueIdent, string? ShortName, string? LongName, string? Version, string? Revision,
    string? RefObj, string? RefProcess);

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

    public static IReadOnlyList<FpbProcessView> Read(AmlModel model, FpbPack pack)
    {
        var views = new List<FpbProcessView>();
        var objects = new Dictionary<XElement, FpbObject>();
        var viewOfElement = new Dictionary<XElement, FpbProcessView>();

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
        Link(views, viewOfElement);
        return views;
    }

    private static void Connect(AmlModel model, FpbPack pack, List<FpbProcessView> views,
                                Dictionary<XElement, FpbObject> objects, Dictionary<XElement, FpbProcessView> viewOfElement)
    {
        var flows = views.ToDictionary(v => v, _ => new List<FpbConnection>());
        var usages = views.ToDictionary(v => v, _ => new List<FpbConnection>());

        foreach (var link in model.Links)
        {
            if (link.InterfaceA is null || link.InterfaceB is null) continue;
            var flowA = pack.FlowOf((string?)link.InterfaceA.Attribute("RefBaseClassPath"));
            var flowB = pack.FlowOf((string?)link.InterfaceB.Attribute("RefBaseClassPath"));
            if (flowA is null || flowB is null || flowA.Value.Kind != flowB.Value.Kind) continue;
            if (!Owner(link.InterfaceA, link.OwnerA, objects, out var ownerA) ||
                !Owner(link.InterfaceB, link.OwnerB, objects, out var ownerB)) continue;

            var kind = flowA.Value.Kind;
            FpbObject source, target;
            if (kind == "usage") (source, target) = (ownerA, ownerB);
            else if (flowA.Value.Out && !flowB.Value.Out) (source, target) = (ownerA, ownerB);
            else if (!flowA.Value.Out && flowB.Value.Out) (source, target) = (ownerB, ownerA);
            else continue;

            var home = source.Element.Parent is { } p && viewOfElement.TryGetValue(p, out var v) ? v
                : viewOfElement.GetValueOrDefault(source.Element);
            if (home is null) continue;
            var connection = new FpbConnection(link.Link, kind, source, target);
            (kind == "usage" ? usages : flows)[home].Add(connection);
        }
        foreach (var v in views) { v.Flows = flows[v]; v.Usages = usages[v]; }
    }

    private static bool Owner(XElement port, XElement? declared, Dictionary<XElement, FpbObject> objects, out FpbObject owner)
    {
        for (var e = port.Parent; e is not null; e = e.Parent)
            if (objects.TryGetValue(e, out owner!)) return true;
        if (declared is not null && objects.TryGetValue(declared, out owner!)) return true;
        owner = null!;
        return false;
    }

    private static void Link(List<FpbProcessView> views, Dictionary<XElement, FpbProcessView> viewOfElement)
    {
        var operators = views.SelectMany(v => v.Operators.Select(o => (View: v, Operator: o))).ToList();
        var byProcessId = new Dictionary<string, FpbProcessView>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in views) byProcessId.TryAdd(v.Process.Id, v);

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

    private static FpbObject Make(XElement e, string part)
    {
        var ident = Attr(e, "Identification");
        string? Member(string name) => ident is null ? null : Text(Attr(ident, name));
        var shortName = Member("shortName");
        var name = AmlModel.NameOf(e);
        var refObj = Text(Attr(e, "refObj"));
        var refProcess = Text(Attr(e, "refProcess"));
        return new FpbObject(e, part, AmlModel.NormId(AmlModel.IdOf(e)),
            string.IsNullOrWhiteSpace(shortName) ? name : shortName, AmlModel.DisplayPathOf(e), BoundsOf(e),
            Member("uniqueIdent"), shortName, Member("longName"), Member("versionNumber"), Member("revisionNumber"),
            refObj is null ? null : AmlModel.NormId(refObj), refProcess is null ? null : AmlModel.NormId(refProcess));
    }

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
