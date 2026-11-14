using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbLayoutTests
{
    private static FpbFlowSpec[] F(params string[] states) => states.Select(s => new FpbFlowSpec(s)).ToArray();

    private static FpbProcessSpec Chain() => new("Chain", "lib.aml",
        new[] { "S0", "S1", "S2", "S3" }.Select(n => new FpbStateSpec(n, "Product")).ToArray(),
        new[]
        {
            new FpbOperatorSpec("A", F("S0"), F("S1")),
            new FpbOperatorSpec("B", F("S1"), F("S2"), new[] { "Press" }),
            new FpbOperatorSpec("C", F("S2"), F("S3")),
        },
        new[] { new FpbResourceSpec("Press") });

    private static IEnumerable<(string Name, FpbBox Box)> Boxes(FpbArrangement a) =>
        a.States.Concat(a.Operators).Concat(a.Resources).Select(p => (p.Key, p.Value));

    private static bool Overlap(FpbBox a, FpbBox b) =>
        a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    [Fact]
    public void An_input_state_lies_above_its_operator()
    {
        var a = FpbLayout.Arrange(Chain());
        Assert.True(a.States["S0"].Y + a.States["S0"].Height <= a.Operators["A"].Y);
        Assert.True(a.States["S1"].Y + a.States["S1"].Height <= a.Operators["B"].Y);
    }

    [Fact]
    public void An_output_state_lies_below_its_operator()
    {
        var a = FpbLayout.Arrange(Chain());
        Assert.True(a.States["S3"].Y + a.States["S3"].Height / 2 >= a.Operators["C"].Y + a.Operators["C"].Height);
        Assert.True(a.States["S1"].Y >= a.Operators["A"].Y + a.Operators["A"].Height);
    }

    [Fact]
    public void In_a_chain_every_operator_lies_below_the_one_before()
    {
        var a = FpbLayout.Arrange(Chain());
        Assert.True(a.Operators["A"].Y + a.Operators["A"].Height <= a.Operators["B"].Y);
        Assert.True(a.Operators["B"].Y + a.Operators["B"].Height <= a.Operators["C"].Y);
    }

    /// <summary>
    /// FPB.js rule B6 and its helper checkIfOnSystemBorder: the states that enter and leave the
    /// limit have their centre on the upper or the lower border, within 30.
    /// </summary>
    [Fact]
    public void Boundary_states_sit_on_the_upper_and_the_lower_border()
    {
        foreach (var spec in new[] { Chain(), Loop(), Fork(), LoopWithOutput() })
        {
            var a = FpbLayout.Arrange(spec);
            var l = a.SystemLimit;
            var inputs = spec.Operators.SelectMany(o => o.Inputs).Select(f => f.State).ToHashSet();
            var made = spec.Operators.SelectMany(o => o.Outputs).Select(f => f.State).ToHashSet();
            foreach (var s in spec.States)
            {
                var centre = a.States[s.Name].Y + a.States[s.Name].Height / 2;
                if (!made.Contains(s.Name)) Assert.True(Math.Abs(centre - l.Y) <= 30, $"{spec.Name} {s.Name} enters");
                else if (!inputs.Contains(s.Name)) Assert.True(Math.Abs(centre - (l.Y + l.Height)) <= 30, $"{spec.Name} {s.Name} leaves");
            }
        }
    }

    [Fact]
    public void A_resource_lies_beside_its_operator_and_outside_the_system_limit()
    {
        var a = FpbLayout.Arrange(Chain());
        var press = a.Resources["Press"];
        var limit = a.SystemLimit;
        Assert.False(Overlap(press, limit));
        Assert.True(press.X >= limit.X + limit.Width);
        Assert.True(press.Y < a.Operators["B"].Y + a.Operators["B"].Height && press.Y + press.Height > a.Operators["B"].Y);
    }

    [Fact]
    public void Every_state_and_operator_lies_inside_or_on_the_system_limit()
    {
        var a = FpbLayout.Arrange(Chain());
        var l = a.SystemLimit;
        foreach (var (name, o) in a.Operators)
            Assert.True(o.X >= l.X && o.Y >= l.Y && o.X + o.Width <= l.X + l.Width && o.Y + o.Height <= l.Y + l.Height, name);
        // Rule B1: the centre of a state lies within the limit grown by half the state.
        foreach (var (name, s) in a.States)
        {
            var cx = s.X + s.Width / 2;
            var cy = s.Y + s.Height / 2;
            Assert.True(cx >= l.X - s.Width / 2 && cx <= l.X + l.Width + s.Width / 2, name);
            Assert.True(cy >= l.Y - s.Height / 2 && cy <= l.Y + l.Height + s.Height / 2, name);
        }
    }

    [Fact]
    public void No_two_boxes_overlap()
    {
        foreach (var spec in new[] { Chain(), Loop(), Fork(), LoopWithOutput() })
        {
            var boxes = Boxes(FpbLayout.Arrange(spec)).ToList();
            for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.False(Overlap(boxes[i].Box, boxes[j].Box), $"{boxes[i].Name} and {boxes[j].Name}");
        }
    }

    [Fact]
    public void The_same_description_gives_the_same_arrangement()
    {
        var one = FpbLayout.Arrange(Fork());
        var two = FpbLayout.Arrange(Fork());
        Assert.Equal(one.SystemLimit, two.SystemLimit);
        foreach (var (name, box) in Boxes(one)) Assert.Equal(box, Boxes(two).Single(b => b.Name == name).Box);
    }

    private static FpbProcessSpec Loop() => new("Loop", "lib.aml",
        new[] { "Raw", "Water", "Dirty", "Clean" }.Select(n => new FpbStateSpec(n, "Product")).ToArray(),
        new[]
        {
            // Water leaves Wash and comes back to it, and Rinse and Wash feed each other.
            new FpbOperatorSpec("Wash", F("Raw", "Water", "Clean"), F("Water", "Dirty")),
            new FpbOperatorSpec("Rinse", F("Dirty"), F("Clean")),
        });

    // The state that loops back sits after the last column, where a boundary-out state also sits.
    private static FpbProcessSpec LoopWithOutput() => new("Washing", "lib.aml",
        new[] { "Dirty", "Water", "Clean" }.Select(n => new FpbStateSpec(n, "Product")).ToArray(),
        new[] { new FpbOperatorSpec("Wash", F("Dirty", "Water"), F("Water", "Clean")) });

    private static FpbProcessSpec Fork() => new("Fork", "lib.aml",
        new[] { "In", "Left", "Right", "Out" }.Select(n => new FpbStateSpec(n, "Product")).ToArray(),
        new[]
        {
            new FpbOperatorSpec("Split", F("In"), new[] { new FpbFlowSpec("Left", "alternative"), new FpbFlowSpec("Right", "alternative") }),
            new FpbOperatorSpec("Join", F("Left", "Right"), F("Out")),
        });

    [Fact]
    public void A_state_that_loops_back_does_not_send_the_arrangement_into_a_cycle()
    {
        var a = FpbLayout.Arrange(Loop());
        Assert.Equal(4, a.States.Count);
        Assert.Equal(2, a.Operators.Count);
        // Both operators are placed, and not on top of each other.
        Assert.False(Overlap(a.Operators["Wash"], a.Operators["Rinse"]));
    }

    [Fact]
    public void Names_with_umlauts_and_spaces_are_keys_like_any_other()
    {
        var spec = new FpbProcessSpec("Gehäuse", "lib.aml",
            new[] { new FpbStateSpec("Altgerät", "Product"), new FpbStateSpec("Zerlegtes Gerät", "Product") },
            new[] { new FpbOperatorSpec("Gerät zerlegen", F("Altgerät"), F("Zerlegtes Gerät")) });
        var a = FpbLayout.Arrange(spec);
        Assert.Contains("Gerät zerlegen", a.Operators.Keys);
        Assert.Contains("Zerlegtes Gerät", a.States.Keys);
    }
}
