namespace AmlMcp;

/// <summary>
/// A finding before it becomes a record of the tool's answer. A finding about a connection names
/// it in <see cref="Connection"/> (a connection is no object); one about a whole process names neither.
/// </summary>
internal sealed record FpbFinding(string Rule, FpbObject? Element, FpbProcessView Process, string Message,
                                  IReadOnlyList<FpbObject>? Involved = null, FpbConnection? Connection = null);

/// <summary>
/// Checks the processes of a document against the rules of VDI 3682 that the server decides. A port
/// of the model checker of FPB.js; the rules read the view of <see cref="FpbReader"/>, so a link
/// the reader does not take for a connection is invisible to every rule here.
/// </summary>
public static class FpbCheck
{
    public static FpbCheckInfo Run(AmlModel model, FpbPack pack)
    {
        var views = FpbReader.Read(model, pack);

        var findings = views.SelectMany(v =>
                SystemLimitRules(v)
                    .Concat(EndRules(v))
                    .Concat(BranchRules(v))
                    .Concat(NameRules(v))
                    .Concat(ConnectionRules(v))
                    .Concat(GeometryRules(v)))
            .Concat(UniqueIdRules(views))
            .Select(Info)
            .OrderBy(f => f.Severity switch { "error" => 0, "warning" => 1, _ => 2 })
            .ThenBy(f => f.Rule, StringComparer.Ordinal)
            .ThenBy(f => f.Where, StringComparer.Ordinal)
            .ToList();

        var checkedRules = FpbRules.Checkable.Count();
        var errors = findings.Count(f => f.Severity == "error");
        return new FpbCheckInfo(
            Path.GetFileName(model.FilePath), errors == 0, views.Count,
            checkedRules, FpbRules.All.Count - checkedRules, FpbRules.DecidableButUnchecked.Count(),
            errors, findings.Count(f => f.Severity == "warning"), findings.Count(f => f.Severity == "info"),
            findings, FpbRules.Sources);
    }

    private static FpbFindingInfo Info(FpbFinding f)
    {
        var rule = FpbRules.ById(f.Rule);
        var where = f.Connection is { } c ? ConnectionPath(c)
            : f.Element?.Path ?? f.Process.Process.Path;
        return new FpbFindingInfo(f.Rule, rule.Severity.ToString().ToLowerInvariant(), rule.Title, where, f.Message,
            (f.Involved ?? []).Select(o => o.Path).ToList(), rule.Limits);
    }

    private static string ConnectionPath(FpbConnection c) =>
        AmlModel.PathOf(c.Link) + "/" + AmlModel.NameOf(c.Link);

    private static string Label(FpbObject o) => string.IsNullOrWhiteSpace(o.Name) ? $"({o.Part} without a name)" : $"\"{o.Name}\"";

    private static bool Begun(FpbProcessView v) => v.States.Count + v.Operators.Count + v.Resources.Count > 0;

    private static IEnumerable<FpbObject> Elements(FpbProcessView v) => v.States.Concat(v.Operators).Concat(v.Resources);

    private static bool Same(FpbObject a, FpbObject b) => ReferenceEquals(a.Element, b.Element);

    private static bool IsState(FpbObject o) => o.Part is "product" or "energy" or "information";

    /// <summary>A2, A3, A4.</summary>
    internal static IEnumerable<FpbFinding> SystemLimitRules(FpbProcessView v)
    {
        var limits = v.SystemLimits;
        if (limits.Count > 1 || (limits.Count == 0 && Begun(v)))
            yield return new FpbFinding("A2", limits.Count > 1 ? limits[1] : null, v,
                limits.Count > 0 ? $"The process has {limits.Count} system limits." : "The process has no system limit.");
        if (!Begun(v)) yield break;
        if (v.States.Count < 2) yield return new FpbFinding("A3", null, v, "The process has fewer than two states.");
        if (v.Operators.Count == 0) yield return new FpbFinding("A4", null, v, "The process has no process operator.");
    }

