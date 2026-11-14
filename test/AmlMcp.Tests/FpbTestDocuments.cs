using System.Globalization;
using System.Xml.Linq;

namespace AmlMcp.Tests;

/// <summary>
/// Hand-built process descriptions for the reader and the checker. Every object carries the pack's
/// class, geometry and identification; every flow is a link between flow interfaces of the pack's
/// classes. Tests that need a variant edit the tree.
/// </summary>
internal static class FpbTestDocuments
{
    private static readonly XNamespace C = AmlModel.C;

    internal static FpbPack Pack => FpbPack.Default();

    internal static AmlModel Model(XElement root) => AmlModel.FromTree(root, "fpb-test.aml");

    private static string Cls(string part) => Pack.LibraryAlias + "@" + Pack.ClassOf(part);

    private static string Ifc(string path) => Pack.LibraryAlias + "@" + path;

    internal static XElement Attribute(string name, string? value, params XElement[] members)
    {
        var a = new XElement(C + "Attribute", new XAttribute("Name", name));
        if (value is not null) a.Add(new XElement(C + "Value", value));
        a.Add(members);
        return a;
    }

    private static string N(double d) => d.ToString(CultureInfo.InvariantCulture);

    /// <summary>An element of one part with identification and geometry, plus any extra attributes.</summary>
    internal static XElement Obj(string part, string id, string name, double x, double y, double w, double h, params XElement[] extra)
    {
        var e = new XElement(C + "InternalElement",
            new XAttribute("Name", name), new XAttribute("ID", id),
            new XAttribute("RefBaseSystemUnitPath", Cls(part)),
            Attribute("Identification", null,
                Attribute("uniqueIdent", id), Attribute("shortName", name), Attribute("longName", name),
                Attribute("versionNumber", "1"), Attribute("revisionNumber", "0")),
            Attribute("ViewInformation", null,
                Attribute("position", null, Attribute("x", N(x)), Attribute("y", N(y))),
                Attribute("width", N(w)), Attribute("height", N(h))));
        e.Add(extra);
        return e;
    }

    /// <summary>
    /// A characteristic as FPB.js exports one: a category with a short name (left out when null) and a
    /// descriptive element with validity limits, each (limitType, from, to); a null text leaves that
    /// attribute out.
    /// </summary>
    internal static XElement Characteristic(string name, string? shortName, params (string? Type, string? From, string? To)[] limits)
    {
        XElement? Member(string member, string? text) => text is null ? null : Attribute(member, text);
        var list = Attribute("validityLimits", null, limits.Select((l, n) =>
            Attribute($"validityLimit_{n + 1}", null, Member("limitType", l.Type), Member("from", l.From), Member("to", l.To))).ToArray());
        return Attribute(name, null,
            shortName is null ? Attribute("Category", null) : Attribute("Category", null, Attribute("shortName", shortName)),
            Attribute("DescriptiveElement", null, list));
    }

    /// <summary>Adds characteristics to an object, under its Characteristics attribute, which is made when missing.</summary>
    internal static void AddCharacteristics(XElement owner, params XElement[] characteristics)
    {
        var container = owner.Elements(C + "Attribute").FirstOrDefault(a => (string?)a.Attribute("Name") == "Characteristics");
        if (container is null)
        {
            container = Attribute("Characteristics", null);
            var identification = owner.Elements(C + "Attribute").FirstOrDefault(a => (string?)a.Attribute("Name") == "Identification");
            if (identification is not null) identification.AddAfterSelf(container);
            else owner.AddFirst(container);
        }
        container.Add(characteristics);
    }

    internal static XElement Port(XElement owner, string id, string path)
    {
        var port = new XElement(C + "ExternalInterface", new XAttribute("Name", "p" + id),
            new XAttribute("ID", id), new XAttribute("RefBaseClassPath", Ifc(path)));
        owner.Add(port);
        return port;
    }

    internal static XElement Link(XElement process, string name, XElement a, XElement b)
    {
        var link = new XElement(C + "InternalLink", new XAttribute("Name", name),
            new XAttribute("RefPartnerSideA", (string)a.Attribute("ID")!),
            new XAttribute("RefPartnerSideB", (string)b.Attribute("ID")!));
        process.Add(link);
        return link;
    }

    /// <summary>A flow from the out side of one object to the in side of another.</summary>
    internal static XElement Flow(XElement process, string id, XElement from, XElement to, string kind = "normal")
    {
        var f = Pack.Flow(kind);
        return Link(process, "flow " + id, Port(from, id + "o", f.Out), Port(to, id + "i", f.In));
    }

