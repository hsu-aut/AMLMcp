# Changelog

Versions with a tag were released; 0.1.3 and 0.1.7 existed only in the repository, and what they
changed is part of 0.2.0. Anyone coming from 0.1.2 therefore gets everything listed below at once.

## Unreleased

### A process in the words of VDI 3682

- `write_fpb_process` writes a process from a description of its states, operators and technical
  resources: the server renders the FPD AutomationML with identification, geometry, interfaces and
  links, arranges it in layers, and runs it through the same schema and reference check as every
  other write. It is the fourteenth tool.
- The arrangement runs from top to bottom: operators in layers, boundary states on the upper and
  lower border of the system limit (FPB.js rule B6), technical resources beside the limit. A flow
  that runs back up, or that a straight line would draw through another element, is routed around
  it with bend points (`Waypoint_n` on its out interface). Flows may still cross each other, and
  the channel along the right side holds about five such flows. A usage is always a straight line.
- Which class of the FPD library plays which part is read from a pack file, not written in the code.
- An interface can carry attributes, which a flow port needs for its coordinate.
- `check_fpb` checks the processes of a document against the rules of VDI 3682 that the server can
  decide from the file, and names the rule behind every finding. All 24 rules of the FPB.js model
  checker are checked, E5 (the lower limit of a characteristic's validity limit not above the upper
  one) among them; the two `X` rules are listed in the catalogue but not checked. It refuses nothing:
  `write_fpb_process` adds one line when the process it wrote has an error or a warning.
- Eight descriptions are the acceptance test: a Node test lets the AML import of FPB.js read the
  committed documents and compares the plan it finds with one written by hand. It runs locally.
- A second Node test runs the model checker of FPB.js on 31 documents with one change each, and `check_fpb` must
  report exactly the rules it reports there. A2 is the exception: the AML import of FPB.js cannot show it.

### The server checks the library conventions

- `check_guidelines` reports what a document makes of the AutomationML association's conventions
  for modelling libraries: how libraries, files, classes and attributes are named and cased, what a
  library says about its origin, how it is versioned, whether attributes are derived from attribute
  types, whether units fit their data types, and where external libraries are kept.
- Every finding names the rule it comes from, with its priority and what the rule asks for instead,
  so it can be looked up and argued with.
- The catalogue carries all 66 rules of the guideline. 26 are decided from the file and its name;
  the rest say what is missing instead of being left out, two of them because the server does not
  check them yet rather than because the file is silent. The answer repeats every count, so that a
  clean result is not mistaken for a clean document.
- A rule that is only half decidable says in its finding what was not looked at.
- Nothing here refuses anything. A write or an edit that produced a library with mandatory findings
  says so in one line and names the tool.

### What the server writes passes the check the server runs

- A described library can carry a Description, a Version and the origin of the collection
  (OriginName, OriginVendor, OriginVendorURL, OriginVersion), a class its Version, and an attribute
  the attribute type it derives from together with its data type. Without these the server wrote
  documents its own guideline check then complained about, and nothing here could have fixed them.
- Libraries, classes and attribute types are written with an ID, as every other object already was.
- Two more edit operations, `setDescription` and `setVersion`, put both on a library, a class, an
  attribute type or an element of a document that already exists. What the check reports can now be
  repaired in the same session.

### The server changes a document

- `edit_aml_document` applies a list of operations to an existing CAEX 3.0 document, in order and
  all or none: addElement, removeElement, renameElement, setClass, setRole, addLibraryClass,
  setAttribute, removeAttribute, addInterface, removeInterface, addLink, removeLink. The first one
  that cannot be applied ends the call with its number and the reason, and the file is not touched.
- Everything the operations did not touch stays byte for byte as it was, including comments, line
  endings, a byte order mark and the indentation the document came with. A document the server
  cannot reproduce exactly is refused, naming what it cannot give back, rather than being silently
  reformatted.
- The answer is a diff on the model, not on the XML: elements with their paths, attributes with
  their old and new values, links by the interfaces they join. A preview reports the same diff
  without touching the disk and works without a write directory.
