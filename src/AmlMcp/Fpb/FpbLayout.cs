namespace AmlMcp;

public sealed record FpbBox(double X, double Y, double Width, double Height);

public sealed record FpbArrangement(IReadOnlyDictionary<string, FpbBox> States, IReadOnlyDictionary<string, FpbBox> Operators,
    IReadOnlyDictionary<string, FpbBox> Resources, FpbBox SystemLimit);

/// <summary>
/// One layered arrangement, good enough to read: operators in layers from top to bottom, a
/// state in the gap after the operator that produces it, boundary states on the upper and
/// lower border of the system limit (FPB.js rule B6), technical resources in a layer beside it. The sizes are the
/// ones FPB.js draws, taken from a document its mapper wrote. The same description always
/// gives the same arrangement, and a loop cannot send it into a cycle.
/// </summary>
public static class FpbLayout
{
    private const double StateSize = 50;
    private const double OperatorWidth = 150, OperatorHeight = 80;
    private const double LanePitch = 190;    // horizontal pitch: an operator and the air beside it
    private const double Gap = 100;          // between two operator layers
    private const double Pad = 70;           // between the system limit and the first or last layer
    private const double Margin = 60;        // between the system limit and the first or last lane
    private const double Left = 350, Top = 50;

    public static FpbArrangement Arrange(FpbProcessSpec spec)
    {
        var comparer = StringComparer.OrdinalIgnoreCase;
        var operators = spec.Operators ?? Array.Empty<FpbOperatorSpec>();
        var states = spec.States ?? Array.Empty<FpbStateSpec>();
        var resources = spec.Resources ?? Array.Empty<FpbResourceSpec>();

        var producers = states.ToDictionary(s => s.Name, _ => new List<int>(), comparer);
        for (var i = 0; i < operators.Count; i++)
            foreach (var output in operators[i].Outputs ?? Array.Empty<FpbFlowSpec>())
                if (producers.TryGetValue(output.State, out var list) && !list.Contains(i)) list.Add(i);
        var consumed = new HashSet<string>(
            operators.SelectMany(o => o.Inputs ?? Array.Empty<FpbFlowSpec>()).Select(f => f.State), comparer);

        var layer = Layers(operators, producers);
        var layers = operators.Count == 0 ? 0 : layer.Max() + 1;

        // Which group a state is stacked in: the gap after its producer, or an edge.
        const int UpperEdge = -1;
        var lowerEdge = layers + 1;
        var group = new Dictionary<string, int>(comparer);
        foreach (var state in states)
        {
            var made = producers[state.Name];
            if (made.Count == 0) group[state.Name] = UpperEdge;
            else if (!consumed.Contains(state.Name)) group[state.Name] = lowerEdge;
            else group[state.Name] = layer[made[0]] + 1;
        }

        var rows = 1;
        var rowOfState = new Dictionary<string, int>(comparer);
        foreach (var g in states.GroupBy(s => group[s.Name]))
        {
            var row = 0;
            foreach (var state in g) rowOfState[state.Name] = row++;
            rows = Math.Max(rows, row);
        }
        var rowOfOperator = new int[operators.Count];
        foreach (var g in Enumerable.Range(0, operators.Count).GroupBy(i => layer[i]))
        {
            var row = 0;
            foreach (var i in g) rowOfOperator[i] = row++;
            rows = Math.Max(rows, row);
        }

        double LayerY(int c) => Top + Pad + c * (OperatorHeight + Gap);
        double LaneX(int row) => Left + Margin + row * LanePitch;
        // A state that is produced in the last layer and consumed again sits after it, where the
        // boundary-out states sit on the edge; the limit grows by one gap so they do not share a place.
        var tail = group.Values.Contains(layers) ? Gap : 0;
        var bottom = LayerY(Math.Max(layers, 1)) - Gap + Pad + tail;
        var limit = new FpbBox(Left, Top, 2 * Margin + (rows - 1) * LanePitch + OperatorWidth, bottom - Top);

        var stateBoxes = new Dictionary<string, FpbBox>(comparer);
        foreach (var state in states)
        {
            var g = group[state.Name];
            var y = g == UpperEdge ? Top - StateSize / 2
                  : g == lowerEdge ? bottom - StateSize / 2
                  : LayerY(g - 1) + OperatorHeight + (Gap - StateSize) / 2;
            stateBoxes[state.Name] = new FpbBox(LaneX(rowOfState[state.Name]) + (OperatorWidth - StateSize) / 2, y, StateSize, StateSize);
        }

        var operatorBoxes = new Dictionary<string, FpbBox>(comparer);
        for (var i = 0; i < operators.Count; i++)
            operatorBoxes[operators[i].Name] = new FpbBox(LaneX(rowOfOperator[i]), LayerY(layer[i]), OperatorWidth, OperatorHeight);

        // Beside the limit, each level with the operator that uses it first; a taken place moves down.
        var resourceBoxes = new Dictionary<string, FpbBox>(comparer);
        var x = limit.X + limit.Width + Margin;
        var taken = new List<double>();
        foreach (var resource in resources)
        {
            var user = operators.FirstOrDefault(o => (o.Uses ?? Array.Empty<string>()).Contains(resource.Name, comparer));
            var y = user is not null ? operatorBoxes[user.Name].Y : Top + Pad;
            while (taken.Any(t => Math.Abs(t - y) < OperatorHeight + 20)) y += OperatorHeight + 20;
            taken.Add(y);
            resourceBoxes[resource.Name] = new FpbBox(x, y, OperatorWidth, OperatorHeight);
        }

        return new FpbArrangement(stateBoxes, operatorBoxes, resourceBoxes, limit);
    }

    /// <summary>
    /// The layer of each operator: one more than the highest layer of the operators that
    /// produce its inputs. Walking in declaration order and skipping an operator that is
    /// still being worked out cuts every cycle at the same place each time.
    /// </summary>
    private static int[] Layers(IReadOnlyList<FpbOperatorSpec> operators, Dictionary<string, List<int>> producers)
    {
        var layer = new int[operators.Count];
        var state = new int[operators.Count];   // 0 not seen, 1 in progress, 2 done

        int Visit(int i)
        {
            if (state[i] == 2) return layer[i];
            state[i] = 1;
            var c = 0;
            foreach (var input in operators[i].Inputs ?? Array.Empty<FpbFlowSpec>())
            {
                if (!producers.TryGetValue(input.State, out var made)) continue;
                foreach (var p in made)
                    if (p != i && state[p] != 1) c = Math.Max(c, Visit(p) + 1);
            }
            layer[i] = c;
            state[i] = 2;
            return c;
        }

        for (var i = 0; i < operators.Count; i++) Visit(i);
        return layer;
    }
}
