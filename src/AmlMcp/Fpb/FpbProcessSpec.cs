namespace AmlMcp;

/// <summary>A state of the process. <paramref name="Kind"/> is Product, Energy or Information.</summary>
public sealed record FpbStateSpec(string Name, string Kind, string? Description = null);

/// <summary>A technical resource. It lies outside the system limit and is joined to its operators by usage.</summary>
public sealed record FpbResourceSpec(string Name, string? Description = null);

/// <summary>A flow from or to a state. <paramref name="Flow"/> is normal (the default), parallel or alternative.</summary>
public sealed record FpbFlowSpec(string State, string? Flow = null);

/// <summary>
/// An operator and what it takes and gives. A flow exists because a state is named here, so a
/// flow from state to state is unsayable rather than caught. <paramref name="Part"/> is there
/// so the shape does not change when stored parts arrive.
/// </summary>
public sealed record FpbOperatorSpec(string Name, IReadOnlyList<FpbFlowSpec> Inputs, IReadOnlyList<FpbFlowSpec> Outputs,
    IReadOnlyList<string>? Uses = null, string? Description = null, string? Part = null);

public sealed record FpbProcessSpec(string Name, string Library, IReadOnlyList<FpbStateSpec> States,
    IReadOnlyList<FpbOperatorSpec> Operators, IReadOnlyList<FpbResourceSpec>? Resources = null,
    string? SystemLimit = null, string? Description = null);

public static class FpbSpec
{
    public static readonly string[] StateKinds = { "Product", "Energy", "Information" };
    public static readonly string[] FlowKinds = { "normal", "parallel", "alternative" };

    /// <summary>
    /// The name of the system limit: the one asked for, else the process name. The process name is
    /// taken when a state, operator or resource already has it (a process called like its only
    /// operator), and the system limit then says what it is.
    /// </summary>
    public static string SystemLimitName(FpbProcessSpec spec)
    {
        if (!string.IsNullOrWhiteSpace(spec.SystemLimit)) return spec.SystemLimit!;
        var taken = (spec.States ?? Array.Empty<FpbStateSpec>()).Select(s => s.Name)
            .Concat((spec.Operators ?? Array.Empty<FpbOperatorSpec>()).Select(o => o.Name))
            .Concat((spec.Resources ?? Array.Empty<FpbResourceSpec>()).Select(r => r.Name));
        if (!taken.Contains(spec.Name, StringComparer.OrdinalIgnoreCase)) return spec.Name;
        var all = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var name = $"{spec.Name} system limit";
        for (var n = 2; all.Contains(name); n++) name = $"{spec.Name} system limit {n}";
        return name;
    }

