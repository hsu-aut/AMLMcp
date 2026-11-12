# Editing: an assistant changes an existing AutomationML document

Design document, 2026-11-12. Stage 2 of write access for AMLMcp.

## Intent

The server finds problems and cannot fix them. It will tell you that a link points nowhere, that a
class path leads nowhere, that a mirror has lost its master, and then it stops. Someone else has to
open the editor and repair it by hand, which is the part of the work a tool should do.

Stage 1 closed the other half: an assistant can create a whole document, and what it creates
resolves and satisfies the schema. What it cannot do is touch a document that already exists, which
is what almost every real model is. Models fall out of generators (the FPB mapper, the OPC UA
import, the Petri net plugin), out of other people's tools, out of earlier versions of themselves,
and they all need changes afterwards.

The point is the same as in stage 1 and it decides the same things: reach. The engine is in the
server, not in the editor, so it works in every client that speaks the protocol, on Windows, Linux
and macOS.

## Goals

- One call applies a batch of changes to an existing `.aml` file: all of them or none.
- Everything the batch did not touch is unchanged, byte for byte.
- Before anything is written, the human can see what would change, described in the words the read
  tools already use (elements, classes, links, mirrors, references), not as XML.
- The gates of stage 1 hold: the result is validated against the CAEX 3.0 schema and run through the
  ordinary reference check, and nothing lands that either would refuse.
- What `check_references` reports can be repaired through this call. Finding a problem and fixing it
  become one conversation.
- Writing stays off until `--write` switches it on. Editing is writing.

## Non-goals

- **Merging two documents.** It shares the diff with the preview and nothing else: it needs a common
  ancestor, a conflict notion and a policy for who wins. Its own design, after this one.
- **Editing through the AutomationML Editor,** with a proposal and a confirmation in the panel. That
  is a front end for this engine, not a second engine, and it comes later. This design must leave
  the door open for it (see "What this owes the editor front").
- **AMLX containers as the target.** A single `.aml` file, as in stage 1.
- **Geometry, kinematics, COLLADA** content, and `SourceObjectInformation`, revisions and change
  history as things to write.
- **A document the editor has open** through `--follow`. It is refused, which stage 1 already does.

## Anti-goals

Things that would make this a failure even if it technically worked:

- A document that comes back silently reformatted, reordered or thinned out. A comment dropped, a
  processing instruction lost, the `xsi:schemaLocation` the desktop editor writes gone. Worse than
  no feature, because the loss is invisible and the file is someone's engineering data.
- A batch applied halfway.
- An operation set invented at a desk rather than derived from what documents actually need.
- A fine-grained API where a change takes thirty calls, which stage 1 already rejected for writing.
- A change that passes our gates and would be refused by the editor or the schema the next day.

## Constraints

- The read model (`AmlModel`) is a graph view over XLinq; `CaexWriter` renders from a `DocumentSpec`.
  There is no path from a loaded document back to a spec, and building one would drop everything the
  spec does not name. Editing is therefore surgical on the loaded tree, never a re-render.
- A path can be ambiguous. The read side refuses to answer about a repeated path and names the
  elements behind it; editing inherits that rule rather than inventing one.
- The write fence `--write` governs editing. A readable directory is not a writable one.
- XML is parsed with DTD processing disabled; a document with a DOCTYPE is refused. That stays.
- 312 server tests and 32 plugin tests pass. New behaviour arrives with tests that would fail
  without it.
- Until further notice there are no tests in the real AutomationML Editor (the user, 2026-11-12), so
  everything here has to be verifiable headless.

## Decisions

The user declined the questions for this stage ("mach einfach weiter", 2026-11-12), so every
decision below is mine. They are listed so they can be overturned, not because they were agreed.

1. **A new tool, `edit_aml_document`.** Not a mode of `write_aml_document`: the arguments, the
   refusals and the answer are different, and a tool that both creates and changes invites a model
   to overwrite a document it meant to edit.