- An edit reads before it writes, so the read fence `--root` applies to it as well, preview
  included.
- The schema and the reference check block what an edit introduces, not what the document already
  had, and they count: a second fault with the same message is one this edit introduced. A document that arrives with faults is the one an edit is asked to repair; what it brought
  along is reported as a note.

## 0.2.0

Not released yet.

### The server writes

- `write_aml_document` creates a CAEX 3.0 document from a structured description: instance
  hierarchies to any depth, class libraries of the document's own, system unit classes, role
  requirements, attributes with units and sub-attributes, external interfaces, InternalLinks within
  and across hierarchies, mirror objects and the refObj family. The description holds no XML and no
  IDs; the server renders the CAEX and derives every ID from the element's path in the document, so
  the same description yields the same document.
- A preview renders, validates and checks a description without touching the disk, and answers in
  the same words `open_aml_document` uses for a document that exists. It works without `--write`.
- Writing is off until it is switched on. `--write <dir>` both switches it on and bounds it, is
  repeatable, and reads from `AML_MCP_WRITE`. A readable directory is not a writable one. The target
  path is resolved before it is checked, so `..` cannot leave the fence, and the server prints the
  writable directories at startup and warns about one it may write but not read.
- Every document is validated against the CAEX 3.0 schema, which travels with the server, and is
  then written beside the target, read back with the ordinary reader and run through the ordinary
  reference check. A document the schema rejects, or the check calls a problem, is not written at
  all. Nothing lands half written: the file is moved onto the target in one step.
- A description that would not resolve is refused with the reason: a class path that leads nowhere, a
  link without a partner, a duplicate name under one parent, two links of one hierarchy with the
  same name, a name with a slash in it, an attribute that carries both a reference and a value, a
  description of nothing but empty hierarchies. An existing file is kept unless the caller asks for
  it to be replaced, and the document an editor has open through `--follow` is never replaced.

### The editor panel

- `show_in_editor` points the editor at an element. It is a handshake: the panel confirms what it
  did, and the tool reports that the editor showed another document, or that none answered, instead
  of claiming success. A request left over from an earlier session is ignored.
- A checkbox next to the readable directory lets the assistant create new documents in that
  directory, by passing it as the write fence as well. It is off until the user ticks it, the panel
  shows the entry it writes, and the document open in the editor is never changed.
- Any MCP client can be registered from the panel, not only Claude Desktop: point it at the
  client's configuration file and the entry goes in under the key that file already uses, with
  everything else in it left alone.
- The panel now hears about the document the editor opens. It took the notification every active
  plugin gets; the one it listened to before reaches only plugins that declare themselves
  reactive, which this one does not, so the readable directory stayed empty, the server was
  registered without a fence, and the file the assistant follows was whatever an earlier session
  had left behind.
- The plugin package carries the matching server, which the release checks before publishing.

### Reading, corrected

- Link partners in brackets, `Ref` attributes written with a capital letter and parallel edges
  between two elements are resolved.
- A bare class name keeps its class, uses are counted apart, and an answer that was cut says so.
- `check_references` reports a declared alias whose library does not carry the class.
- An ambiguous path is refused, naming the elements behind the repeated ID.
- Class library templates no longer count as elements of a hierarchy, and the answer names where
  they sit.
- The element card shows self links, interface and class IDs, and which hierarchies an edge crosses.
- A drive root such as `C:\` is accepted as `--root` instead of fencing out the whole drive.
- A refusal is answered as a refusal instead of logged as a crash, short class kinds are accepted,
  and the log is quiet.
- The class breakdown of the structured overview is capped at six entries, with `distinctClasses`
  next to it, the way the text half was already capped.

## 0.1.2

Security policy.

## 0.1.1

Packaging.

## 0.1.0

First release: the MCP server with nine reading tools over CAEX 3.0, CAEX 2.15 and AMLX documents,
two resources, three prompts, and the AutomationML Editor panel.