    /// <summary>C1 to C5, G3.</summary>
    internal static IEnumerable<FpbFinding> EndRules(FpbProcessView v)
    {
        var seen = new Dictionary<string, FpbConnection>();
        foreach (var c in v.Flows.Concat(v.Usages))
        {
            var (s, t) = (c.Source, c.Target);
            var ends = $"{Label(s)} to {Label(t)}";
            if (c.Kind == "usage")
            {
                if (!((s.Part == "operator" && t.Part == "resource") || (s.Part == "resource" && t.Part == "operator")))
                    yield return new FpbFinding("C4", null, v,
                        $"The usage from {ends} does not connect a process operator with a technical resource.", Connection: c);
            }
            else if (IsState(s) && IsState(t))
                yield return new FpbFinding("C2", null, v, $"The flow from {ends} connects two states.", Connection: c);
            else if (s.Part == "operator" && t.Part == "operator")
                yield return new FpbFinding("C3", null, v, $"The flow from {ends} connects two process operators.", Connection: c);
            else if (!((IsState(s) && t.Part == "operator") || (s.Part == "operator" && IsState(t))))
                yield return new FpbFinding("C1", null, v, $"The flow from {ends} does not connect a state with a process operator.", Connection: c);

            if (Same(s, t))
                yield return new FpbFinding("G3", null, v, $"A flow connects {Label(s)} with itself.", Connection: c);
            var key = s.Id + ">" + t.Id + ">" + c.Kind;
            if (seen.TryGetValue(key, out var earlier))
                yield return new FpbFinding("C5", null, v, $"Duplicate connection from {Label(s)} to {Label(t)}.",
                    new[] { earlier.Source, earlier.Target }, c);
            seen[key] = c;
        }
    }

    /// <summary>C9.</summary>
    internal static IEnumerable<FpbFinding> BranchRules(FpbProcessView v)
    {
        foreach (var e in v.States.Concat(v.Operators))
        {
            var outgoing = v.Flows.Where(c => Same(c.Source, e)).ToList();
            if (outgoing.Any(c => c.Kind is "parallel" or "alternative") && outgoing.Any(c => c.Kind == "normal"))
                yield return new FpbFinding("C9", e, v, $"{Label(e)} mixes a normal flow with parallel or alternative flows.");
        }
    }

    /// <summary>D7, D8.</summary>
    internal static IEnumerable<FpbFinding> NameRules(FpbProcessView v)
    {
        foreach (var e in Elements(v))
            if (string.IsNullOrWhiteSpace(e.Name) && string.IsNullOrWhiteSpace(e.ShortName) && string.IsNullOrWhiteSpace(e.LongName))
                yield return new FpbFinding("D7", e, v,
                    e.Part == "operator" ? "A process operator has no name."
                    : e.Part == "resource" ? "A technical resource has no name." : "A state has no name.");

        var unversioned = Elements(v).Where(e => string.IsNullOrWhiteSpace(e.Version) || string.IsNullOrWhiteSpace(e.Revision)).ToList();
        if (unversioned.Count > 0)
            yield return new FpbFinding("D8", null, v,
                unversioned.Count == 1 ? "One element has no version or revision number."
                    : $"{unversioned.Count} elements have no version or revision number.", unversioned);
    }

    /// <summary>G1, G4, G6.</summary>
    internal static IEnumerable<FpbFinding> ConnectionRules(FpbProcessView v)
    {
        foreach (var o in v.Operators)
        {
            var incoming = v.Flows.Where(c => Same(c.Target, o)).ToList();
            var outgoing = v.Flows.Where(c => Same(c.Source, o)).ToList();
            if (incoming.Count == 0 || outgoing.Count == 0)
                yield return new FpbFinding("G1", o, v,
                    incoming.Count == 0 && outgoing.Count == 0 ? $"Process operator {Label(o)} has no input and no output."
                    : incoming.Count == 0 ? $"Process operator {Label(o)} has no input." : $"Process operator {Label(o)} has no output.");
        }

        foreach (var o in v.Operators)
        {
            var incoming = v.Flows.Where(c => Same(c.Target, o)).ToList();
            var outgoing = v.Flows.Where(c => Same(c.Source, o)).ToList();
            if (incoming.Count == 0 || outgoing.Count == 0) continue;
            var into = incoming.Select(c => c.Source).Where(s => s.Part == "product").ToList();
            var outOf = outgoing.Select(c => c.Target).Where(s => s.Part == "product").ToList();
            if (into.Count > 0 && outOf.Count == 0)
                yield return new FpbFinding("G6", o, v, $"A product goes into process operator {Label(o)}, but none comes out.", into);
            else if (outOf.Count > 0 && into.Count == 0)
                yield return new FpbFinding("G6", o, v, $"A product comes out of process operator {Label(o)}, but none goes in.", outOf);
        }

        foreach (var e in Elements(v))
            if (!v.Flows.Concat(v.Usages).Any(c => Same(c.Source, e) || Same(c.Target, e)))
                yield return new FpbFinding("G4", e, v, $"{Label(e)} is not connected.");
    }

