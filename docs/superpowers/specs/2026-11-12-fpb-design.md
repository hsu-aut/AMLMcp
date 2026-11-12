# VDI 3682 process descriptions in the AutomationML MCP server

Stage 4. Stages 1 to 3 taught the server to create, change and judge a CAEX
document. All three speak CAEX. This stage teaches it one domain language on
top: the formalised process description of VDI 3682, as the AutomationML
community models it with the FPD library.

## Why

A model asked today to build a process description has to invent CAEX: an
InternalElement here, a RefBaseSystemUnitPath there, two ExternalInterfaces and
an InternalLink to join them. Every one of those is a chance to be wrong, and
the result looks like AutomationML whether or not it is a process description.
That is where a generative tool hallucinates: not in the words, in the
structure.

The structure, though, is small and fixed. The FPD library has nine roles, nine
system unit classes, eight interfaces and two attribute types, and VDI 3682
says exactly how they may be joined. If the server owns that, the model stops
inventing structure and starts saying what the process is.

The second reason is reuse. A library of sub-processes somebody has already
checked turns "the assistant generated a plan" into "the assistant assembled a
plan from parts that were approved". That is a different claim, and a defensible
one.

## The vocabulary this builds on

From `VDI_FPD_DomainLibrary_v0.7.aml` (in the `fpb-aml-mapper` repository under
`public/`), read, not assumed:

| Library | Classes |
|---|---|
| `VDI_FPD_RoleClassLib` | FPD_Object, FPD_Process, FPD_ProcessOperator, FPD_State, FPD_Product, FPD_Energy, FPD_Information, FPD_TechnicalResource, FPD_SystemLimit |
| `VDI_FPD_SystemUnitClassLib` | the same nine names |
| `VDI_FPD_InterfaceClassLib` | FPD_Port, FPD_FlowIn, FPD_FlowOut, FPD_ParallelFlowIn, FPD_ParallelFlowOut, FPD_AlternativeFlowIn, FPD_AlternativeFlowOut, FPD_Usage |
| `VDI_FPD_AttributeTypeLib` | FPD_Identification, FPD_Characteristic |

`FPD_Object`, which the others derive from, carries `Identification`
(uniqueIdent, longName, shortName, versionNumber, revisionNumber),
`Characteristics` and `ViewInformation` with `position/x`, `position/y`,
`width` and `height`. Ports carry `PortCoordinate`, flows carry waypoints.

Two consequences follow from that table and they shape everything below. The
vocabulary is data, so it belongs in a file the server reads and not in its
code. And the geometry is part of the published data model, so a document
without it is incomplete, not merely plain.

## Goals

- A model describes a process in the words of VDI 3682 and the server renders
  the CAEX: elements with their classes and roles, interfaces in the right
  direction, links, the system limit, the identification and the geometry.
- The server checks an existing document against VDI 3682 and names the rule
  behind every finding, as `check_guidelines` does for the library conventions.
- A process, or the inner process of one operator, can be put into a library as
  a reusable part, and a new description can use that part by naming it and
  saying which of its boundary states are which of the surrounding states.
- A written file opens in FPB.js and shows the plan that was described. This is
  the acceptance condition of the whole stage, not a hope attached to it.

## Non-goals

- Restructuring an existing plan. Renaming and changing attributes is what
  `edit_aml_document` already does; moving an operator from one layer to
  another is not in this stage.
- Merging two finished plans into one. Saving a part and using it covers the
  cases that matter; free merging needs an identity decision no machine may
  make, and it waits until the pair above is in use.
- VDI 3682 Blatt 3, which is a draft.
- A layout engine. One layered arrangement, good enough to read.
- A general domain-pack mechanism. See "What this owes a second standard".

## Anti-goals

Three things would make this stage a failure even with every tool in place:

- **FPD names in the engine.** The moment `"FPD_ProcessOperator"` is a string
  literal in the rendering code, the next standard needs a second engine, and a
  new version of the library needs a new release of the server. The vocabulary
  is read from the library file.
- **A plan that renders but is not conform, or is conform but does not
  render.** Either one makes the tool untrustworthy for its only two audiences,
  the person reading the diagram and the person checking the standard.
- **A tool that guesses a mapping.** When a part is used and two of its
  boundary states are not assigned, the call is refused, naming them. A silent
  guess produces a plan that is wrong in a way nobody sees.

## Decisions

These are mine. Each could be reversed without touching the rest.

1. **Three tools, not four.** `write_fpb_process`, `check_fpb`,
   `save_fpb_part`. Using a part is not a tool of its own: a process operator in
   a description may name a part and its state mapping, so composing is just
   describing. Thirteen tools exist today; a standard that costs three is still
   affordable, one that costs six is not.
2. **Flows are implicit.** A description names, per operator, its input states,
   its output states and the resources it uses. A flow exists because a state is
   named there. Nothing in the description can express a flow from a state to a
   state, so the commonest structural error becomes unsayable rather than
   caught. Alternative and parallel flows are a property of an input or output
   entry (a kind and a group name), not a separate concept.
3. **The geometry is written.** `ViewInformation` is filled for every object,
   because the published library defines it and FPB.js draws from it. A simple
   layered arrangement: input states left of their operator, output states
   right, resources below, the system limit as the box around everything. Port
   coordinates follow from the element box. Waypoints are left out in the first
   pass; the renderer may route.
4. **The vocabulary comes from the library file at runtime.** The server reads
   the FPD library the document references, or the one an option names, and
   derives from it which class is a process operator, which interface is a flow
   in, and so on. A document that references no FPD library is refused by
   `write_fpb_process` and reported as "not a process description" by
   `check_fpb`.
5. **The library is referenced, not embedded.** A written plan carries an
   ExternalReference to the FPD library, which is what the library conventions
   ask for and what keeps one copy of the vocabulary in the world.
