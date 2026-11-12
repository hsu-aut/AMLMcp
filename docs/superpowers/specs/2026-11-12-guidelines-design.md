# Checking a document against the AutomationML library conventions

Stage 3 of the write path. Stage 1 taught the server to create a document,
stage 2 to change one. Both of them answer the question "is this CAEX?".
This stage answers a different one: "is this a library anyone else would want
to use?"

## Why

An assistant that writes AutomationML makes the same mistakes every time:
names that do not follow the casing the association settled on, libraries
without a Description, attributes without a type, units on strings. None of
these break the schema, so every gate the server has so far lets them through.
They are caught, if at all, by a person reading the file afterwards.

The AutomationML association has written those expectations down, with an ID
and a priority per rule. That turns the problem from a matter of taste into a
decidable one. A rule in a prompt is a request to the model; the same rule in
the server is an answer it cannot talk its way past, and an answer that carries
its own citation: a finding names the rule, so the model can repair it and a
person can argue with it.

## Source

**Authoritative:** *AutomationML Guideline für Bibliotheksentwicklung*, V1.4.6,
AutomationML e.V., February 2025 (German, 21 pages, complete). 66 rules in
sixteen tables, each with an ID, a requirement, a motivation and a priority of
either Pflicht or Empfehlung.

Its English edition, *Conventions for modelling AutomationML libraries* V1.0.0
of November 2023, is older and narrower: it has none of the extension families
(A_NKE_*, A_ENKD_*, A_EKM_*), none of the version-reference rules (A_RV_*,
A_VR_*, AV_V_08, AV_V_09) and not A_AE_ME_07, the globally unique ID. Where the
two differ in wording, V1.4.6 wins. A first version of this catalogue was built
from the English edition in the belief that the German file broke off after its
section 1.4; it does not, and the resulting catalogue was wrong about its own
coverage.

V1.4.6 numbers both its structuring rules (section 1.4) and its saving rules
(section 2.3) A_S_01 and upwards. The saving rules therefore keep the
single-digit spelling A_S_1 to A_S_4 the English edition gives them, and say so
in their entries. Nothing else is renumbered.

Neither PDF is committed. The catalogue cites title, version and date.

## Goals

- Every rule in both documents appears in the catalogue, whether or not the
  server can check it.
- A finding names its rule ID, its priority, where it is, what is wrong and
  what the expected form is.
- The server says how many rules it checked and how many it cannot, so a clean
  result is not mistaken for a clean document.
- A rule fires only where it applies: library rules only for documents that
  contain class libraries, file-name rules only against the file on disk.

## Non-goals

- Repairing a finding. The model repairs it with `edit_aml_document`; this
  stage only states it.
- Checking the rules that need something the document does not contain: a
  signature, the previous version of a library, the association's publication
  state, or the intent of a working group.
- Deciding whether a library is an official AutomationML standard library.
  Several rules apply differently to those, and nothing in a file says which
  it is.

## Anti-goals

Three things would make this stage a failure even if every rule were
implemented:

- **Blocking a write or an edit on a guideline finding.** These are
  conventions, roughly a third of them are explicitly recommendations, and most
  documents are not libraries at all. A gate here would make the server refuse
  perfectly legal CAEX and would be the first thing anyone turns off.
- **Reporting what cannot be decided.** A name like `Rollconveyor` violates
  PascalCasing and is mechanically indistinguishable from the correct
  single-word name `Roboter`. Where only part of a rule is decidable, the
  finding says what was checked and the rule's entry says what was not. A
  checker that guesses teaches people to ignore it.
- **Burying the mandatory findings under the recommendations.** A document
  with four mandatory violations and sixty camelCase notes has one problem, not
  sixty-four.

## Decisions

These are mine, not the user's. Each one could be reversed without touching
the rest.

1. **A separate tool, `check_guidelines`, read-only.** Not an extension of
   `check_references`: that tool answers whether the document holds together,
   which is the standard's own question, and someone asking it should not be
   handed forty style notes. Different authority, different vocabulary,
   different moment.
2. **Guidelines never block.** No write, no edit, no preview is refused
   because of a guideline. The gates stay the schema and the reference check.
3. **`write_aml_document` and `edit_aml_document` add one line** to their text
   answer when the document they produced contains class libraries and has
   mandatory findings: how many, and the name of the tool that lists them. One
   line, no list, and nothing in the structured half. The rules only bite if
   the model learns of them at the moment it wrote the thing.
4. **The catalogue is data in one file**, rule text beside the check, so the
   next version of the guideline is a diff in one place.
5. **Every rule entry carries why it is not checked**, when it is not, and a
   rule the file could answer is counted apart from one nothing could answer.
   The catalogue is the complete list of 66 entries; the checker implements 26
   of them and names two more as decidable but unchecked. A gap that is written
   down can be closed; a gap that is silent is a lie about coverage.
6. **Casing is checked to the edge of what is decidable and no further:**
   a separator (`_`, `-`, space) where the convention allows none, a first
   letter in the wrong case, an empty component. Word boundaries inside a
   name are not guessed. The document's own exceptions, SI unit symbols and
   proper names such as IOSB or ABB, are why this line sits where it does.
7. **A document with no class library is not a library document.** It is
   checked against the rules that apply to any document (the external-library
   rules A_S_1 to A_S_3) and reported as not a library, rather than being
   flooded with findings about libraries it does not have.
8. **Findings are ordered mandatory first, then by rule ID**, and the text
   answer prints the mandatory ones in full and summarises the recommendations
   per rule. The structured half carries everything.
9. **The tool reports per rule, not per occurrence, in the text**: one line per
   rule with the count and the first few places. A library with ninety
   untyped attributes is one finding with ninety places.

## What the checker covers

26 of the 66 rules are decided from the document and its file name:

| Area | Rules |
|------|-------|
| Self-identification | A_NM_01 |
| Library names | A_NKL_01, A_NKL_04, A_NKL_05 |
| File names | A_NKD_01, A_NKD_02, A_NKD_03 |
| Class names | A_NKK_01, A_NKK_02 |
| Attribute names and units | A_NKA_01, A_NKA_02, A_NKA_03, A_NKA_04 |
| Versioning | A_V_01, A_V_02, A_V_03 |
| Structuring | A_S_02 |
| Modelling | A_AE_ME_01 to A_AE_ME_05, A_AE_ME_07 |
| Saving and external libraries | A_S_1, A_S_2, A_S_3 |

The other 40 need a signature, a second version of the document, the
association's publication state, or a judgement about intent. They are in the
catalogue with that reason, and the two among them the file would answer
(A_RV_02 and A_VR_01) are counted apart from the rest.

Several of the 26 are decided only in part, and each of those says in its
finding what was not looked at: casing is judged by the first letter and the
separators, A_AE_ME_04 reports a unit on a string attribute but not a missing
unit on a numeric one (V1.4.6 asks for that one only "soweit verfügbar"), and
A_S_1 reports only a reference that climbs out of the document folder, because
the rule's own figure keeps the author's libraries in a folder beside
`_AMLExternalLibraries` and nothing in a file says which of the two a library
is.

## What this owes the editor front

Nothing yet. The panel is unchanged: the tool is read-only and needs no fence
beyond the one reading already has. If a later stage wants a button, it calls
the same tool.
