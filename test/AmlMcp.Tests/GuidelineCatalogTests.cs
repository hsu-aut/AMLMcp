using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// The catalogue is the complete list of what the AutomationML association asks of a library,
/// including the rules this server cannot decide. A gap that is written down can be closed; a gap
/// that is silent is a lie about coverage.
/// </summary>
public sealed class GuidelineCatalogTests
{
    [Fact]
    public void The_catalogue_holds_every_rule_of_both_documents()
        => Assert.Equal(49, GuidelineRules.All.Count);

    [Fact]
    public void Every_rule_has_a_unique_id()
        => Assert.Equal(49, GuidelineRules.All.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());

    [Fact]
    public void A_rule_the_server_does_not_check_says_what_is_missing()
    {
        foreach (var rule in GuidelineRules.All.Where(r => r.NotCheckable is not null))
            Assert.False(string.IsNullOrWhiteSpace(rule.NotCheckable), rule.Id);
    }

    [Fact]
    public void Every_rule_states_its_requirement_in_one_sentence()
    {
        foreach (var rule in GuidelineRules.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(rule.Requirement), rule.Id);
            Assert.False(string.IsNullOrWhiteSpace(rule.Area), rule.Id);
        }
    }

    [Fact]
    public void Twenty_five_rules_are_checked()
        => Assert.Equal(25, GuidelineRules.Checkable.Count);

    [Fact]
    public void The_naming_rules_come_from_the_newer_german_guideline()
    {
        foreach (var id in new[] { "A_NKL_01", "A_NKD_01", "A_NKK_01", "A_NKA_01" })
            Assert.Equal("V1.4.6", GuidelineRules.ById(id).Source);
        Assert.Equal("V1.0.0", GuidelineRules.ById("A_V_03").Source);
    }

    // The association numbers its structuring rules A_S_01 to A_S_03 and its saving rules
    // A_S_1 to A_S_3. The catalogue keeps both as printed rather than renumbering either.
    [Fact]
    public void The_two_A_S_families_are_different_rules()
    {
        Assert.Contains("flat", GuidelineRules.ById("A_S_01").Requirement, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("_AMLExternalLibraries", GuidelineRules.ById("A_S_1").Requirement, StringComparison.Ordinal);
    }

    [Fact]
    public void An_unknown_id_is_an_error_and_not_a_silent_null()
        => Assert.Throws<KeyNotFoundException>(() => GuidelineRules.ById("A_X_99"));
}
