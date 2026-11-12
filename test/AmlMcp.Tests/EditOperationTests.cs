using Xunit;

namespace AmlMcp.Tests;

/// <summary>
/// What a model passes is checked before a document is even opened, so that a batch with a typo in
/// it costs nothing and the refusal names the operation rather than a line of XML.
/// </summary>
public sealed class EditOperationTests
{
    private static List<string> Faults(EditOperation operation) => operation.Faults().ToList();

    [Fact]
    public void An_unknown_operation_is_refused_and_lists_the_ones_there_are()
    {
        var faults = Faults(new EditOperation("deleteEverything", Target: "Plant/Station1"));

        var message = Assert.Single(faults);
        Assert.Contains("deleteEverything", message, StringComparison.Ordinal);
        Assert.Contains("addElement", message, StringComparison.Ordinal);
        Assert.Contains("removeLink", message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_operation_without_its_required_fields_is_refused_by_name()
    {
        var faults = Faults(new EditOperation("setAttribute", Target: "Plant/Station1"));

        var message = Assert.Single(faults);
        Assert.Contains("setAttribute", message, StringComparison.Ordinal);
        Assert.Contains("name", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_name_with_a_slash_in_it_is_refused()
    {
        var faults = Faults(new EditOperation("addElement", Parent: "Plant", Name: "Station/1"));

        Assert.Contains(faults, f => f.Contains("slash", StringComparison.Ordinal));
    }

    [Fact]
    public void An_operation_that_carries_what_it_needs_has_nothing_to_say()
    {
        Assert.Empty(Faults(new EditOperation("addElement", Parent: "Plant", Name: "Station1")));
        Assert.Empty(Faults(new EditOperation("removeElement", Target: "Plant/Station1")));
        Assert.Empty(Faults(new EditOperation("addLink", From: "Plant/Station1/Out", To: "Plant/Station2/In")));
    }
}
