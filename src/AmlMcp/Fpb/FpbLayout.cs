namespace AmlMcp;

public sealed record FpbBox(double X, double Y, double Width, double Height);

public sealed record FpbArrangement(IReadOnlyDictionary<string, FpbBox> States, IReadOnlyDictionary<string, FpbBox> Operators,
    IReadOnlyDictionary<string, FpbBox> Resources, FpbBox SystemLimit);

/// <summary>
/// One layered arrangement, good enough to read: operators in columns from left to right, a
/// state in the gap after the operator that produces it, boundary states on the left and
/// right edge of the system limit, technical resources in a row below it. The sizes are the
/// ones FPB.js draws, taken from a document its mapper wrote. The same description always
/// gives the same arrangement, and a loop cannot send it into a cycle.
/// </summary>
public static class FpbLayout
{
    private const double StateSize = 50;
    private const double OperatorWidth = 150, OperatorHeight = 80;
    private const double Row = 120;          // vertical pitch: an operator and the air below it
    private const double Gap = 150;          // between two operator columns
    private const double Pad = 100;          // between the system limit and the first or last column
    private const double Margin = 60;        // above the first row, below the last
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

        var column = Columns(operators, producers);
        var columns = operators.Count == 0 ? 0 : column.Max() + 1;

        // Which group a state is stacked in: the gap after its producer, or an edge.
        const int LeftEdge = -1;
        var rightEdge = columns + 1;
        var group = new Dictionary<string, int>(comparer);
        foreach (var state in states)
        {
            var made = producers[state.Name];
            if (made.Count == 0) group[state.Name] = LeftEdge;
            else if (!consumed.Contains(state.Name)) group[state.Name] = rightEdge;
            else group[state.Name] = column[made[0]] + 1;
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
        foreach (var g in Enumerable.Range(0, operators.Count).GroupBy(i => column[i]))
        {
            var row = 0;
            foreach (var i in g) rowOfOperator[i] = row++;
            rows = Math.Max(rows, row);
        }

        double OperatorX(int c) => Left + Pad + c * (OperatorWidth + Gap);
        // A state that is produced in the last column and consumed again sits after it, where the
        // boundary-out states sit on the edge; the limit grows by one gap so they do not share a place.
        var tail = group.Values.Contains(columns) ? Gap : 0;
        var right = Left + Pad + Math.Max(columns, 1) * (OperatorWidth + Gap) - Gap + Pad + tail;
        var limit = new FpbBox(Left, Top, right - Left, rows * Row + 2 * Margin - 40);

        double RowY(int row) => Top + Margin + row * Row;

        var stateBoxes = new Dictionary<string, FpbBox>(comparer);
        foreach (var state in states)
        {
            var g = group[state.Name];
            var x = g == LeftEdge ? Left - StateSize / 2
                  : g == rightEdge ? right - StateSize / 2
                  : OperatorX(g - 1) + OperatorWidth + (Gap - StateSize) / 2;
            stateBoxes[state.Name] = new FpbBox(x, RowY(rowOfState[state.Name]) + (OperatorHeight - StateSize) / 2, StateSize, StateSize);
        }

        var operatorBoxes = new Dictionary<string, FpbBox>(comparer);
        for (var i = 0; i < operators.Count; i++)
            operatorBoxes[operators[i].Name] = new FpbBox(OperatorX(column[i]), RowY(rowOfOperator[i]), OperatorWidth, OperatorHeight);

        // Below the limit, each under the operator that uses it first; a taken place moves right.
        var resourceBoxes = new Dictionary<string, FpbBox>(comparer);
        var y = limit.Y + limit.Height + Margin;
        var taken = new List<double>();
        foreach (var resource in resources)
        {
            var user = operators.FirstOrDefault(o => (o.Uses ?? Array.Empty<string>()).Contains(resource.Name, comparer));
            var x = user is not null ? operatorBoxes[user.Name].X : Left;
            while (taken.Any(t => Math.Abs(t - x) < OperatorWidth + 20)) x += OperatorWidth + 20;
            taken.Add(x);
            resourceBoxes[resource.Name] = new FpbBox(x, y, OperatorWidth, OperatorHeight);
        }

        return new FpbArrangement(stateBoxes, operatorBoxes, resourceBoxes, limit);
    }

    /// <summary>
    /// The column of each operator: one more than the highest column of the operators that
    /// produce its inputs. Walking in declaration order and skipping an operator that is
    /// still being worked out cuts every cycle at the same place each time.
    /// </summary>
    private static int[] Columns(IReadOnlyList<FpbOperatorSpec> operators, Dictionary<string, List<int>> producers)
    {
        var column = new int[operators.Count];
        var state = new int[operators.Count];   // 0 not seen, 1 in progress, 2 done

        int Visit(int i)
        {
            if (state[i] == 2) return column[i];
            state[i] = 1;
            var c = 0;
            foreach (var input in operators[i].Inputs ?? Array.Empty<FpbFlowSpec>())
            {
                if (!producers.TryGetValue(input.State, out var made)) continue;
                foreach (var p in made)
                    if (p != i && state[p] != 1) c = Math.Max(c, Visit(p) + 1);
            }
            column[i] = c;
            state[i] = 2;
            return c;
        }

        for (var i = 0; i < operators.Count; i++) Visit(i);
        return column;
    }
}
