using AmlMcp;
using Xunit;

namespace AmlMcp.Tests;

public class FpbRulesTests
{
    private static string[] Ids(string list) => list.Split(' ');

    [Fact]
    public void The_catalogue_has_the_24_rules_of_ModelChecker_and_two_extra()
    {
        Assert.Equal(26, FpbRules.All.Count);
        Assert.Equal(
            Ids("A2 A3 A4 B1 B2 B3 B6 C1 C2 C3 C4 C5 C9 D1 D7 D8 E5 F5 F8 F9 G1 G3 G4 G6 X1 X2"),
            FpbRules.All.Select(r => r.Id).ToArray());
    }

    [Fact]
    public void Severities_are_those_of_the_catalogue()
    {
        void Expect(FpbSeverity severity, string ids)
        {
            foreach (var id in Ids(ids))
                Assert.Equal(severity, FpbRules.ById(id).Severity);
        }
        Expect(FpbSeverity.Error, "A2 B1 B2 B3 B6 C1 C2 C3 C4 D1 E5 G3");
        Expect(FpbSeverity.Warning, "A3 A4 C5 C9 D7 F5 F8 G1 G4");
        Expect(FpbSeverity.Info, "D8 F9 G6 X1 X2");
    }

    [Fact]
    public void The_two_extras_are_decidable_but_unchecked()
    {
        Assert.Equal(new[] { "X1", "X2" }, FpbRules.DecidableButUnchecked.Select(r => r.Id).OrderBy(i => i).ToArray());
        Assert.All(FpbRules.DecidableButUnchecked, r => Assert.NotNull(r.NotCheckable));
    }

    [Fact]
    public void Every_rule_of_FPB_js_is_checked()
    {
        Assert.Equal(24, FpbRules.Checkable.Count());
        Assert.All(FpbRules.Checkable, r => Assert.Null(r.NotCheckable));
        Assert.All(FpbRules.Checkable, r => Assert.False(r.Decidable, r.Id));
        Assert.Equal(FpbRules.All.Where(r => !r.Id.StartsWith('X')).Select(r => r.Id), FpbRules.Checkable.Select(r => r.Id));
    }

    [Fact]
    public void Every_rule_has_a_title()
    {
        Assert.All(FpbRules.All, r => Assert.False(string.IsNullOrWhiteSpace(r.Title), r.Id));
    }

    [Fact]
    public void Partly_checked_rules_say_what_they_leave_out()
    {
        foreach (var id in Ids("B1 B2 B3 B6 E5 F5 F8 F9"))
            Assert.False(string.IsNullOrWhiteSpace(FpbRules.ById(id).Limits), id);
    }

    [Fact]
    public void An_unknown_id_is_a_defect()
    {
        Assert.Throws<KeyNotFoundException>(() => FpbRules.ById("Z9"));
    }
}
