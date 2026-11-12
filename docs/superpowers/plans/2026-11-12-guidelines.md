# Library guideline check Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A read-only tool that checks a document against the AutomationML
library conventions and reports findings that name the rule they come from.

**Architecture:** A catalogue of all 49 rules as data, two check files (names
and casing; everything else), one orchestrator that decides a document's scope
and collects findings, and one tool that renders them. Nothing blocks a write.

**Tech Stack:** C# / .NET 10, xUnit, System.Xml.Linq, the existing `AmlModel`.

**Spec:** `docs/superpowers/specs/2026-11-12-guidelines-design.md`

## Global Constraints

- Build and test with `~/.dotnet/dotnet.exe`. The `dotnet` on PATH is 8.0.418
  and must not be used.
- Every finding carries a rule ID that exists in the catalogue.
- No guideline finding refuses a write, an edit or a preview.
- Checks read the model; none of them modify it.
- Text answers keep the server's voice: plain sentences, no exclamation, no
  severity words beyond "mandatory" and "recommendation".
- Comments say why, not what.

## Scope rules (used by several tasks)

- `IsLibraryFile(m)`: the document has at least one class library element
  (`RoleClassLib`, `InterfaceClassLib`, `SystemUnitClassLib`, `AttributeTypeLib`)
  and no `InstanceHierarchy`.
- Rules whose subject is a published library (A_NM_01, A_NKL_01, A_NKL_04,
  A_NKL_05, A_NKD_01, A_NKD_02, A_NKD_03, A_V_01, A_AE_ME_05) run only for a
  library file.
- Every other rule runs wherever its subject exists.
- The tool's `library` parameter overrides the decision: `true` forces library
  scope, `false` forces project scope, null decides by content.

## Review Focus

- A document with a BOM or with CRLF reaches the checker as text from
  `AmlModel`; no check may depend on line endings or on byte offsets.
- A library name with a trailing or leading `_` splits into empty components;
  every component check must survive an empty string without throwing.
- An `AttributeDataType` with a prefix bound to the XSD namespace but spelled
  `xsd:` is correct; only an unknown local name is a finding.
- A document whose external reference is a URL must be reported once, under
  A_S_3, not three times under A_S_1, A_S_2 and A_S_3.
- A library with ninety untyped attributes must produce ninety structured
  findings and one line of text.

---

### Task 1: The catalogue

**Files:**
- Create: `src/AmlMcp/GuidelineRules.cs`
- Test: `test/AmlMcp.Tests/GuidelineCatalogTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public enum RulePriority { Mandatory, Recommendation }
  public sealed record GuidelineRule(string Id, string Area, string Requirement,
      RulePriority Priority, string Source, string? NotCheckable);
  public static class GuidelineRules
  {
      public static IReadOnlyList<GuidelineRule> All { get; }
      public static GuidelineRule ById(string id);      // throws on an unknown id
      public static IReadOnlyList<GuidelineRule> Checkable { get; }
  }
  ```
  `Source` is `"V1.4.6"` for the rules of sections 1.2 to 1.4 of the German
  guideline and `"V1.0.0"` for the rest. `NotCheckable` is null for a rule the
  server checks and otherwise one sentence saying what is missing.

- [ ] **Step 1: Write the failing test**