    private const double Tolerance = 1;
    private const double BorderReach = 30;

    private static FpbBounds? Placed(FpbObject o) =>
        o.Bounds is { Width: > 0, Height: > 0 } b ? b : null;

    /// <summary>B1, B2, B3, B6. An object without geometry, or a process without a system limit that has geometry, is skipped.</summary>
    internal static IEnumerable<FpbFinding> GeometryRules(FpbProcessView v)
    {
        if (v.SystemLimits.Count == 0 || Placed(v.SystemLimits[0]) is not { } limit) yield break;

        foreach (var s in v.States)
        {
            if (Placed(s) is not { } b) continue;
            var (cx, cy) = (b.X + b.Width / 2, b.Y + b.Height / 2);
            var inside = cx >= limit.X - b.Width / 2 - Tolerance && cx <= limit.X + limit.Width + b.Width / 2 + Tolerance
                      && cy >= limit.Y - b.Height / 2 - Tolerance && cy <= limit.Y + limit.Height + b.Height / 2 + Tolerance;
            if (!inside) yield return new FpbFinding("B1", s, v, $"State {Label(s)} lies outside the system limit.");
        }

        foreach (var o in v.Operators)
        {
            if (Placed(o) is not { } b) continue;
            var contained = b.X >= limit.X - Tolerance && b.Y >= limit.Y - Tolerance
                         && b.X + b.Width <= limit.X + limit.Width + Tolerance
                         && b.Y + b.Height <= limit.Y + limit.Height + Tolerance;
            if (!contained) yield return new FpbFinding("B2", o, v, $"Process operator {Label(o)} is not inside the system limit.");
        }

        foreach (var r in v.Resources)
        {
            if (Placed(r) is not { } b) continue;
            var overlaps = limit.X < b.X + b.Width && b.X < limit.X + limit.Width
                        && limit.Y < b.Y + b.Height && b.Y < limit.Y + limit.Height;
            if (overlaps) yield return new FpbFinding("B3", r, v, $"Technical resource {Label(r)} overlaps the system limit.");
        }

        if (v.Parent is null || v.ParentOperator is null) yield break;
        var byId = new Dictionary<string, FpbObject>(StringComparer.OrdinalIgnoreCase);
        for (var w = (FpbProcessView?)v; w is not null; w = w.Parent)
            foreach (var e in Elements(w)) byId.TryAdd(e.Id, e);

        var boundary = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in v.Parent.Flows)
        {
            if (Same(c.Target, v.ParentOperator) && IsState(c.Source)) boundary.Add(FpbReader.RootId(c.Source, byId));
            if (Same(c.Source, v.ParentOperator) && IsState(c.Target)) boundary.Add(FpbReader.RootId(c.Target, byId));
        }
        foreach (var s in v.States)
        {
            if (Placed(s) is not { } b || !boundary.Contains(FpbReader.RootId(s, byId))) continue;
            var cy = b.Y + b.Height / 2;
            var onBorder = Math.Abs(cy - limit.Y) <= BorderReach || Math.Abs(cy - (limit.Y + limit.Height)) <= BorderReach;
            if (!onBorder)
                yield return new FpbFinding("B6", s, v, $"Boundary state {Label(s)} is not on the upper or lower border of the system limit.");
        }
    }

    /// <summary>
    /// D1, over the whole document. The copies of a state on several layers (joined by refObj) are
    /// one element and count once.
    /// </summary>
    internal static IEnumerable<FpbFinding> UniqueIdRules(IReadOnlyList<FpbProcessView> views)
    {
        var all = views.SelectMany(v => Elements(v).Select(e => (Element: e, View: v))).ToList();
        var byId = new Dictionary<string, FpbObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var (e, _) in all) byId.TryAdd(e.Id, e);

        var roots = new Dictionary<string, (FpbObject Element, FpbProcessView View)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (e, view) in all) roots.TryAdd(FpbReader.RootId(e, byId), (e, view));

        var groups = roots.Values.Where(r => !string.IsNullOrWhiteSpace(r.Element.UniqueIdent))
            .GroupBy(r => r.Element.UniqueIdent!.Trim(), StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var members = group.ToList();
            if (members.Count < 2) continue;
            yield return new FpbFinding("D1", members[0].Element, members[0].View,
                $"Several elements share the unique ID \"{group.Key}\": {string.Join(", ", members.Select(m => Label(m.Element)))}.",
                members.Skip(1).Select(m => m.Element).ToList());
        }
    }
}
