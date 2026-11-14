using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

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

        // One map for every rule that follows refObj, so they all agree on what "the same state" is.
        var byId = new Dictionary<string, FpbObject>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in views) foreach (var e in Elements(v)) byId.TryAdd(e.Id, e);

        var findings = views.SelectMany(v =>
                SystemLimitRules(v)
                    .Concat(EndRules(v))
                    .Concat(BranchRules(v))
                    .Concat(NameRules(v))
                    .Concat(ConnectionRules(v))
                    .Concat(GeometryRules(v, byId))
                    .Concat(DecompositionRules(v, byId)))
            .Concat(UniqueIdRules(views, byId))
            .Concat(CopyRules(views, byId))
            .Concat(LimitRules(views, byId))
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
            views.Sum(WithoutGeometry), views.Sum(v => v.LinksNotRead.Count),
            findings, FpbRules.Sources);
    }

    /// <summary>
    /// The one line a write says about the rules. Null when nothing is an error or a warning, so a
    /// clean write answers exactly as before; it never refuses anything.
    /// </summary>
    public static string? Note(AmlModel model, FpbPack pack)
    {
        var result = Run(model, pack);
        if (result.Errors == 0 && result.Warnings == 0) return null;
        var rules = result.Findings.Where(f => f.Severity is "error" or "warning")
            .Select(f => f.Rule).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return $"The process has {result.Errors} error(s) and {result.Warnings} warning(s) against the VDI 3682 rule catalogue " +
               $"({string.Join(", ", rules)}). It does not stop the write; check_fpb lists them.";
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

    /// <summary>
    /// The states, operators and resources <see cref="GeometryRules"/> skips for lack of geometry:
    /// their own, or that of the system limit of their process. A process without a system limit
    /// does not count here; A2 says so.
    /// </summary>
    internal static int WithoutGeometry(FpbProcessView v) =>
        v.SystemLimits.Count == 0 ? 0
        : Placed(v.SystemLimits[0]) is null ? Elements(v).Count()
        : Elements(v).Count(e => Placed(e) is null);

    /// <summary>B1, B2, B3, B6. An object without geometry, or a process without a system limit that has geometry, is skipped.</summary>
    internal static IEnumerable<FpbFinding> GeometryRules(FpbProcessView v, IReadOnlyDictionary<string, FpbObject> byId)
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
    internal static IEnumerable<FpbFinding> UniqueIdRules(IReadOnlyList<FpbProcessView> views, IReadOnlyDictionary<string, FpbObject> byId)
    {
        var all = views.SelectMany(v => Elements(v).Select(e => (Element: e, View: v))).ToList();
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

    /// <summary>"alternative" or "parallel" when two or more flows are all of that kind, else null.</summary>
    private static string? BranchKind(IReadOnlyList<FpbConnection> flows)
    {
        if (flows.Count < 2) return null;
        if (flows.All(f => f.Kind == "alternative")) return "alternative";
        if (flows.All(f => f.Kind == "parallel")) return "parallel";
        return null;
    }

    /// <summary>F5, F8: an operator against the child process that decomposes it.</summary>
    internal static IEnumerable<FpbFinding> DecompositionRules(FpbProcessView v, IReadOnlyDictionary<string, FpbObject> byId)
    {
        foreach (var o in v.Operators)
        {
            if (!v.ChildOf.TryGetValue(o.Id, out var child) || child == v) continue;

            var incoming = v.Flows.Where(c => Same(c.Target, o)).ToList();
            var outgoing = v.Flows.Where(c => Same(c.Source, o)).ToList();
            var childRoots = child.States.Select(s => FpbReader.RootId(s, byId)).ToHashSet(StringComparer.OrdinalIgnoreCase);

            var missing = incoming.Select(c => c.Source).Concat(outgoing.Select(c => c.Target))
                .Where(s => !childRoots.Contains(FpbReader.RootId(s, byId))).ToList();
            if (missing.Count > 0)
                yield return new FpbFinding("F5", o, v,
                    $"The decomposition of {Label(o)} lacks {string.Join(", ", missing.Select(Label))}.", missing);

            foreach (var (flows, outputs) in new[] { (outgoing, true), (incoming, false) })
            {
                var parentKind = BranchKind(flows);
                if (parentKind is null) continue;
                var roots = flows.Select(c => FpbReader.RootId(outputs ? c.Target : c.Source, byId))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var copies = child.States.Where(st => roots.Contains(FpbReader.RootId(st, byId))).ToList();
                var childFlows = child.Flows.Where(c => copies.Any(st => Same(st, outputs ? c.Target : c.Source))).ToList();
                var childKind = BranchKind(childFlows);
                if (childKind is not null && childKind != parentKind)
                    yield return new FpbFinding("F8", o, v, outputs
                        ? $"The outputs of {Label(o)} are {parentKind}, but its decomposition produces them {childKind}."
                        : $"The inputs of {Label(o)} are {parentKind}, but its decomposition uses them {childKind}.");
            }
        }
    }

    /// <summary>
    /// An attribute and all its members as one text: <c>value{name=value{...};name=value{...}}</c>.
    /// Walked with a stack of its own, not by recursion: the document decides how deep its attributes
    /// go, and a stack overflow would end the server. The braces mark the levels.
    /// </summary>
    private static string Canonical(XElement? a)
    {
        if (a is null) return "";
        var text = new StringBuilder();
        var open = new Stack<(IEnumerator<XElement> Members, bool First)>();
        Open(a);
        while (open.Count > 0)
        {
            var (members, first) = open.Pop();
            if (!members.MoveNext())
            {
                text.Append('}');
                continue;
            }
            open.Push((members, false));
            if (!first) text.Append(';');
            var member = members.Current;
            text.Append((string?)member.Attribute("Name") ?? "").Append('=');
            Open(member);
        }
        return text.ToString();

        void Open(XElement attribute)
        {
            text.Append(AmlModel.ValueOf(attribute)?.Trim() ?? "").Append('{');
            open.Push((attribute.Elements(AmlModel.C + "Attribute").GetEnumerator(), true));
        }
    }

    private static string[] Aspects(FpbObject s) =>
    [
        s.Name.Trim(), s.ShortName?.Trim() ?? "", s.LongName?.Trim() ?? "", s.Version?.Trim() ?? "", s.Revision?.Trim() ?? "",
        Canonical(s.Element.Elements(AmlModel.C + "Attribute")
            .FirstOrDefault(a => string.Equals((string?)a.Attribute("Name"), "Characteristics", StringComparison.OrdinalIgnoreCase)))
    ];

    private static readonly string[] AspectNames = ["name", "short name", "long name", "version", "revision", "characteristics"];

    /// <summary>
    /// E5, over the whole document: in every validity limit the lower one is not above the upper one,
    /// compared only where both are numbers (ModelChecker.js checkLimits). The copies of a state are
    /// one object: as in FPB.js, only the first copy in the order of the views, the one on the
    /// uppermost layer, is read, and the others are passed over (F9 says when they differ).
    /// </summary>
    internal static IEnumerable<FpbFinding> LimitRules(IReadOnlyList<FpbProcessView> views, IReadOnlyDictionary<string, FpbObject> byId)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in views)
            foreach (var e in Elements(v))
            {
                // FPB.js's importer gives the copies of a state the id of their original; other objects keep their own.
                if (!seen.Add(IsState(e) ? FpbReader.RootId(e, byId) : e.Id)) continue;
                foreach (var limit in e.ValidityLimits)
                {
                    if (LimitNumber(limit.From) is not { } from || LimitNumber(limit.To) is not { } to || from <= to) continue;
                    var name = new[] { JsTrim(limit.ShortName), JsTrim(limit.LongName) }.FirstOrDefault(t => t.Length > 0)
                               ?? (limit.Characteristic + 1).ToString(CultureInfo.InvariantCulture);
                    yield return new FpbFinding("E5", e, v,
                        $"Characteristic {name} of {Label(e)}, {LimitWord(limit.LimitType)}: " +
                        $"lower limit {JsNumber(from)} is above upper limit {JsNumber(to)}.");
                }
            }
    }

    // What JavaScript's Number() reads as a finite number: a decimal with sign, point and exponent, or
    // an unsigned 0x, 0o or 0b integer. "Infinity", which it also reads, is no finite number.
    private static readonly Regex DecimalText =
        new(@"^[+-]?(?:[0-9]+\.?[0-9]*|\.[0-9]+)(?:[eE][+-]?[0-9]+)?\z", RegexOptions.CultureInvariant);

    private static readonly Regex IntegerText =
        new(@"^0(?:[xX](?<x>[0-9a-fA-F]+)|[oO](?<o>[0-7]+)|[bB](?<b>[01]+))\z", RegexOptions.CultureInvariant);

    /// <summary>
    /// A limit as FPB.js's checker reads the text its importer hands it (ModelChecker.js limitNumber):
    /// trimmed as JavaScript trims, the first comma made a point, then read as JavaScript's Number()
    /// reads a text. Null when that gives no finite number.
    /// </summary>
    internal static double? LimitNumber(string text)
    {
        var s = JsTrim(text);
        if (s.Length == 0) return null;
        var comma = s.IndexOf(',');
        if (comma >= 0) s = string.Concat(s.AsSpan(0, comma), ".", s.AsSpan(comma + 1));

        double value;
        if (DecimalText.IsMatch(s))
            value = double.Parse(s, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture);
        else if (IntegerText.Match(s) is { Success: true } m)
        {
            var (digits, radix) = m.Groups["x"].Success ? (m.Groups["x"].Value, 16)
                : m.Groups["o"].Success ? (m.Groups["o"].Value, 8) : (m.Groups["b"].Value, 2);
            var integer = BigInteger.Zero;
            foreach (var c in digits) integer = integer * radix + (c <= '9' ? c - '0' : (c | 0x20) - 'a' + 10);
            // through its decimal text, which double.Parse rounds to the nearest double, as JavaScript does
            value = double.Parse(integer.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        }
        else return null;
        return double.IsFinite(value) ? value : null;
    }

    /// <summary>
    /// String.prototype.trim: it takes off the white space and line ends of ECMAScript, which are not
    /// those of <see cref="char.IsWhiteSpace(char)"/> (U+FEFF is one of them, U+0085 is not).
    /// </summary>
    private static string JsTrim(string text)
    {
        int start = 0, end = text.Length;
        while (start < end && IsJsSpace(text[start])) start++;
        while (end > start && IsJsSpace(text[end - 1])) end--;
        return text[start..end];
    }

    private static bool IsJsSpace(char c) =>
        c is >= (char)9 and <= (char)13 || c == (char)0x2028 || c == (char)0x2029 || c == (char)0xFEFF
        || char.GetUnicodeCategory(c) == UnicodeCategory.SpaceSeparator;

    /// <summary>A number as JavaScript's String(number) writes it, so that a finding reads as FPB.js's.</summary>
    internal static string JsNumber(double number)
    {
        if (number == 0) return "0";
        if (!double.IsFinite(number)) return double.IsNaN(number) ? "NaN" : number > 0 ? "Infinity" : "-Infinity";

        // the shortest digits that read back as the number, and n, where the point stands after them
        var text = Math.Abs(number).ToString("R", CultureInfo.InvariantCulture);
        var e = text.IndexOf('E');
        var mantissa = e < 0 ? text : text[..e];
        var exponent = e < 0 ? 0 : int.Parse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
        var point = mantissa.IndexOf('.');
        var whole = point < 0 ? mantissa : mantissa[..point];
        var all = point < 0 ? whole : whole + mantissa[(point + 1)..];
        var digits = all.TrimStart('0');
        var n = whole.Length + exponent - (all.Length - digits.Length);
        digits = digits.TrimEnd('0');
        var k = digits.Length;

        // Number::toString of ECMAScript
        var body = k <= n && n <= 21 ? digits + new string('0', n - k)
            : 0 < n && n <= 21 ? digits[..n] + "." + digits[n..]
            : -6 < n && n <= 0 ? "0." + new string('0', -n) + digits
            : (k == 1 ? digits : digits[..1] + "." + digits[1..]) + "e" + (n - 1 < 0 ? "-" : "+") +
              Math.Abs(n - 1).ToString(CultureInfo.InvariantCulture);
        return number < 0 ? "-" + body : body;
    }

    /// <summary>
    /// The limit type in a finding (ModelChecker.js limitWord): a region of Blatt 2 Abschn. 5.2 in this
    /// server's words, whichever of the words FPB.js knows for it is stored (regionOf in its
    /// properties-panel/characteristics/limits.js); any other type as stored.
    /// </summary>
    internal static string LimitWord(string limitType)
    {
        var stored = JsTrim(limitType);
        return stored.ToLowerInvariant() switch
        {
            "acceptance region" or "acceptance" or "gutbereich" => "acceptance region",
            "permitted rejection region" or "rejection" or "erlaubter fehlbereich" or "fehlbereich" => "permitted rejection region",
            "" => "validity limit",
            _ => stored,
        };
    }

    /// <summary>F9: the copies of one state on several layers must agree.</summary>
    internal static IEnumerable<FpbFinding> CopyRules(IReadOnlyList<FpbProcessView> views, IReadOnlyDictionary<string, FpbObject> byId)
    {
        var groups = new Dictionary<string, List<(FpbObject State, FpbProcessView View)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in views)
            foreach (var s in v.States)
            {
                var root = FpbReader.RootId(s, byId);
                if (!groups.TryGetValue(root, out var list)) groups[root] = list = [];
                list.Add((s, v));
            }

        foreach (var copies in groups.Values.Where(g => g.Count >= 2))
        {
            var first = copies[0];
            var aspects = copies.Select(c => Aspects(c.State)).ToList();
            var differs = Enumerable.Range(0, AspectNames.Length)
                .Where(i => aspects.Any(a => a[i] != aspects[0][i])).Select(i => AspectNames[i]).ToList();
            if (differs.Count == 0) continue;
            yield return new FpbFinding("F9", first.State, first.View,
                $"The copies of {Label(first.State)} on the layers differ in {string.Join(", ", differs)}.",
                copies.Select(c => c.State).ToList());
        }
    }
}