```csharp
public sealed class GuidelineCatalogTests
{
    [Fact] public void The_catalogue_holds_every_rule_of_both_documents()
        => Assert.Equal(49, GuidelineRules.All.Count);

    [Fact] public void Every_rule_has_a_unique_id()
        => Assert.Equal(49, GuidelineRules.All.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count());

    [Fact] public void A_rule_the_server_does_not_check_says_what_is_missing()
    {
        foreach (var rule in GuidelineRules.All.Where(r => r.NotCheckable is not null))
            Assert.False(string.IsNullOrWhiteSpace(rule.NotCheckable), rule.Id);
    }

    [Fact] public void Twenty_five_rules_are_checked()
        => Assert.Equal(25, GuidelineRules.Checkable.Count);

    [Fact] public void The_naming_rules_come_from_the_newer_german_guideline()
    {
        foreach (var id in new[] { "A_NKL_01", "A_NKD_01", "A_NKK_01", "A_NKA_01" })
            Assert.Equal("V1.4.6", GuidelineRules.ById(id).Source);
        Assert.Equal("V1.0.0", GuidelineRules.ById("A_V_03").Source);
    }

    [Fact] public void The_association_numbers_two_different_rules_A_S_02_and_A_S_2()
    {
        Assert.Contains("flat", GuidelineRules.ById("A_S_01").Requirement, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("_AMLExternalLibraries", GuidelineRules.ById("A_S_1").Requirement, StringComparison.Ordinal);
    }

    [Fact] public void An_unknown_id_is_an_error_and_not_a_silent_null()
        => Assert.Throws<KeyNotFoundException>(() => GuidelineRules.ById("A_X_99"));
}
```

- [ ] **Step 2: Run them and watch them fail**

Run: `~/.dotnet/dotnet.exe test test/AmlMcp.Tests --filter GuidelineCatalogTests`
Expected: FAIL, `GuidelineRules` does not exist.

- [ ] **Step 3: Write the catalogue**

All 49 entries, in document order: A_NM_01..03, A_NKL_01..06, A_NKD_01..03,
A_NKK_01..03, A_NKA_01..04, A_V_01..07, A_S_01..03, A_E_01..04, A_OM_1..5,
A_AE_ME_01..06, A_R_1..2, A_S_1..3. `Requirement` is one sentence in the
server's voice, not a quotation of the PDF. The 25 checkable ones are those
listed in the spec's coverage table.

- [ ] **Step 4: Run them and watch them pass**

Expected: PASS, 7/7.

- [ ] **Step 5: Commit**

```bash
git add src/AmlMcp/GuidelineRules.cs test/AmlMcp.Tests/GuidelineCatalogTests.cs docs/superpowers
git commit -m "feat(guidelines): add the rule catalogue"
```

---

### Task 2: Casing and library names

**Files:**
- Create: `src/AmlMcp/GuidelineNames.cs`
- Test: `test/AmlMcp.Tests/GuidelineNameTests.cs`

**Interfaces:**
- Consumes: `GuidelineRule`, `GuidelineRules.ById`.
- Produces:
  ```csharp
  public sealed record Finding(string Rule, string Where, string Problem, string Expected);
  public static class GuidelineNames
  {
      public static bool IsPascalCase(string name);   // decidable part only
      public static bool IsCamelCase(string name);    // decidable part only
      public static IEnumerable<Finding> LibraryNames(AmlModel m);  // A_NKL_01, A_NKL_04, A_NKL_05
      public static IEnumerable<Finding> ClassNames(AmlModel m);    // A_NKK_01, A_NKK_02
      public static IEnumerable<Finding> AttributeNames(AmlModel m);// A_NKA_01
  }
  ```

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory]
[InlineData("RollConveyor", true)]
[InlineData("Roboter", true)]
[InlineData("Roll_Conveyor", false)]
[InlineData("roll Conveyor", false)]
[InlineData("rollConveyor", false)]
[InlineData("", false)]
public void Pascal_casing_is_decided_by_the_first_letter_and_the_separators(string name, bool ok)
    => Assert.Equal(ok, GuidelineNames.IsPascalCase(name));

[Theory]
[InlineData("backColor", true)]
[InlineData("BackColor", false)]
[InlineData("back_color", false)]
[InlineData("IP", true)]            // 1.2 excludes proper names and acronyms
public void Camel_casing_lets_an_acronym_through(string name, bool ok)
    => Assert.Equal(ok, GuidelineNames.IsCamelCase(name));