2. **One call, a batch, all or nothing.** The call takes the path and a list of operations. They are
   applied to the tree in memory in the order given. The first one that cannot be applied ends the
   call with the reason and nothing is written. Same argument as stage 1: a change spread over
   thirty calls is slow, breaks in the middle, and leaves something half-built.
3. **The byte-identical admission ticket.** Before any operation, the document is loaded with its
   whitespace preserved, serialised again and compared with the bytes on disk. If they differ, the
   call is refused and says so: we will not edit a document we cannot reproduce. If they match, the
   file afterwards differs only where the operations touched it. This is the one decision that makes
   the first anti-goal impossible rather than unlikely, and it is testable: a no-op batch over every
   example document must leave the bytes alone.
4. **The answer is a diff on the model, plus the reference check.** The read side can describe a
   document; the same vocabulary applied to a change reads as "Station3 added under Plant, one link
   Station2.Out to Station3.In, the role of two elements changed". XML diffs are for machines, and
   the human is the one deciding whether to let it happen. A `preview` switch renders the diff and
   the check without touching the disk, exactly as in stage 1.
5. **The operation set is derived, not invented.** It covers, first, everything
   `check_references` can report as a problem, because those are the changes a real document is
   known to need: remove a link whose partner is gone, repoint a class path, drop a mirror without
   its master, resolve a duplicate ID, remove a dangling reference, fix an alias. Second, the
   minimum needed to extend a model: add an element, remove it, rename it, set or clear an
   attribute, add or remove an interface, add or remove a link, set the class, set a role, add a
   class to a library. The builder may trim this list, but not grow it: anything beyond it waits for
   evidence that a document needs it.
6. **Targets are addressed by path or by ID,** with the read side's rule for ambiguity. An operation
   that names a target which does not exist, or names one that matches twice, is refused with the
   candidates.
7. **Mass changes come after single targets, and reuse the search.** "Every element with role X gets
   attribute Y" is the selection of `find_elements` plus one operation, not a new mechanism. It is
   out of the first implementation and must not require reshaping the operations when it arrives.
8. **Extending a model in conversation needs nothing from the server beyond this engine.** What it
   needs is guidance: which libraries to reference, how granular to be, what to name things. That
   belongs in the server's instructions and in an MCP prompt, and it waits for material (the user is
   asking R. Drath for the configuration of his ChatGPT skill, which is exactly that knowledge).
9. **Nothing here may grow a second channel to the editor.** `show_in_editor` and its ack file are
   the proven mechanism; the editor front will be that pattern with a bigger payload.

## What this owes the editor front

The panel version of this feature proposes a change, shows it, and lets the user confirm, so that
the editor's own undo keeps working. For that to be an addition rather than a rewrite:

- **The operations are data, not a function call.** A batch must be serialisable, so the same batch
  can travel to the panel, be shown, and be applied there.
- **The diff is computed from two trees in memory,** not from two files. The panel has a document
  that was never saved.
- **Applying and writing are separate steps.** The engine applies a batch to a tree and says what
  changed; writing the result is the caller's business. The panel will not write at all; it will
  hand the tree to the editor.

## What is left to the builder

- The exact operation names and their payloads, as one JSON array a language model can write from
  the tool description alone. Few required fields, names from the CAEX vocabulary.
- How the diff is computed and rendered, and where that code is shared with the read side so the two
  cannot drift apart. There is a precedent: the text and structured halves of every answer come from
  one model, with a test holding them together.
- Whether the byte check compares the whole text or a hash, and what it does about a BOM and the XML
  declaration.
- Which `check_references` findings get an automatic repair and which only get a description.
- The exact wording of the refusals, in the register of the existing ones.
- The tool annotations follow from the behaviour: not read-only, destructive, not idempotent (an
  operation such as "add an element" applied twice is not the same as once), not open-world.
- The tests. One fixture per operation, one per refusal, a no-op round trip over every document in
  `examples/`, and a regression test for every defect found in a real document.

## Open for the user

Nothing. The questions were declined; the decisions above are mine and are marked as such.