    /// <summary>
    /// What is wrong with a description, as far as the description alone can tell. Every fault
    /// names where it sits, so that one answer is enough to fix them all.
    /// </summary>
    public static IReadOnlyList<string> Faults(FpbProcessSpec spec)
    {
        var faults = new List<string>();
        // A list with a hole in it (a null from a client) cannot be read further, and saying so is
        // all the description can tell.
        if (spec.States?.Any(s => s is null) == true) faults.Add("The list of states has an empty entry.");
        if (spec.Operators?.Any(o => o is null) == true) faults.Add("The list of operators has an empty entry.");
        if (spec.Resources?.Any(r => r is null) == true) faults.Add("The list of resources has an empty entry.");
        foreach (var op in (spec.Operators ?? Array.Empty<FpbOperatorSpec>()).Where(o => o is not null))
            if (op.Inputs?.Any(f => f is null) == true || op.Outputs?.Any(f => f is null) == true)
                faults.Add($"Operator '{op.Name}' has an empty entry among its inputs or outputs.");
        if (faults.Count > 0) return faults;

        var states = spec.States ?? Array.Empty<FpbStateSpec>();
        var operators = spec.Operators ?? Array.Empty<FpbOperatorSpec>();
        var resources = spec.Resources ?? Array.Empty<FpbResourceSpec>();

        if (string.IsNullOrWhiteSpace(spec.Name)) faults.Add("The process is without a name.");
        WriteSpec.NoSlash(spec.Name, "The process", faults);
        if (string.IsNullOrWhiteSpace(spec.Library))
            faults.Add("The description names no library. Say which FPD library file the process is written against.");

        // A description of resources and states with no operator would be written as a document
        // that the importer reads as empty, since the operator is what makes it a process.
        if (operators.Count == 0)
            faults.Add("The process has no operator. A process is what its operators do to its states, so " +
                       "describe at least one operator with the states it takes and gives.");

        // State, operator, resource and the system limit become siblings below the process, so
        // one name for two of them would be one path for two things.
        var names = states.Select(s => (s.Name, What: "state"))
            .Concat(operators.Select(o => (o.Name, What: "operator")))
            .Concat(resources.Select(r => (r.Name, What: "resource")))
            .ToList();
        foreach (var (name, what) in names)
        {
            if (string.IsNullOrWhiteSpace(name)) faults.Add($"{(what == "operator" ? "An" : "A")} {what} is without a name.");
            WriteSpec.NoSlash(name, $"The {what}", faults);
        }
        WriteSpec.NoSlash(spec.SystemLimit, "The system limit", faults);
        foreach (var group in names.Where(n => !string.IsNullOrWhiteSpace(n.Name))
                     .GroupBy(n => n.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            faults.Add($"'{group.Key}' names {group.Count()} things ({string.Join(", ", group.Select(g => g.What))}). " +
                       "A name has to be one thing's alone.");
        if (!string.IsNullOrWhiteSpace(spec.SystemLimit) &&
            names.Any(n => string.Equals(n.Name, spec.SystemLimit, StringComparison.OrdinalIgnoreCase)))
            faults.Add($"The system limit is called '{spec.SystemLimit}', which a state, operator or resource already is.");

        foreach (var state in states)
            if (!StateKinds.Contains(state.Kind, StringComparer.OrdinalIgnoreCase))
                faults.Add($"State '{state.Name}' has the kind '{state.Kind}'. Use Product, Energy or Information.");

        var declaredStates = new HashSet<string>(states.Select(s => s.Name ?? ""), StringComparer.OrdinalIgnoreCase);
        var declaredResources = new HashSet<string>(resources.Select(r => r.Name ?? ""), StringComparer.OrdinalIgnoreCase);
        foreach (var op in operators)
        {
            Flows(op, "takes", op.Inputs, declaredStates, faults);
            Flows(op, "gives", op.Outputs, declaredStates, faults);
            foreach (var used in op.Uses ?? Array.Empty<string>())
                if (!declaredResources.Contains(used ?? ""))
                    faults.Add($"Operator '{op.Name}' uses the resource '{used}', which the description does not declare.");
            foreach (var twice in (op.Uses ?? Array.Empty<string>()).Where(u => u is not null)
                         .GroupBy(u => u, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
                faults.Add($"Operator '{op.Name}' uses the resource '{twice.Key}' twice. One usage is one line in the diagram.");
            if (!string.IsNullOrWhiteSpace(op.Part))
                faults.Add($"Operator '{op.Name}' names the part '{op.Part}'. Using a stored part comes with Part C.");
        }
        return faults;
    }

    private static void Flows(FpbOperatorSpec op, string verb, IReadOnlyList<FpbFlowSpec>? flows,
                              HashSet<string> declared, List<string> faults)
    {
        // Two flows between the same two ends are one connection drawn twice, which FPB.js reports as C5.
        foreach (var twice in (flows ?? Array.Empty<FpbFlowSpec>()).Where(f => f.State is not null)
                     .GroupBy(f => f.State, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            faults.Add($"Operator '{op.Name}' {verb} the state '{twice.Key}' twice. One flow is one line in the diagram.");
        foreach (var flow in flows ?? Array.Empty<FpbFlowSpec>())
        {
            if (!declared.Contains(flow.State ?? ""))
                faults.Add($"Operator '{op.Name}' {verb} the state '{flow.State}', which the description does not declare.");
            if (!string.IsNullOrWhiteSpace(flow.Flow) && !FlowKinds.Contains(flow.Flow, StringComparer.OrdinalIgnoreCase))
                faults.Add($"Operator '{op.Name}' {verb} '{flow.State}' as '{flow.Flow}'. Use normal, parallel or alternative.");
        }
    }
}