[Fact] public void A_library_name_needs_three_components();        // "MyLib" -> A_NKL_01, says 1 of 3
[Fact] public void A_library_name_component_is_pascal_cased();     // "hspf_MasterClass_AttributeTypeLib" -> A_NKL_01
[Fact] public void A_domain_may_carry_sub_domains_separated_by_a_dot(); // "HSPF_RobotSystem.Welding_RoleClassLib" is clean
[Fact] public void An_empty_sub_domain_is_a_finding();             // "HSPF_Robot..Welding_RoleClassLib" -> A_NKL_04
[Fact] public void The_type_component_must_match_the_library_kind();// RoleClassLib named ..._SystemUnitClassLib -> A_NKL_05
[Fact] public void A_class_name_that_carries_its_type_is_a_recommendation(); // "Roboter_SUC" -> A_NKK_01 and A_NKK_02
[Fact] public void An_attribute_type_name_is_camel_cased();        // "SpeedValue" -> A_NKA_01
[Fact] public void A_library_name_that_ends_in_a_separator_does_not_throw();
```

- [ ] **Step 2: Run them and watch them fail**

Expected: FAIL, `GuidelineNames` does not exist.

- [ ] **Step 3: Implement**

`IsPascalCase`: non-empty, first character an uppercase letter, no `_`, `-` or
whitespace. `IsCamelCase`: non-empty, no `_`, `-` or whitespace, and either the
first character is a lowercase letter or the whole name is uppercase.
`LibraryNames` splits on `_`, requires three non-empty components, checks the
charset (`[A-Za-z0-9-]`, plus `.` in the domain), PascalCases each component
and each sub-domain, and compares the third component against the library
element's local name. Names are also checked for uniqueness within the
document (A_NKL_01).

- [ ] **Step 4: Run them and watch them pass**

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(guidelines): check casing and library names"
```

---

### Task 3: File names

**Files:**
- Modify: `src/AmlMcp/GuidelineNames.cs`
- Test: `test/AmlMcp.Tests/GuidelineNameTests.cs`

**Interfaces:**
- Produces: `public static IEnumerable<Finding> FileName(AmlModel m)` covering
  A_NKD_01, A_NKD_02 and A_NKD_03. Runs only for a library file; the caller
  decides the scope.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void One_library_wants_the_library_name_the_edition_and_the_version_in_the_file_name();
// "AutomationML_ComponentBase_InterfaceClassLib_AMLEd2_1.1.0.aml" is clean
[Fact] public void A_file_name_whose_first_components_differ_from_the_library_name_is_a_finding();
[Fact] public void An_unknown_aml_edition_is_a_finding();          // "_AMLEd3_" -> A_NKD_01
[Fact] public void A_library_version_that_is_not_a_b_c_is_a_finding(); // "_1.1.aml" -> A_NKD_01
[Fact] public void Several_libraries_want_the_word_Libraries_in_the_file_name(); // A_NKD_02
[Fact] public void A_release_identifier_that_differs_from_the_origin_version_is_a_finding(); // A_NKD_02
[Fact] public void A_file_name_component_is_pascal_cased();        // A_NKD_03
```

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

The file name is `Path.GetFileName(m.FilePath)` without its extension, split on
`_`. One library: five components, the first three equal to the library's name,
the fourth `AMLEd1` or `AMLEd2`, the fifth `a.b.c`. Several libraries: five
components, the third the literal `Libraries`, the fifth equal to
`SourceDocumentInformation/@OriginVersion` when that is present.

- [ ] **Step 4: Run them and watch them pass**

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(guidelines): check library file names"
```

---

### Task 4: Self-identification, versioning, structuring

**Files:**
- Create: `src/AmlMcp/GuidelineCheck.cs`
- Test: `test/AmlMcp.Tests/GuidelineCheckTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  public static class GuidelineCheck
  {
      public static bool IsLibraryFile(AmlModel m);
      internal static IEnumerable<Finding> Identification(AmlModel m);  // A_NM_01
      internal static IEnumerable<Finding> Versions(AmlModel m);        // A_V_01, A_V_02, A_V_03
      internal static IEnumerable<Finding> Structure(AmlModel m);       // A_S_02
  }
  ```

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void A_library_file_names_its_origin();              // missing OriginVendorURL -> A_NM_01
[Fact] public void A_document_with_an_instance_hierarchy_is_not_a_library_file();
[Fact] public void A_library_without_a_version_is_a_mandatory_finding();  // A_V_01
[Fact] public void A_class_without_a_version_is_a_recommendation();       // A_V_02
[Theory] [InlineData("1.0.0", true)] [InlineData("1.0", false)]
         [InlineData("1.0.0-alpha0.1", true)] [InlineData("v1.0.0", false)]