    internal static XElement Root(params XElement[] processes) =>
        new(C + "CAEXFile", new XAttribute("FileName", "fpb-test.aml"), new XAttribute("SchemaVersion", "3.0"),
            new XElement(C + "InstanceHierarchy", new XAttribute("Name", "Hierarchy"), processes));

    /// <summary>A parent process with the operator Drill, and the child process that decomposes it.</summary>
    internal static XElement Decomposed()
    {
        var parent = Obj("process", "p-1", "Parent", 0, 0, 800, 600);
        var limit = Obj("systemLimit", "p-1-l", "Parent limit", 20, 20, 700, 500);
        var blank = Obj("product", "p-1-s1", "Blank", 100, 40, 120, 60);
        var drilled = Obj("product", "p-1-s2", "Drilled", 100, 400, 120, 60);
        var drill = Obj("operator", "p-1-o1", "Drill", 100, 200, 150, 80, Attribute("refProcess", "c-1"));
        parent.Add(limit, blank, drilled, drill);
        Flow(parent, "p-1-f1", blank, drill);
        Flow(parent, "p-1-f2", drill, drilled);

        var child = Obj("process", "c-1", "Child", 0, 0, 800, 600, Attribute("refObj", "p-1-o1"));
        var climit = Obj("systemLimit", "c-1-l", "Child limit", 20, 20, 700, 500);
        var cblank = Obj("product", "c-1-s1", "Blank", 100, -10, 120, 60, Attribute("refObj", "p-1-s1"));
        var cdrilled = Obj("product", "c-1-s2", "Drilled", 100, 490, 120, 60, Attribute("refObj", "p-1-s2"));
        var inner = Obj("operator", "c-1-o1", "Inner", 100, 200, 150, 80);
        child.Add(climit, cblank, cdrilled, inner);
        Flow(child, "c-1-f1", cblank, inner);
        Flow(child, "c-1-f2", inner, cdrilled);

        return Root(parent, child);
    }

    /// <summary>
    /// Like <see cref="Decomposed"/>, but the operator Drill has two outputs (or two inputs) of
    /// <paramref name="parentKind"/>, and the child process carries flows of <paramref name="childKind"/>
    /// to (from) the copies of the same states.
    /// </summary>
    internal static XElement DecomposedBranching(bool outputs, string parentKind, string childKind)
    {
        var parent = Obj("process", "p-1", "Parent", 0, 0, 800, 600);
        var limit = Obj("systemLimit", "p-1-l", "Parent limit", 20, 20, 700, 500);
        var drill = Obj("operator", "p-1-o1", "Drill", 100, 200, 150, 80, Attribute("refProcess", "c-1"));
        var child = Obj("process", "c-1", "Child", 0, 0, 800, 600, Attribute("refObj", "p-1-o1"));
        var climit = Obj("systemLimit", "c-1-l", "Child limit", 20, 20, 700, 500);
        var inner = Obj("operator", "c-1-o1", "Inner", 100, 200, 150, 80);
        parent.Add(limit, drill); child.Add(climit, inner);

        // the single state on the other side, then the two on the branching side
        var single = Obj("product", "p-1-s1", outputs ? "Blank" : "Drilled", 100, outputs ? 40 : 400, 120, 60);
        var csingle = Obj("product", "c-1-s1", outputs ? "Blank" : "Drilled", 100, outputs ? -10 : 490, 120, 60, Attribute("refObj", "p-1-s1"));
        parent.Add(single); child.Add(csingle);
        if (outputs) { Flow(parent, "p-1-f1", single, drill); Flow(child, "c-1-f1", csingle, inner); }
        else { Flow(parent, "p-1-f1", drill, single); Flow(child, "c-1-f1", inner, csingle); }

        var names = new[] { "A", "B" };
        for (var n = 0; n < 2; n++)
        {
            var y = outputs ? 400 : 40;
            var cy = outputs ? 490 : -10;
            var id = "p-1-b" + n; var cid = "c-1-b" + n;
            var s = Obj("product", id, names[n], 100 + 200 * n, y, 120, 60);
            var cs = Obj("product", cid, names[n], 100 + 200 * n, cy, 120, 60, Attribute("refObj", id));
            parent.Add(s); child.Add(cs);
            if (outputs) { Flow(parent, "p-1-g" + n, drill, s, parentKind); Flow(child, "c-1-g" + n, inner, cs, childKind); }
            else { Flow(parent, "p-1-g" + n, s, drill, parentKind); Flow(child, "c-1-g" + n, cs, inner, childKind); }
        }
        return Root(parent, child);
    }
}