6. **A saved part is a SystemUnitClass** derived from `FPD_ProcessOperator`, in
   a library the caller names. Its boundary states become ExternalInterfaces on
   the class; its internals stay as children. That is AutomationML's own reuse
   mechanism and it needs no invention.
7. **Using a part copies its internals with fresh IDs.** CAEX does not expand a
   class reference on its own and tools differ in what they show, so a usable
   document carries the structure. IDs are derived from the path, as every other
   ID in this server is, so two runs of the same description produce the same
   file.
8. **The rule catalogue is derived from the standard, not from memory.** The
   builder writes it with `VDI 3682-1-2015.pdf` and `VDI 3682-2-2015.pdf` open
   (they are in `FPB.JS_Docs/Standards/Richtlinien-Arbeit/`), one entry per
   rule, each with a number, a priority and what the server cannot decide.
   Where this design and the standard disagree, the standard wins and the
   deviation is written down with its reason.
9. **Structural impossibilities are refused, incompleteness is reported.** A
   description that cannot be a process description does not get written. A
   plan that is merely unfinished, an operator with no output yet, is written
   and reported, so that a model can build in several steps.
10. **No dependency on the existing mapper.** `FpbMapper.Conversion` can map
    already, but its input is the FPB.js tool format, which carries the editor's
    own concerns and whose next version waits on a committee decision. This
    server writes from its own description language and proves the result
    against FPB.js through the oracle below.

## The description a model fills

One record, nested, in the shape the write and edit tools already use:

```
FpbProcessSpec
  Name                     the process
  Description
  SystemLimit              name of the boundary; default: the process name
  Library                  path or alias of the FPD library
  States[]                 Name, Kind (Product | Energy | Information),
                           Description, Characteristics[]
  Resources[]              Name, Description
  Operators[]              Name, Description,
                           Inputs[]   StateName, Flow (normal | alternative | parallel), Group
                           Outputs[]  StateName, Flow, Group
                           Uses[]     ResourceName
                           Part       class path of a saved part, optional
                           Map        inner state name -> outer state name, with Part
```

A state named in an operator's inputs but produced by no operator is a boundary
state coming in; one produced but consumed by nobody is a boundary state going
out. The server decides that; the description does not say it twice.

## The rules `check_fpb` applies

A first list, to be checked against the two VDI PDFs and extended there. Each
gets an ID, a priority and, where it is only half decidable, a note saying what
was not looked at.

| What | Priority |
|---|---|
| Every process operator has at least one input state and at least one output state | mandatory |
| A state is joined only to process operators, never to another state | mandatory |
| A technical resource is joined only through Usage, and only to process operators | mandatory |
| Every element lies inside exactly one system limit | mandatory |
| A flow that crosses the system limit runs through a boundary state | mandatory |
| A state is exactly one of product, energy, information | mandatory |
| Alternative or parallel flows of one operator form a group of at least two | mandatory |
| Every object carries an identification with a unique identifier | mandatory |
| The inner boundary states of a decomposed operator match its outer states | mandatory |
| Names are unique within the plan | recommendation |
| Every object carries a geometry | recommendation |

## Reuse, in detail

**Saving.** `save_fpb_part` takes a document, the process or the operator whose
inner process is to be saved, a target library file and a name. It writes a
SystemUnitClass derived from `FPD_ProcessOperator`, with the part's boundary
states as `FPD_FlowIn` and `FPD_FlowOut` interfaces carrying the state's name,
kind and identification, and the part's internals below it. The target library
follows the library conventions, so `check_guidelines` has something to say
about it and `setDescription` and `setVersion` can fix what it says.

**Using.** An operator with a `Part` is rendered as an element whose class is
that part, whose internals are copied with fresh IDs, and whose inner boundary
states are joined to the outer states named in `Map`. A boundary state the map
does not mention is a refusal that names it. A map entry pointing at a state
the plan does not have is a refusal too.

**Layers.** The inner process stays a process of its own, as VDI 3682 and
FPB.js understand decomposition, and the state identity across the layer is the
one FPB.js already relies on: the same ID on both sides.

## The oracle, which is the acceptance condition

A document this server writes must come back unchanged in meaning through
FPB.js's AML import: the same operators, the same states with the same kinds,
the same flows, the same resources, the same decomposition. The import runs in
Node, so the comparison runs as a test and not as a look at a screenshot.

The stage is finished when that test passes over a set of descriptions that
covers: one operator with one input and one output; several operators in a
chain; alternative and parallel flows; a technical resource; a boundary state in
and out; a decomposed operator; and a plan assembled from a saved part.

Until it passes, the stage is not done, however green everything else is.

## Constraints

- .NET 10, the existing read and write fences, no new package dependency.
- The FPD library file must be readable, which means it lies under `--root` or
  is named by an option. Writing stays behind `--write`.
- Everything a tool answers has both halves, text and structured, as every
  other tool here does.
- German for the conversation with the user, English for code, comments and
  documents.

## What this owes a second standard

Nothing yet, and that is deliberate. FPB is built in the shape a pack would
have, the vocabulary in a file and the rules in a catalogue, but no pack loader
is written. A pack format derived from one example fits the second example
badly. Petri nets are the obvious second case, since they already exist here and
have the same shape of typed nodes, typed edges and containment. When they go
through the same layer, the format is proven rather than guessed, and that is
the moment to extract it.

## What is left to the builder

- The naming and ID scheme for the rendered elements, within the rule that IDs
  come from paths.
- The layout constants, and whether the system limit gets its own geometry.
- Whether the geometry of a used part is taken over or laid out afresh.
- How an identification's unique identifier is generated, and whether a caller
  may supply one.
