using Xunit;

namespace AmlMcp.Tests;

public sealed class FpbProcessSpecTests
{
    internal static FpbProcessSpec Sound() => new("Drilling", "lib/VDI_FPD_DomainLibrary_v0.7.aml",
        new[] { new FpbStateSpec("Blank", "Product"), new FpbStateSpec("Drilled blank", "Product"), new FpbStateSpec("Power", "Energy") },
        new[]
        {
            new FpbOperatorSpec("Drill", new[] { new FpbFlowSpec("Blank"), new FpbFlowSpec("Power") },
                new[] { new FpbFlowSpec("Drilled blank") }, new[] { "Drill press" }),
        },
        new[] { new FpbResourceSpec("Drill press") });

    private static IReadOnlyList<string> Faults(FpbProcessSpec spec) => FpbSpec.Faults(spec);

    [Fact]
    public void A_sound_description_has_no_faults() => Assert.Empty(Faults(Sound()));

    [Fact]
    public void An_operator_naming_a_state_that_is_not_declared_is_a_fault()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill", new[] { new FpbFlowSpec("Steel") }, new[] { new FpbFlowSpec("Drilled blank") }) } };
        var fault = Assert.Single(Faults(spec));
        Assert.Contains("Drill", fault);
        Assert.Contains("Steel", fault);
    }

    [Fact]
    public void An_operator_using_a_resource_that_is_not_declared_is_a_fault()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill", new[] { new FpbFlowSpec("Blank") }, new[] { new FpbFlowSpec("Drilled blank") }, new[] { "Lathe" }) } };
        var fault = Assert.Single(Faults(spec));
        Assert.Contains("Drill", fault);
        Assert.Contains("Lathe", fault);
    }

    [Fact]
    public void A_state_kind_other_than_product_energy_information_is_a_fault()
    {
        var spec = Sound() with { States = Sound().States.Append(new FpbStateSpec("Vibration", "Noise")).ToList() };
        var fault = Assert.Single(Faults(spec));
        Assert.Contains("Vibration", fault);
        Assert.Contains("Noise", fault);
    }

    [Fact]
    public void A_flow_kind_other_than_normal_parallel_alternative_is_a_fault()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill", new[] { new FpbFlowSpec("Blank", "usage") }, new[] { new FpbFlowSpec("Drilled blank") }) } };
        Assert.Contains("usage", Assert.Single(Faults(spec)));
    }

    [Fact]
    public void Two_states_with_one_name_are_a_fault()
    {
        var spec = Sound() with { States = Sound().States.Append(new FpbStateSpec("blank", "Energy")).ToList() };
        Assert.Contains("Blank", string.Join("|", Faults(spec)), StringComparison.OrdinalIgnoreCase);
        Assert.NotEmpty(Faults(spec));
    }

    [Fact]
    public void A_state_and_an_operator_with_one_name_are_a_fault()
    {
        // They become siblings below the process, so one path would name two things.
        var spec = Sound() with { States = Sound().States.Append(new FpbStateSpec("Drill", "Energy")).ToList() };
        Assert.NotEmpty(Faults(spec));
    }

    [Fact]
    public void A_description_without_an_operator_is_a_fault()
    {
        var spec = Sound() with { Operators = Array.Empty<FpbOperatorSpec>() };
        var fault = Assert.Single(Faults(spec));
        Assert.Contains("operator", fault, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("process", fault, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_name_with_a_slash_is_a_fault()
    {
        var spec = Sound() with { States = Sound().States.Append(new FpbStateSpec("In/Out", "Energy")).ToList() };
        Assert.Contains("In/Out", Assert.Single(Faults(spec)));
    }

    [Fact]
    public void A_part_is_refused_until_part_C()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill", new[] { new FpbFlowSpec("Blank") }, new[] { new FpbFlowSpec("Drilled blank") }, Part: "parts/drill.aml") } };
        var fault = Assert.Single(Faults(spec));
        Assert.Contains("Part C", fault);
    }

    [Fact]
    public void A_name_with_umlauts_and_spaces_is_not_a_fault()
    {
        var spec = new FpbProcessSpec("Gehäuse prüfen", "lib.aml",
            new[] { new FpbStateSpec("Notebook", "Product"), new FpbStateSpec("Zerlegtes Notebook", "Product") },
            new[] { new FpbOperatorSpec("Notebook zerlegen", new[] { new FpbFlowSpec("Notebook") }, new[] { new FpbFlowSpec("Zerlegtes Notebook") }) });
        Assert.Empty(Faults(spec));
    }

    [Fact]
    public void Every_fault_is_reported_at_once()
    {
        var spec = new FpbProcessSpec("", "", new[] { new FpbStateSpec("A", "Noise") },
            new[] { new FpbOperatorSpec("Op", new[] { new FpbFlowSpec("B") }, Array.Empty<FpbFlowSpec>()) });
        Assert.True(Faults(spec).Count >= 3);
    }

    [Fact]
    public void The_same_state_taken_twice_by_one_operator_is_a_fault()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill",
            new[] { new FpbFlowSpec("Blank"), new FpbFlowSpec("blank", "parallel") }, new[] { new FpbFlowSpec("Drilled blank") }) } };
        var fault = Assert.Single(Faults(spec));
        Assert.Contains("Drill", fault);
        Assert.Contains("twice", fault);
    }

    [Fact]
    public void The_same_state_given_twice_by_one_operator_is_a_fault()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill",
            new[] { new FpbFlowSpec("Blank") }, new[] { new FpbFlowSpec("Drilled blank"), new FpbFlowSpec("Drilled blank") }) } };
        Assert.Contains("twice", Assert.Single(Faults(spec)));
    }

    [Fact]
    public void The_same_resource_used_twice_by_one_operator_is_a_fault()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill", new[] { new FpbFlowSpec("Blank") },
            new[] { new FpbFlowSpec("Drilled blank") }, new[] { "Drill press", "Drill press" }) } };
        Assert.Contains("twice", Assert.Single(Faults(spec)));
    }

    [Fact]
    public void A_state_may_be_taken_and_given_by_one_operator_which_is_a_loop()
    {
        var spec = Sound() with { Operators = new[] { new FpbOperatorSpec("Drill",
            new[] { new FpbFlowSpec("Blank"), new FpbFlowSpec("Power") }, new[] { new FpbFlowSpec("Drilled blank"), new FpbFlowSpec("Power") }) } };
        Assert.Empty(Faults(spec));
    }

    [Fact]
    public void The_fallback_name_of_the_system_limit_is_never_a_name_that_is_taken()
    {
        var spec = new FpbProcessSpec("Wash", "lib.aml",
            new[] { new FpbStateSpec("Wash system limit", "Product"), new FpbStateSpec("Wash system limit 2", "Product") },
            new[] { new FpbOperatorSpec("Wash", new[] { new FpbFlowSpec("Wash system limit") }, new[] { new FpbFlowSpec("Wash system limit 2") }) });
        var name = FpbSpec.SystemLimitName(spec);
        Assert.DoesNotContain(name, new[] { "Wash", "Wash system limit", "Wash system limit 2" }, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(Faults(spec));
    }
}
