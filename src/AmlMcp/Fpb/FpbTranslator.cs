using System.Globalization;

namespace AmlMcp;

/// <summary>
/// Turns a process description into the document description the writer already renders. It
/// is a pure function: description, pack and arrangement in, document out. What it writes is
/// fixed by what FPB.js reads, not by taste: the process and everything in it as siblings
/// below one instance hierarchy, every attribute on the instance itself (the importer reads
/// no inherited ones), a flow as an out interface, an in interface and a link between them.
/// </summary>
public static class FpbTranslator
{
    private const string Text = "xs:string", Number = "xs:double";

    /// <param name="libraryReferencePath">The library's path as the written document refers to it, relative to that document.</param>
    public static DocumentSpec Translate(FpbProcessSpec spec, FpbPack pack, string libraryReferencePath)
    {
        var arrangement = FpbLayout.Arrange(spec);
        var comparer = StringComparer.OrdinalIgnoreCase;
        var process = spec.Name;
        var limitName = FpbSpec.SystemLimitName(spec);

        string Qualify(string path) => path.Contains('@') ? path : $"{pack.LibraryAlias}@{path}";
        string TypeOf(string name) => Qualify(pack.AttributeTypeOf(name));

        // The interfaces collect here, per object, so that one object can have as many as it has flows.
        var interfaces = new Dictionary<string, List<(string Name, string Class, double X, double Y, IReadOnlyList<(double X, double Y)> Bends)>>(comparer);
        var links = new List<LinkSpec>();
        var linkNames = new HashSet<string>(comparer);
        string hierarchy = process;

        string Interface(string owner, string cls, double x, double y, IReadOnlyList<(double X, double Y)>? bends = null)
        {
            if (!interfaces.TryGetValue(owner, out var list)) interfaces[owner] = list = new();
            var baseName = AmlModel.ShortClass(cls);
            var name = baseName;
            for (var n = 2; list.Any(i => comparer.Equals(i.Name, name)); n++) name = $"{baseName}_{n}";
            list.Add((name, cls, x, y, bends ?? Array.Empty<(double, double)>()));
            return $"{hierarchy}/{process}/{owner}/{name}";
        }

        void Link(string from, string to, string fromEnd, string toEnd)
        {
            var name = $"{from} to {to}";
            for (var n = 2; !linkNames.Add(name); n++) name = $"{from} to {to} ({n})";
            links.Add(new LinkSpec(name, fromEnd, toEnd));
        }

        FpbBox Box(string name) =>
            arrangement.States.TryGetValue(name, out var s) ? s
            : arrangement.Operators.TryGetValue(name, out var o) ? o
            : arrangement.Resources[name];

        // Ports of one edge are spread along it, so two flows do not leave from one point.
        double Spread(FpbBox box, int index, int count) => box.X + box.Width * (index + 1) / (count + 1);

        // A flow that runs back up, or that a straight line would draw through another element, gets bend
        // points on its out interface, which is where FPB.js reads them: it leaves its source, goes to a
        // channel along the right side inside the limit, and comes onto its target from the side it enters
        // by. Several such flows take channels side by side.
        var limitBox = arrangement.SystemLimit;
        var allBoxes = arrangement.States.Values.Concat(arrangement.Operators.Values).Concat(arrangement.Resources.Values).ToList();
        var channels = 0;

        IReadOnlyList<(double, double)>? Route(double ox, double oy, double ix, double iy, FpbBox from, FpbBox to)
        {
            var others = allBoxes.Where(b => !ReferenceEquals(b, from) && !ReferenceEquals(b, to));
            if (iy >= oy && !others.Any(b => Crosses(ox, oy, ix, iy, b))) return null;
            var channel = limitBox.X + limitBox.Width - 12 - 10 * channels++;
            return new[] { (ox, oy + 15), (channel, oy + 15), (channel, iy - 15), (ix, iy - 15) };
        }

        var operators = spec.Operators ?? Array.Empty<FpbOperatorSpec>();
        foreach (var op in operators)
        {
            var box = arrangement.Operators[op.Name];
            var inputs = op.Inputs ?? Array.Empty<FpbFlowSpec>();
            var outputs = op.Outputs ?? Array.Empty<FpbFlowSpec>();

            for (var i = 0; i < inputs.Count; i++)
            {
                var flow = pack.Flow(Kind(inputs[i]));
                var state = Box(inputs[i].State);
                var inX = Spread(box, i, inputs.Count);
                var outX = state.X + state.Width / 2;
                var bends = Route(outX, state.Y + state.Height, inX, box.Y, state, box);
                var from = Interface(inputs[i].State, flow.Out, outX, state.Y + state.Height, bends);
                var to = Interface(op.Name, flow.In, inX, box.Y);
                Link(inputs[i].State, op.Name, from, to);
            }

            for (var i = 0; i < outputs.Count; i++)
            {
                var flow = pack.Flow(Kind(outputs[i]));
                var state = Box(outputs[i].State);
                var outX = Spread(box, i, outputs.Count);
                var inX = state.X + state.Width / 2;
                var bends = Route(outX, box.Y + box.Height, inX, state.Y, box, state);
                var from = Interface(op.Name, flow.Out, outX, box.Y + box.Height, bends);
                var to = Interface(outputs[i].State, flow.In, inX, state.Y);
                Link(op.Name, outputs[i].State, from, to);
            }

            var uses = (op.Uses ?? Array.Empty<string>()).ToList();
            for (var i = 0; i < uses.Count; i++)
            {
                var usage = pack.Flow("usage");
                var resource = Box(uses[i]);
                // The operator is side A and the resource side B: the importer reads a usage in that direction.
                var from = Interface(op.Name, usage.Out, box.X + box.Width, box.Y + box.Height * (i + 1) / (uses.Count + 1));
                var to = Interface(uses[i], usage.In, resource.X, resource.Y + resource.Height / 2);
                Link(op.Name, uses[i], from, to);
            }
        }

        AttributeSpec A(string name, string? value, string dataType, string? type = null, params AttributeSpec[] members) =>
            new(name, value, null, null, null, members.Length == 0 ? null : members, type, dataType);
        string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        AttributeSpec Identification(string name)
        {
            var key = SpecIds.IdFor(SpecIds.KeyOf($"{hierarchy}/{process}/{name}", "element"));
            return A("Identification", null, Text, TypeOf("identification"),
                A("uniqueIdent", AmlModel.NormId(key), Text), A("longName", name, Text), A("shortName", name, Text),
                A("versionNumber", "1", Text), A("revisionNumber", "0", Text));
        }

        AttributeSpec View(FpbBox box) =>
            A("ViewInformation", null, Text, TypeOf("viewInformation"),
                A("position", null, Text, TypeOf("position"), A("x", N(box.X), Number), A("y", N(box.Y), Number)),
                A("width", N(box.Width), Number), A("height", N(box.Height), Number));

        AttributeSpec Coordinate(double x, double y) =>
            A("PortCoordinate", null, Text, TypeOf("portCoordinate"), A("x", N(x), Number), A("y", N(y), Number));

        AttributeSpec Bend(int n, (double X, double Y) point) =>
            A($"Waypoint_{n}", null, Text, TypeOf("waypoint"),
                A("position", null, Text, TypeOf("position"), A("x", N(point.X), Number), A("y", N(point.Y), Number)));

        ElementSpec Object(string name, string part, FpbBox box, string? description, bool characteristics)
        {
            var attributes = new List<AttributeSpec> { Identification(name) };
            if (characteristics) attributes.Add(A("Characteristics", null, Text));
            attributes.Add(View(box));
            var ports = interfaces.TryGetValue(name, out var list) && part != "systemLimit"
                ? list.Select(i => new InterfaceSpec(i.Name, Qualify(i.Class), new[] { Coordinate(i.X, i.Y) }.Concat(i.Bends.Select((b, n) => Bend(n + 1, b))).ToArray())).ToList()
                : null;
            return new ElementSpec(name, Qualify(pack.ClassOf(part)), new[] { Qualify(pack.RoleOf(part)) }, null,
                description, attributes, ports, null, null);
        }

        var children = new List<ElementSpec> { Object(limitName, "systemLimit", arrangement.SystemLimit, null, characteristics: false) };
        foreach (var state in spec.States ?? Array.Empty<FpbStateSpec>())
            children.Add(Object(state.Name, state.Kind.ToLowerInvariant(), arrangement.States[state.Name], state.Description, true));
        foreach (var op in operators)
            children.Add(Object(op.Name, "operator", arrangement.Operators[op.Name], op.Description, true));
        foreach (var resource in spec.Resources ?? Array.Empty<FpbResourceSpec>())
            children.Add(Object(resource.Name, "resource", arrangement.Resources[resource.Name], resource.Description, true));

        var processElement = new ElementSpec(process, Qualify(pack.ClassOf("process")), new[] { Qualify(pack.RoleOf("process")) },
            null, spec.Description, null, null, children, null);

        // The library sits wherever the caller says; its dependencies sit beside it, as its own references expect.
        var directory = libraryReferencePath.Contains('/') ? libraryReferencePath[..(libraryReferencePath.LastIndexOf('/') + 1)] : "";
        var external = new List<ExternalLibrarySpec> { new(pack.LibraryAlias, libraryReferencePath) };
        external.AddRange(pack.Dependencies.Select(d => new ExternalLibrarySpec(d.Alias, directory + d.FileName)));

        return new DocumentSpec(null, null, null, external, null,
            new[] { new HierarchySpec(hierarchy, null, new[] { processElement }, links) });
    }

    private static string Kind(FpbFlowSpec flow) =>
        string.IsNullOrWhiteSpace(flow.Flow) ? "normal" : flow.Flow!.ToLowerInvariant();

    /// <summary>Whether the segment runs through the inside of the box (Liang-Barsky on the box shrunk by a pixel).</summary>
    private static bool Crosses(double px, double py, double qx, double qy, FpbBox b)
    {
        double x0 = b.X + 1, x1 = b.X + b.Width - 1, y0 = b.Y + 1, y1 = b.Y + b.Height - 1;
        double t0 = 0, t1 = 1, dx = qx - px, dy = qy - py;
        foreach (var (d, lo) in new[] { (-dx, px - x0), (dx, x1 - px), (-dy, py - y0), (dy, y1 - py) })
        {
            if (d == 0) { if (lo < 0) return false; continue; }
            var t = lo / d;
            if (d < 0) { if (t > t1) return false; t0 = Math.Max(t0, t); }
            else { if (t < t0) return false; t1 = Math.Min(t1, t); }
        }
        return t0 < t1;
    }
}
