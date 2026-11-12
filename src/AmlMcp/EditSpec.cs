using System.ComponentModel;

namespace AmlMcp;

/// <summary>
/// One change to a document. A model passes a list of these, never XML: the server decides how a
/// change is spelled in CAEX, as it does when it writes a whole document.
///
/// Which fields an operation needs is in <see cref="Required"/>, and <see cref="Faults"/> says what
/// is missing before any document is opened, so a typo costs nothing.
/// </summary>
/// <param name="Op">The operation, one of the names in <see cref="Required"/>.</param>
/// <param name="Target">The element, interface or attribute the operation works on, as a path or an ID.</param>
/// <param name="Parent">For addElement: the element or instance hierarchy the new one goes into.</param>
/// <param name="Name">The name of what is added, renamed, set or removed.</param>
/// <param name="Class">A class path, for setClass and for a new element's class.</param>
/// <param name="Role">A role class path, for setRole.</param>
/// <param name="Value">An attribute's value.</param>
/// <param name="Unit">An attribute's unit.</param>
/// <param name="From">The interface a link starts at.</param>
/// <param name="To">The interface a link ends at.</param>
/// <param name="Library">The class library a class is added to.</param>
/// <param name="Kind">The kind of class: RoleClass, InterfaceClass, SystemUnitClass or AttributeType.</param>
public sealed record EditOperation(
    [property: Description("addElement, removeElement, renameElement, setClass, setRole, addLibraryClass, setAttribute, removeAttribute, addInterface, removeInterface, addLink, removeLink, setDescription or setVersion.")]
    string Op,
    [property: Description("The element, interface or attribute to work on, as a path such as 'Plant/Station1' or as an ID.")]
    string? Target = null,
    [property: Description("For addElement: the element or instance hierarchy the new element goes into.")]
    string? Parent = null,
    [property: Description("The name of what is added, renamed, set or removed. It holds no slash.")]
    string? Name = null,
    [property: Description("A class path, for setClass and for the class of a new element.")]
    string? Class = null,
    [property: Description("A role class path, for setRole.")]
    string? Role = null,
    [property: Description("An attribute's value.")]
    string? Value = null,
    [property: Description("An attribute's unit.")]
    string? Unit = null,
    [property: Description("The interface a link starts at, as 'element/interface'.")]
    string? From = null,
    [property: Description("The interface a link ends at, as 'element/interface'.")]
    string? To = null,
    [property: Description("The class library a class is added to.")]
    string? Library = null,
    [property: Description("RoleClass, InterfaceClass, SystemUnitClass or AttributeType.")]
    string? Kind = null)
{
    /// <summary>
    /// Every operation and the fields it cannot do without. The list is the operation set: it covers
    /// what the reference check can report as a problem, which is what a real document is known to
    /// need, plus the least that lets a model extend one.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> Required =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["addElement"] = ["parent", "name"],
            ["removeElement"] = ["target"],
            ["renameElement"] = ["target", "name"],
            ["setClass"] = ["target", "class"],
            ["setRole"] = ["target", "role"],
            ["addLibraryClass"] = ["library", "name", "kind"],
            ["setAttribute"] = ["target", "name"],
            ["removeAttribute"] = ["target", "name"],
            ["addInterface"] = ["target", "name"],
            ["removeInterface"] = ["target", "name"],
            ["addLink"] = ["from", "to"],
            ["removeLink"] = ["from", "to"],
            ["setDescription"] = ["target", "value"],
            ["setVersion"] = ["target", "value"],
        };

    /// <summary>What is wrong with this operation on its own, before any document is opened.</summary>
    public IReadOnlyList<string> Faults()
    {
        var faults = new List<string>();

        if (string.IsNullOrWhiteSpace(Op) || !Required.TryGetValue(Op, out var required))
        {
            faults.Add($"There is no operation '{Op}'. The operations are: " +
                       string.Join(", ", Required.Keys) + ".");
            return faults;
        }

        // removeLink is the one operation with two ways to say what it means: the two sides, or
        // the link itself. A link whose partner is gone has no two sides left to name.
        if (Op == "removeLink" && !string.IsNullOrWhiteSpace(Target))
        {
            WriteSpec.NoSlash(Name, "The name", faults);
            return faults;
        }

        foreach (var field in required)
            if (string.IsNullOrWhiteSpace(Field(field)))
                faults.Add($"'{Op}' needs '{field}'" +
                           (Op == "removeLink" ? ", or 'target' with the link's name or ID." : "."));

        WriteSpec.NoSlash(Name, "The name", faults);
        return faults;
    }

    private string? Field(string name) => name switch
    {
        "target" => Target,
        "parent" => Parent,
        "name" => Name,
        "class" => Class,
        "role" => Role,
        "value" => Value,
        "from" => From,
        "to" => To,
        "library" => Library,
        "kind" => Kind,
        _ => null,
    };
}