public void A_version_follows_semantic_versioning(string value, bool ok);  // A_V_03
[Fact] public void A_nested_class_without_a_base_class_reference_is_a_recommendation(); // A_S_02
```

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

`Version` and `Description` are child elements of the CAEX object, not XML
attributes. Semver is `^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$`. A nested class is a
`RoleClass`, `InterfaceClass` or `SystemUnitClass` whose parent is a class of
the same kind; the reference checked is `RefBaseClassPath`.

- [ ] **Step 4: Run them and watch them pass**

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(guidelines): check identification, versions and nesting"
```

---

### Task 5: Attribute types, data types and units

**Files:**
- Modify: `src/AmlMcp/GuidelineCheck.cs`
- Test: `test/AmlMcp.Tests/GuidelineCheckTests.cs`

**Interfaces:**
- Produces: `internal static IEnumerable<Finding> Attributes(AmlModel m)`
  covering A_NKA_02, A_NKA_03, A_NKA_04, A_AE_ME_01, A_AE_ME_02, A_AE_ME_03,
  A_AE_ME_04 and A_AE_ME_05.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory] [InlineData("xs:double", true)] [InlineData("xsd:int", true)]
         [InlineData("double", false)] [InlineData("xs:number", false)]
public void A_data_type_is_one_of_the_xsd_built_ins(string value, bool ok);  // A_NKA_02
[Fact] public void A_unit_with_a_superscript_is_a_finding();        // "m²" -> A_NKA_03
[Fact] public void A_composite_unit_with_two_slashes_wants_parentheses(); // A_NKA_04
[Fact] public void An_attribute_type_without_a_semantic_reference_is_a_recommendation(); // A_AE_ME_01
[Fact] public void An_untyped_attribute_in_a_role_class_is_a_mandatory_finding(); // A_AE_ME_02
[Fact] public void An_attribute_type_without_a_description_says_what_is_missing(); // A_AE_ME_03
[Fact] public void A_string_attribute_with_a_unit_is_a_finding();   // A_AE_ME_04
[Fact] public void A_numeric_attribute_without_a_unit_is_a_finding();// A_AE_ME_04
[Fact] public void The_marker_ilb_counts_as_a_unit();               // A_AE_ME_04
[Fact] public void A_library_without_a_description_is_a_recommendation(); // A_AE_ME_05
[Fact] public void Ninety_untyped_attributes_are_ninety_findings();
```

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

The 44 XSD built-in datatypes as a set, matched on the local name after a
prefix; the numeric ones as a second set for A_AE_ME_04. A structure attribute
is one with nested `Attribute` children; it is treated like `xs:string`. The
superscript check covers U+00B2, U+00B3, U+00B9 and U+2070 to U+209F.

- [ ] **Step 4: Run them and watch them pass**

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(guidelines): check attribute types, data types and units"
```

---

### Task 6: External libraries and the orchestrator

**Files:**
- Modify: `src/AmlMcp/GuidelineCheck.cs`, `src/AmlMcp/Dto.cs`, `src/AmlMcp/Structured.cs`
- Test: `test/AmlMcp.Tests/GuidelineCheckTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  // in GuidelineCheck
  public static GuidelineInfo Run(AmlModel m, bool? library = null);
  internal static IEnumerable<Finding> ExternalLibraries(AmlModel m); // A_S_1, A_S_2, A_S_3
  // in Dto.cs
  public sealed record GuidelineFindingInfo(string Rule, string Priority, string Requirement,
      string Where, string Problem, string Expected);
  public sealed record GuidelineInfo(string Document, string Scope, bool Ok,
      int RulesChecked, int RulesNotCheckable, int Mandatory, int Recommendations,
      IReadOnlyList<GuidelineFindingInfo> Findings, string Source);
  ```
  `Scope` is `"library"` or `"project"`. `Source` names both documents with
  their versions.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void An_external_library_belongs_in_the_AMLExternalLibraries_folder(); // A_S_1
