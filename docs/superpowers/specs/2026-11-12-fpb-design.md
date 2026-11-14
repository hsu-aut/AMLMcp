# VDI 3682 process descriptions in the AutomationML MCP server

Stage 4, in three parts that each end in something usable. Stages 1 to 3 taught
the server to create, change and judge a CAEX document, and all three speak
CAEX. This stage teaches it one domain language on top: the formalised process
description of VDI 3682, as the AutomationML community models it with the FPD
library.

> This document is the second version. The first was checked by a builder who
> had not seen the conversation, against the two VDI PDFs, the FPD library and
> FPB.js, and several of its claims did not survive that. What changed, and
> why, is in "What the first version got wrong" at the end. Read that section
> before trusting any statement here that sounds obvious.

## Why

A model asked today to build a process description has to invent CAEX: an
InternalElement here, a RefBaseSystemUnitPath there, two ExternalInterfaces and
an InternalLink to join them. Every one of those is a chance to be wrong, and
the result looks like AutomationML whether or not it is a process description.
That is where a generative tool hallucinates: not in the words, in the
structure.

The structure is small and fixed. The FPD library has nine roles, nine system
unit classes, eight interfaces and two attribute types, and VDI 3682 says how
they may be joined. If the server owns that, the model stops inventing
structure and starts saying what the process is.

The second reason is reuse. A library of sub-processes somebody has already
checked turns "the assistant generated a plan" into "the assistant assembled a
plan from parts that were approved".

## The vocabulary this builds on

From `VDI_FPD_DomainLibrary_v0.7.aml` (in the `fpb-aml-mapper` repository under
`public/`), read, not assumed:

| Library | Classes |
|---|---|
| `VDI_FPD_RoleClassLib` | FPD_Object, FPD_Process, FPD_ProcessOperator, FPD_State, FPD_Product, FPD_Energy, FPD_Information, FPD_TechnicalResource, FPD_SystemLimit |
| `VDI_FPD_SystemUnitClassLib` | the same nine names |
| `VDI_FPD_InterfaceClassLib` | FPD_Port, FPD_FlowIn, FPD_FlowOut, FPD_ParallelFlowIn, FPD_ParallelFlowOut, FPD_AlternativeFlowIn, FPD_AlternativeFlowOut, FPD_Usage |
| `VDI_FPD_AttributeTypeLib` | FPD_Identification, FPD_Characteristic |

Four facts about that library decide more of this design than anything in the
standard does:

- **`FPD_Object` is not the root of everything.** `FPD_Process` derives from
  `AutomationMLBaseRole/Structure` and carries neither identification nor
  geometry. `FPD_SystemLimit` derives from nothing and carries identification
  and geometry but no characteristics.
- **Decomposition runs over three reference attributes, on instances:**
  `FPD_ProcessOperator.refProcess` points at the child process,
  `FPD_Process.refObj` points back at the operator, and
  `FPD_State.refObj` points from a boundary state at the original state. Not
  over classes.
- **The geometry is in the library, not in the standard.** `FPD_Object` carries
  `ViewInformation` with `position/x`, `position/y`, `width`, `height`, and
  `FPD_Port` carries `PortCoordinate`. VDI 3682 Blatt 2 has no geometry at all.
- **There is no attribute for a branch group**, and no waypoint attribute. The
  mapper writes waypoints as `Waypoint_0`, `Waypoint_1` on the interface, not
  on the flow, and an InternalLink cannot carry attributes anyway.

## Goals

- A model describes a process in the words of VDI 3682 and the server renders
  the CAEX: elements with classes, roles, identification, characteristics,
  geometry, interfaces in the right direction, links and the system limit.
- The server checks a document against VDI 3682 using **the rule catalogue that
  already exists**, with its IDs, so that two of this project's tools never
  report the same fault under two numbers.
- A process, or the inner process of one operator, can be stored as a reusable
  part and copied into a new description, with an explicit mapping of its
  boundary states.
- A written file opens in FPB.js and shows the plan that was described. That is
  the acceptance condition, not a hope attached to the end.

## Non-goals

- Restructuring an existing plan. Renaming and changing attributes is what
  `edit_aml_document` does; moving an operator between layers is not here.
