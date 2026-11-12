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
    public void The_catalogue_holds_every_rule_of_the_complete_guideline()
        => Assert.Equal(66, GuidelineRules.All.Count);

    [Fact]
    public void Every_rule_has_a_unique_id()
        => Assert.Equal(66, GuidelineRules.All.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());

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
    public void Twenty_six_rules_are_checked()
        => Assert.Equal(26, GuidelineRules.Checkable.Count);

    // A rule the file could answer is not the same as one nothing could answer, and calling the
    // first kind undecidable would be the same lie as leaving it out of the catalogue.
    [Fact]
    public void A_rule_the_file_could_answer_is_counted_apart()
    {
        Assert.Equal(["A_RV_02", "A_VR_01"],
            GuidelineRules.DecidableButUnchecked.Select(r => r.Id).Order(StringComparer.Ordinal));
        Assert.All(GuidelineRules.Checkable, r => Assert.False(r.Decidable));
    }

    [Fact]
    public void Every_rule_comes_from_the_complete_german_guideline()
    {
        Assert.All(GuidelineRules.All, r => Assert.Equal("V1.4.6", r.Source));
        Assert.Contains("V1.4.6", GuidelineRules.Sources, StringComparison.Ordinal);
        Assert.Contains("V1.0.0", GuidelineRules.Sources, StringComparison.Ordinal);
    }

    // The families the English edition does not have at all. Their absence was the gap that made
    // the catalogue's own count wrong.
    [Fact]
    public void The_families_only_the_newer_guideline_carries_are_there()
    {
        foreach (var id in new[] { "A_NKE_01", "A_ENKD_01", "A_EKM_01", "AV_V_08", "A_RV_01", "A_VR_01", "A_AE_ME_07", "A_S_4" })
            Assert.Equal(id, GuidelineRules.ById(id).Id);
    }

    [Fact]
    public void A_rule_that_is_only_half_decided_says_what_it_leaves_out()
    {
        foreach (var id in new[] { "A_NKK_01", "A_NKA_01", "A_AE_ME_02", "A_S_1" })
            Assert.False(string.IsNullOrWhiteSpace(GuidelineRules.ById(id).Limits), id);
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
