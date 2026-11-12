using System.Xml.Linq;

namespace AmlMcp;

/// <summary>
/// What changed between two states of a document, said in the vocabulary the read tools use:
/// elements with their paths, attributes with their values, links by the interfaces they join.
/// An XML diff is for machines; the person who has to decide whether an edit may happen reads this.
///
/// Elements are matched by their ID, never by their position, so a rename shows up as a rename
/// instead of a removal next to an addition.
/// </summary>
public static class EditDiff
{
    private static XNamespace C => AmlModel.C;

    private static readonly string[] NodeKinds = ["InstanceHierarchy", "InternalElement"];

    public static DiffInfo Between(AmlModel before, AmlModel after)
    {
        var was = Nodes(before);
        var now = Nodes(after);

        var added = now.Keys.Except(was.Keys).Select(id => AmlModel.PathOf(now[id])).Order(StringComparer.Ordinal).ToList();
        var removed = was.Keys.Except(now.Keys).Select(id => AmlModel.PathOf(was[id])).Order(StringComparer.Ordinal).ToList();

        var renamed = new List<string>();
        var attributes = new List<string>();
        foreach (var id in was.Keys.Intersect(now.Keys))
        {
            var left = was[id];
            var right = now[id];
            if (!string.Equals(AmlModel.NameOf(left), AmlModel.NameOf(right), StringComparison.Ordinal))
                renamed.Add($"{AmlModel.PathOf(left)}: '{AmlModel.NameOf(left)}' is now '{AmlModel.NameOf(right)}'");
            attributes.AddRange(Attributes(left, right));
        }

        var linksBefore = Links(before);
        var linksAfter = Links(after);
        var addedLinks = linksAfter.Where(l => !linksBefore.ContainsKey(l.Key)).Select(l => l.Value).Order(StringComparer.Ordinal).ToList();
        var removedLinks = linksBefore.Where(l => !linksAfter.ContainsKey(l.Key)).Select(l => l.Value).Order(StringComparer.Ordinal).ToList();

        renamed.Sort(StringComparer.Ordinal);
        attributes.Sort(StringComparer.Ordinal);

        return new DiffInfo(added, removed, renamed, attributes, addedLinks, removedLinks,
            added.Count + removed.Count + renamed.Count + attributes.Count + addedLinks.Count + removedLinks.Count);
    }

    /// <summary>The same diff as a few lines a person can read in a chat window.</summary>
    public static string Text(DiffInfo diff)
    {
        if (diff.Touched == 0) return "The document would not change: nothing to report.";

        var lines = new List<string>();
        foreach (var entry in diff.AddedElements) lines.Add("  + element " + entry);
        foreach (var entry in diff.RemovedElements) lines.Add("  - element " + entry);
        foreach (var entry in diff.RenamedElements) lines.Add("  ~ " + entry);
        foreach (var entry in diff.ChangedAttributes) lines.Add("  ~ " + entry);
        foreach (var entry in diff.AddedLinks) lines.Add("  + link " + entry);
        foreach (var entry in diff.RemovedLinks) lines.Add("  - link " + entry);

        return $"{diff.Touched} change(s):" + Environment.NewLine + string.Join(Environment.NewLine, lines);
    }

    private static Dictionary<string, XElement> Nodes(AmlModel model)
    {
        var nodes = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in model.Root.Descendants().Where(e => NodeKinds.Contains(e.Name.LocalName)))
        {
            var id = AmlModel.IdOf(node);
            if (id.Length > 0) nodes[AmlModel.NormId(id)] = node;
        }
        return nodes;
    }

    /// <summary>Every link of a document, keyed by the pair of interfaces it joins.</summary>
    private static Dictionary<string, string> Links(AmlModel model)
    {
        var links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in model.Root.Descendants(C + "InternalLink"))
        {
            var a = AmlModel.NormId((string?)link.Attribute("RefPartnerSideA") ?? "");
            var b = AmlModel.NormId((string?)link.Attribute("RefPartnerSideB") ?? "");
            var key = string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
            links[key] = $"{Side(model, a)} to {Side(model, b)}";
        }
        return links;
    }

    private static string Side(AmlModel model, string id)
    {
        if (!model.ById.TryGetValue(id, out var @interface)) return id;
        var owner = AmlModel.OwnerOf(@interface);
        return owner is null
            ? AmlModel.NameOf(@interface)
            : $"{AmlModel.NameOf(owner)}.{AmlModel.NameOf(@interface)}";
    }

    /// <summary>
    /// The attributes of one element, compared by name and including the nested ones, since an
    /// attribute may carry attributes of its own.
    /// </summary>
    private static IEnumerable<string> Attributes(XElement before, XElement after)
    {
        var was = AmlModel.OwnAttributes(before).ToDictionary(a => a.Path, a => Value(a.Attribute), StringComparer.Ordinal);
        var now = AmlModel.OwnAttributes(after).ToDictionary(a => a.Path, a => Value(a.Attribute), StringComparer.Ordinal);
        var where = AmlModel.PathOf(after);

        foreach (var (path, value) in now)
        {
            if (!was.TryGetValue(path, out var old))
                yield return $"{where}: attribute '{path}' added as {Shown(value)}";
            else if (!string.Equals(old, value, StringComparison.Ordinal))
                yield return $"{where}: attribute '{path}' {Shown(old)} to {Shown(value)}";
        }

        foreach (var (path, value) in was)
            if (!now.ContainsKey(path))
                yield return $"{where}: attribute '{path}' removed, was {Shown(value)}";
    }

    private static string Value(XElement attribute)
    {
        var value = attribute.Elements(C + "Value").FirstOrDefault()?.Value;
        var unit = (string?)attribute.Attribute("Unit");
        return unit is null ? value ?? "" : $"{value} {unit}";
    }

    private static string Shown(string value) => value.Length == 0 ? "empty" : "'" + value + "'";
}