- Merging two finished plans. Storing a part and copying it covers what
  matters; free merging needs an identity decision no machine may make.
- VDI 3682 Blatt 3, which is a draft.
- Older FPD library generations. Only `VDI_FPD_*` v0.7 and later are
  understood; a document using the earlier `FPD_SystemUnitClassLib` without the
  `VDI_` prefix is reported as not a process description this server knows.
- A layout engine. One layered arrangement, good enough to read.
- A pack loader. See "What this owes a second standard".

## Anti-goals

- **FPD names in the engine.** The moment `"FPD_ProcessOperator"` is a literal
  in the rendering code, the next standard needs a second engine and a new
  library version needs a new server release.
- **A plan that renders but is not conform, or is conform but does not render.**
- **A tool that guesses a mapping.** An unmapped boundary state is a refusal
  that names it.
- **A fourth numbering for the same rules.** The catalogue in FPB.js is the
  authority for rule IDs.

## The three parts

Each is finished and useful on its own, and each can be stopped after.

### Part A: writing a process

The vocabulary reader, the description language, the renderer, the layout, the
tool `write_fpb_process`, and the oracle for the cases that have no
decomposition. After A, a model can describe a process and the user sees it in
FPB.js. This is about half the work.

### Part B: checking a process

`check_fpb` with the catalogue ported from FPB.js. Needs A, because four of the
rules are decided on the geometry that A writes.

### Part C: decomposition and reuse

`refProcess` and `refObj`, the copy machinery, `save_fpb_part`, and the layer
rules. Needs A and B.

## Decisions

Mine, not the user's. Each could be reversed without touching the rest.

1. **Three tools:** `write_fpb_process` (A), `check_fpb` (B), `save_fpb_part`
   (C). Using a part is not a tool of its own: an operator in a description may
   name a part and its state mapping, so composing is just describing.
2. **Flows are implicit.** A description names, per operator, its input states,
   its output states and the resources it uses. A flow exists because a state
   is named there. A flow from a state to a state is therefore unsayable rather
   than caught, and so is one from operator to operator.
3. **A branch group lives in the description, not in the document.** The
   library has no attribute for it; what survives into CAEX is the interface
   class (`FPD_AlternativeFlowOut` and so on). `check_fpb` therefore checks what
   the document can answer, which is rule C9, "parallel or alternative flows not
   mixed with a normal flow", and not a cardinality of a group it cannot see.
4. **The geometry is written, and it is not a rule of the standard.** Every
   object gets `ViewInformation`, every flow interface a `PortCoordinate`,
   because FPB.js draws from them and ignores inherited values. It is an
   expectation of the library, so a missing geometry is reported by the library
   side of the house, never by `check_fpb`.
5. **Layered arrangement:** input states left of their operator, output states
   right, resources below, the system limit as the box around the states and
   operators but not around the resources, which belong outside it.
6. **The vocabulary comes from the library file at runtime.** The server reads
   the FPD library the document references, or the one an option names, and
   derives which class is a process operator and which interface is a flow in.
7. **The FPD library is referenced, not embedded**, and so are the three
   documents it needs itself (the AutomationML base libraries,
   `AutomationML_ObjectReferences` and `OMG_DD`), because the library's own
   `RefAttributeType` paths are alias qualified.
8. **Every attribute is written on the instance.** Identification with its five
   fields, characteristics, geometry. FPB.js reads own attributes only and does
   not resolve inheritance from an external class.
9. **Decomposition follows the library:** the child process is a sibling
   `InternalElement` under the same InstanceHierarchy, the operator points at it
   with `refProcess`, the child points back with `refObj`, and a boundary state
   is a second element with its own ID whose `refObj` names the original. The
   importer of FPB.js collects processes flat under the hierarchy and skips
   nested ones, so nesting them would make them invisible.
10. **A stored part is a document, not a class.** It is copied into the target
    plan, with fresh IDs derived from the path as everywhere here. A class
    reference would be skipped by the importer, which only knows the seven FPD
    classes, so the plan would render without the operator in it.
11. **One write target per call**, as everywhere in this server.
    `save_fpb_part` writes the part file and only reads the source document.