[Fact] public void Two_external_references_may_not_share_an_alias();                 // A_S_2
[Fact] public void An_absolute_path_is_a_finding();                                  // A_S_3
[Fact] public void A_url_is_reported_once_and_under_A_S_3();
[Fact] public void A_project_is_not_checked_against_the_library_naming_rules();
[Fact] public void The_library_flag_overrides_what_the_document_looks_like();
[Fact] public void Findings_come_mandatory_first_and_then_by_rule_id();
[Fact] public void Every_finding_names_a_rule_the_catalogue_knows();
[Fact] public void The_result_says_how_many_rules_were_not_checked();   // 24
[Fact] public void A_clean_library_has_no_findings();                   // built from Fixtures
```

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

`Run` decides the scope, collects the findings of every area, drops the
library-scope rules in project scope, sorts them and counts. A URL reference is
reported under A_S_3 only; A_S_1 and A_S_2 skip it.

- [ ] **Step 4: Run them and watch them pass**

- [ ] **Step 5: Commit**

```bash
git commit -m "feat(guidelines): check external libraries and collect findings"
```

---

### Task 7: The tool, the note after a write, the documents

**Files:**
- Modify: `src/AmlMcp/AmlTools.cs`, `src/AmlMcp/ServerInstructions.cs`,
  `README.md`, `CHANGELOG.md`, `src/AmlMcp/PACKAGE.md`,
  `plugin/Aml.Editor.Plugin.AmlMcp/PACKAGE.md`
- Test: `test/AmlMcp.Tests/GuidelineToolTests.cs`

**Interfaces:**
- Produces:
  ```csharp
  [McpServerTool(Name = "check_guidelines", ReadOnly = true, Idempotent = true,
                 Destructive = false, OpenWorld = false)]
  public static CallToolResult CheckGuidelines(DocumentStore store,
      string? document = null, bool? library = null);
  ```

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void The_tool_reports_one_line_per_rule_and_not_one_per_place();
[Fact] public void The_text_names_the_rule_id_and_its_priority();
[Fact] public void The_text_says_how_many_rules_the_server_cannot_check();
[Fact] public void A_document_outside_the_read_fence_is_refused();
[Fact] public void The_structured_half_carries_every_place();
[Fact] public void A_write_that_produced_a_library_with_mandatory_findings_says_so();
[Fact] public void A_write_of_a_project_says_nothing_about_guidelines();
[Fact] public void A_guideline_finding_does_not_refuse_a_write();
[Fact] public void An_edit_that_leaves_a_mandatory_finding_says_so_and_still_writes();
[Fact] public void Every_checkable_rule_can_be_emitted_by_the_checker();
```

The last one compares `GuidelineRules.Checkable` against the rule IDs the
checker can produce, gathered from a document built to violate all of them.

- [ ] **Step 2: Run them and watch them fail**

- [ ] **Step 3: Implement**

The tool guards and answers like its neighbours. The text groups findings by
rule: `A_NKL_01 (mandatory): ... 3 places: a, b, c`. The write and edit tools
gain one line, built from `GuidelineCheck.Run` on the model they produced, only
when the scope is library and a mandatory finding exists.

- [ ] **Step 4: Run the whole suite**

Run: `~/.dotnet/dotnet.exe test`
Expected: PASS, every test.

- [ ] **Step 5: Run the protocol test**

Run: `python test/smoke.py`
Expected: every expectation met, including the new tool.

- [ ] **Step 6: Update the documents and commit**

README gains the tool in the table and a paragraph on what the check is and is
not. CHANGELOG gains the entry under Unreleased. Both PACKAGE.md files name the
tool. The metadata check must stay green.

```bash
git commit -m "feat(guidelines): add the check_guidelines tool"
```
