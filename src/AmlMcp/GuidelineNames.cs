using System.Xml.Linq;

namespace AmlMcp;

/// <summary>
/// One place in a document that does not follow one rule. The rule is an ID from
/// <see cref="GuidelineRules"/>, so a finding can be looked up, argued with and repaired.
/// </summary>
/// <param name="Rule">The rule's ID.</param>
/// <param name="Where">The place, as a reader of the document would name it.</param>
/// <param name="Problem">What is there.</param>
/// <param name="Expected">What the rule asks for instead.</param>
public sealed record Finding(string Rule, string Where, string Problem, string Expected);

/// <summary>
/// The naming rules, checked to the edge of what a machine can decide.
///
/// The guideline's casing rules rest on word boundaries, and a name does not carry them:
/// "Rollconveyor" is wrong and "Roboter" is right, and nothing but a dictionary tells them apart.
/// So these checks decide the part that is written down in the name itself, the first letter and
/// the separators, and the catalogue says what is left over. A checker that guesses teaches people
/// to ignore it.
/// </summary>
public static class GuidelineNames
{
    private static XNamespace C => AmlModel.C;

    private static readonly char[] Separators = ['_', '-', ' ', '\t'];

    /// <summary>The four kinds of class library, which are also the four legal type components.</summary>
    public static readonly string[] LibraryKinds =
        ["RoleClassLib", "InterfaceClassLib", "SystemUnitClassLib", "AttributeTypeLib"];

    private static readonly string[] ClassKinds = ["RoleClass", "InterfaceClass", "SystemUnitClass"];

    /// <summary>Type words a class name should not carry, as a whole word at its end.</summary>
    private static readonly string[] TypeWords =
        ["RoleClass", "InterfaceClass", "SystemUnitClass", "AttributeType", "SUC", "RC", "IC", "ICL", "ATL"];

    /// <summary>
    /// The decidable part of PascalCasing: something is there, it starts with a capital letter, and
    /// nothing inside it separates words where the convention wants none.
    /// </summary>
    public static bool IsPascalCase(string name) =>
        name.Length > 0 && char.IsUpper(name[0]) && name.IndexOfAny(Separators) < 0;

    /// <summary>
    /// The decidable part of lower camel casing. Section 1.2 of the guideline excludes proper names
    /// and acronyms such as IOSB or IP from its casing rules, so a name written entirely in capitals
    /// passes.
    /// </summary>
    public static bool IsCamelCase(string name) =>
        name.Length > 0 && name.IndexOfAny(Separators) < 0
        && (char.IsLower(name[0]) || name.All(c => !char.IsLetter(c) || char.IsUpper(c)));

    public static IEnumerable<XElement> Libraries(AmlModel m) =>
        m.Root.Elements().Where(e => LibraryKinds.Contains(e.Name.LocalName));

    /// <summary>A_NKL_01, A_NKL_04 and A_NKL_05: how a library is named.</summary>
    public static IEnumerable<Finding> LibraryNames(AmlModel m)
    {
        var libraries = Libraries(m).ToList();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var library in libraries)
        {
            var name = AmlModel.NameOf(library);
            var kind = library.Name.LocalName;

            if (!seen.Add(name))
            {
                yield return new Finding("A_NKL_01", name,
                    $"the name '{name}' is used twice in this document",
                    "a name no other library in the document carries");
                continue;
            }

            var parts = name.Split('_');
            if (parts.Length != 3 || parts.Any(p => p.Length == 0))
            {
                yield return new Finding("A_NKL_01", name,
                    $"the name has {parts.Count(p => p.Length > 0)} usable name component(s) separated by '_'",
                    "three components, Prefix_Domain_Type, none of them empty");
                continue;
            }

            if (Malformed(parts) is { } problem)
            {
                yield return new Finding("A_NKL_01", name, problem,
                    "every component PascalCased and built from letters, digits and hyphens, with dots allowed in the domain");
                continue;
            }

            var subDomains = parts[1].Split('.');
            if (subDomains.Any(s => s.Length == 0))
                yield return new Finding("A_NKL_04", name,
                    $"the domain '{parts[1]}' has an empty sub-domain",
                    "a main domain, and sub-domains separated by single dots");
            else if (subDomains.FirstOrDefault(s => !IsPascalCase(s)) is { } wrong)
                yield return new Finding("A_NKL_04", name,
                    $"the sub-domain '{wrong}' is not PascalCased",
                    "every sub-domain PascalCased");

            if (!string.Equals(parts[2], kind, StringComparison.Ordinal))
                yield return new Finding("A_NKL_05", name,
                    $"the type component says '{parts[2]}' while the library is a {kind}",
                    kind);
        }
    }

    /// <summary>What is wrong with the three components themselves, or null when nothing is.</summary>
    private static string? Malformed(string[] parts)
    {
        for (var i = 0; i < parts.Length; i++)
        {
            var allowed = i == 1
                ? parts[i].All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.')
                : parts[i].All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
            if (!allowed)
                return $"the component '{parts[i]}' uses a character the convention does not allow";
            if (!IsPascalCase(parts[i]))
                return $"the component '{parts[i]}' is not PascalCased";
        }
        return null;
    }

    /// <summary>A_NKK_01 and A_NKK_02: how a class is named.</summary>
    public static IEnumerable<Finding> ClassNames(AmlModel m)
    {
        foreach (var cls in m.Root.Descendants().Where(e => ClassKinds.Contains(e.Name.LocalName)))
        {
            var name = AmlModel.NameOf(cls);
            var where = AmlModel.DisplayPathOf(cls);

            if (!IsPascalCase(name))
                yield return new Finding("A_NKK_01", where,
                    $"the class name '{name}' is not PascalCased",
                    "a name that starts with a capital letter and separates no words");

            if (CarriesItsType(name) is { } word)
                yield return new Finding("A_NKK_02", where,
                    $"the class name '{name}' ends in '{word}', which is its type",
                    "a name without the type in it, such as Roboter instead of Roboter_SUC");
        }
    }

    /// <summary>
    /// The type word a class name ends in, as a whole word. Matching anywhere would call
    /// "Pneumatic" a class that carries the abbreviation IC.
    /// </summary>
    private static string? CarriesItsType(string name)
    {
        foreach (var word in TypeWords)
        {
            if (name.EndsWith("_" + word, StringComparison.OrdinalIgnoreCase)) return word;
            if (word.Length > 3 && name.EndsWith(word, StringComparison.Ordinal) && name.Length > word.Length)
                return word;
        }
        return null;
    }

    /// <summary>A_NKA_01: how an attribute or an attribute type is named.</summary>
    public static IEnumerable<Finding> AttributeNames(AmlModel m)
    {
        foreach (var attribute in m.Root.Descendants()
                     .Where(e => e.Name.LocalName is "Attribute" or "AttributeType"))
        {
            var name = AmlModel.NameOf(attribute);
            if (IsCamelCase(name)) continue;

            yield return new Finding("A_NKA_01", Where(attribute),
                $"the name '{name}' is not camelCased",
                "a name that starts with a lower-case letter and separates no words");
        }
    }

    /// <summary>An attribute's place: the class or element that holds it, and its own name.</summary>
    internal static string Where(XElement attribute)
    {
        var owner = attribute.Parent;
        var prefix = owner is null || owner.Name == C + "CAEXFile" ? "" : AmlModel.DisplayPathOf(owner);
        var name = AmlModel.NameOf(attribute);
        return prefix.Length == 0 ? name : prefix + "/" + name;
    }
}