12. **Rule IDs come from `FPB.JS/app/fpb/validation/ModelChecker.js`.** That
    catalogue was derived from the standard and unified across three
    repositories; a rule this server adds beyond it gets an ID outside that
    range and says so.
13. **No dependency on `FpbMapper.Conversion`.** Its input is the FPB.js tool
    format, whose next version waits on a committee decision.

## The description a model fills

```
FpbProcessSpec
  Name, Description
  SystemLimit              name of the boundary; default: the process name
  Library                  path or alias of the FPD library
  States[]                 Name, Kind (Product | Energy | Information),
                           Description, Identification?, Characteristics[]
  Resources[]              Name, Description, Identification?
  Operators[]              Name, Description, Identification?,
                           Inputs[]   StateName, Flow (normal | alternative | parallel)
                           Outputs[]  StateName, Flow
                           Uses[]     ResourceName
                           Part       path of a stored part, optional, Part C
                           Map        inner state -> outer state, with Part
```

A state named as an input but produced by no operator is a boundary state
coming in; one produced but consumed by nobody is a boundary state going out.
The server decides that; the description does not say it twice.

**Identification.** Blatt 2 Bild 4 makes unique identifier, long name, short
name, version number and revision number mandatory, each exactly once. The
server fills all five: the identifier from the path, long and short name from
the given name, version 1 and revision 0, unless the caller supplies them. The
standard also asks for a repeatable "reference to", which `FPD_Identification`
of v0.7 does not have; that gap is recorded in the catalogue rather than
invented around.

## The rules of `check_fpb`

The catalogue is ported from `ModelChecker.js`, which carries 24 rules with the
IDs A2, A3, A4, B1, B2, B3, B6, C1 to C5, C9, D1, D7, D8, E5, F5, F8, F9, G1,
G3, G4, G6 and their severities. The port keeps the IDs and the severity, and
adds per rule, in the shape `GuidelineRules` already uses:

- `NotCheckable` with a reason, for what no file can answer,
- `Decidable` for what a file could answer and this server does not check yet,
- `Limits` for what is checked only in part.

Three notes the port has to carry:

- **The geometry rules** B1, B2, B3 and B6 are decided on coordinates. For a
  document this server wrote that is close to circular, since it placed the
  elements itself; their worth is in documents it reads.
- **A3, A4 and G1** are milder here than the cardinalities of Blatt 2 Bild 2,
  deliberately, because a model under construction does not reach them yet.
  That decision was made in the FPB.js catalogue and is inherited, not retaken.
- **The division of labour:** `check_references` answers whether the document
  holds together, `check_guidelines` whether it is a decent library, `check_fpb`
  whether it is a valid process description. A duplicate ID stays with
  `check_references`; `check_fpb` does not report it again.

Rules of the standard the catalogue does not cover, found during the check and
to be added with new IDs outside the A to G range: that only process operators
may be decomposed (Blatt 1, section 2), as X1, and the structure of a
characteristic from Blatt 2 Bilder 5 to 7, of which only the setpoint and its
limits are checked today (E5), as X2. The identification letters P, E, I, O, T
and S at the start of a short name (Blatt 1, page 9) are not added: the file
already says what an object is, by its class, and a letter in the name would say
it twice.

## Reuse, in detail (Part C)

**Storing.** `save_fpb_part` takes a document, the process or the operator
whose inner process is to be stored, and a target file. It writes that process
as a document of its own, with its boundary states marked, its identification
and its geometry. It is an FPB document, readable by everything that reads FPB
documents, and `check_fpb` applies to it.

**Using.** An operator with a `Part` is rendered as an ordinary
`FPD_ProcessOperator`, and the part's content is copied in as the child process
below the hierarchy, wired with `refProcess` and `refObj`. The inner boundary
states get `refObj` to the outer states named in `Map`. A boundary state the
map does not mention is a refusal that names it; a map entry pointing at a
state the plan does not have is a refusal too.

## The oracle, which is the acceptance condition

A document this server writes must come back unchanged in meaning through the
AML import of FPB.js: the same operators, the same states with the same kinds,
the same flows, the same resources, the same decomposition.

