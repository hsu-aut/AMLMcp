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

**Authoritative:** *Conventions for modelling AutomationML libraries*, V1.0.0,
AutomationML e.V., November 2023 (English, complete, 12 pages). 48 rules in
eleven tables, each with an ID, a requirement, a motivation and a priority of
either Mandatory or Recommendation.

**Newer where it is published:** *AutomationML Guideline für
Bibliotheksentwicklung*, V1.4.6, February 2025 (German). Its table of contents
runs to page 21; the public file stops after section 1.4. Sections 1.2 to 1.4
are therefore the newer statement of the naming rules and are taken from it;
everything from versioning onwards is taken from the English V1.0.0.

Where the two number the same ground differently, the catalogue uses the ID as
each document prints it, including the association's own collision between the
structuring rules A_S_01 to A_S_03 and the saving rules A_S_1 to A_S_3. The
catalogue does not invent IDs and does not renumber.

Neither PDF is committed. The catalogue cites title, version and date, and
every rule carries which document it came from.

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
5. **Every rule entry carries why it is not checked**, when it is not. The
   catalogue is the complete list of 49 entries; the checker implements 25 of
   them. A gap that is written down can be closed; a gap that is silent is a
   lie about coverage.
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

25 of the 49 rules are decidable from the document and its file name:

| Area | Rules |
|------|-------|
| Self-identification | A_NM_01 |
| Library names | A_NKL_01, A_NKL_04, A_NKL_05 |
| File names | A_NKD_01, A_NKD_02, A_NKD_03 |
| Class names | A_NKK_01, A_NKK_02 |
| Attribute names and units | A_NKA_01, A_NKA_02, A_NKA_03, A_NKA_04 |
| Versioning | A_V_01, A_V_02, A_V_03 |
| Structuring | A_S_02 |
| Modelling | A_AE_ME_01, A_AE_ME_02, A_AE_ME_03, A_AE_ME_04, A_AE_ME_05 |
| Saving and external libraries | A_S_1, A_S_2, A_S_3 |

The other 24 need a signature, a second version of the document, the
association's publication state, or a judgement about intent. They are in the
catalogue with that reason.

## What this owes the editor front

Nothing yet. The panel is unchanged: the tool is read-only and needs no fence
beyond the one reading already has. If a later stage wants a button, it calls
the same tool.