What this costs, named rather than discovered later:

- **An export from FPB.js.** `fpbjs@2.1.1` exports only `AmlModule` under
  `./aml`; `convertCaexToFpbJson` is not public. Either FPB.js gets an export
  in a new version, or this repository takes a source dependency across repo
  boundaries. The export is the cleaner of the two.
- **A Node step in this repository**, which has none today; the nearest
  precedent is the Python protocol test as its own CI step.
- **A canonical expectation per case.** The importer is lenient: it skips
  elements whose class it does not know and only warns about missing links, so
  a document missing half of itself still imports. The comparison needs an
  expected model per case, with IDs and timestamps masked, as the existing
  oracle in FPB.js already does.
- **Content, not text.** This server derives IDs with SHA-256 and UUID v8 from
  paths; FPB.js and the C# mapper use SHA-5 over fixed prefixes. The files will
  never be byte equal, so the oracle compares models.

The cases: one operator with one input and one output; a chain of operators; an
alternative branch; a parallel branch; a technical resource; boundary states in
and out; a decomposed operator (C); a plan assembled from a stored part (C).

## What this costs in the existing code

- **`InterfaceSpec` has to grow.** It carries a name and a class today, and a
  flow interface needs `PortCoordinate` and possibly waypoints. That is a
  change in stage 1 code, small but real.
- **Copying with fresh IDs does not exist.** Neither the writer nor the 14 edit
  operations can do it. Part C brings it.
- **New tools must be named in `ServerInstructions.cs`**, or a client that
  loads tools on demand will not find them.
- **`get_element` hides attributes whose name starts with `Waypoint`** unless
  `includeLayout` is set. Whoever writes them should know they are invisible by
  default in this server's own reader.

## What this owes a second standard

Nothing yet, deliberately. FPB is built in the shape a pack would have, the
vocabulary in a file and the rules in a catalogue, but no pack loader is
written. A pack format derived from one example fits the second badly.

What is already generic, and must stay so: no FPD literal in the engine, the
rule catalogue as data with the three kinds of gap, the vocabulary read at
runtime, the tools named after their domain rather than the mechanism.

What a second standard would have to prove before the format is extracted:
that typed nodes, typed edges, containment and a rule catalogue are enough.
Petri nets are the obvious candidate, since `AMLPetriNet` exists and has that
shape. Until then, a plugin cannot add tools anyway: the plugin starts the
server and sets the fences, and everything a model can call lives in the
server. "Add-on" therefore means "a pack this server loads", never "something
beside it".

## What is left to the builder

- The naming scheme of rendered elements, within the rule that IDs come from
  paths.
- The layout constants, and whether the system limit gets its own geometry.
- Whether the geometry of a copied part is taken over or laid out afresh.
- Whether `check_fpb` reads the geometry as the truth about membership of the
  system limit, or treats it as a weaker signal.

## What the first version got wrong

Recorded because the same mistakes are easy to make again.

- **It invented eleven rules** while a catalogue of 24, derived from the
  standard and unified across three repositories, already existed in FPB.js.
- **It put every element inside the system limit.** Technical resources lie
  outside it: Blatt 1 Bild 4, the library's own description of
  `FPD_TechnicalResource`, and rule B3.
- **It modelled a stored part as a SystemUnitClass** with the boundary states
  as interfaces. The library expresses decomposition on instances through
  `refProcess` and `refObj`, an interface class cannot carry the kind of a
  state, and the importer of FPB.js skips any element whose class is not one of
  the seven it knows, so such an operator would not appear at all.
- **It claimed the identity of a boundary state across a layer is the same
  ID.** It is two elements with different IDs and a `refObj` between them;
  the same ID twice would not pass the CAEX schema.
- **It called the geometry part of the published data model and then made a
  rule of it.** VDI 3682 Blatt 2 has no geometry. The geometry is the AML
  library's, which is why it is written and why it is not a rule of the
  standard.
- **It said waypoints hang on flows.** They hang on the interface, and v0.7 has
  no attribute for them at all.
- **It called the oracle a test that simply runs in Node.** It crosses a
  package boundary, a repository boundary and a tool chain.
