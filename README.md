# AMLMcp

An MCP server for AutomationML. It lets a language model client read and navigate CAEX 3.0, CAEX 2.15
and AMLX documents without loading the XML into its context, and create one.

- Twelve tools over one open document: overview, tree, search, element card, neighbours, path, class
  card, class list, reference check, show it in the editor, write a new document, and change one
- Resolves external libraries, class inheritance, mirror objects and object references
- Every answer names IDs and paths, so a client can check each statement in the model

It knows CAEX, not any particular domain library, so it works the same on a plant structure, a
process description, a behaviour model, or all three in one document. The server is a program of its
own and runs on Windows, Linux and macOS, with no editor installed. For those who work in the
AutomationML Editor there is a panel in `plugin/` that carries the server, registers it with an
assistant and points it at the document in the editor.

## Repository

| Path | Content |
|---|---|
| `src/AmlMcp/` | The server, `aml-mcp` |
| `test/AmlMcp.Tests/` | The test suite |
| `test/smoke.py` | Protocol level test, speaks MCP over stdio |
| `examples/` | Four small documents to try it on |
| `plugin/` | AutomationML Editor panel that ships the server and registers it with an assistant (Windows), with its own tests |
| `CHANGELOG.md` | What changed in each version |

## Build

Requires the .NET 10 SDK.

```bash
dotnet build src/AmlMcp -c Release
dotnet test AmlMcp.sln
```

The executable is `src/AmlMcp/bin/Release/net10.0/aml-mcp` (`.exe` on Windows).

Ready made instead of built: every [release](https://github.com/hsu-aut/AMLMcp/releases) carries a self
contained binary for Windows (x64), Linux (x64) and macOS (x64 and arm64), and the editor panel. As a NuGet tool
(`dotnet tool install --global AutomationML.McpServer`) it follows once the package is published.

## Connect a client

```bash
claude mcp add aml -s user -- /path/to/aml-mcp --root /path/to/your/models
```

On Windows the `claude` command is a PowerShell script, and PowerShell eats the `--` before the CLI
sees it. Go through `cmd` there:

```powershell
cmd /c 'claude mcp add aml -s user -- "C:\path\to\aml-mcp.exe" --root C:\models'
```

Then ask a question. The first call opens a document, the rest work on it:

> Open examples/plant.aml. Which station carries out the step DrillHole, and how is it tied to the
> behaviour view?

Paths are resolved against the working directory of the server process, which the client decides, so
give absolute ones unless you set `--root` and know where the client starts the server.

Other clients take the same command in their configuration file:

```json
{
  "mcpServers": {
    "aml": {
      "command": "aml-mcp",
      "args": ["--root", "C:\\models"]
    }
  }
}
```

## AutomationML Editor

The panel in `plugin/` carries the server, registers it with Claude Desktop in one click, and reads the
document that is open in the editor. It keeps `--follow` up to date, so the assistant answers about
whatever document you open there, and it watches `--select`, so the assistant can expand and highlight
an element in the tree. A checkbox next to the readable directory passes it as `--write` as well, so
the assistant may create new documents there; it is off until the user ticks it, and the open
document is never changed either way. Claude Desktop is registered in one click; every other MCP
client is registered by pointing the panel at its configuration file, which it writes under the key
that file already uses. Build it on Windows with the .NET 10 SDK; the server is published into the
plugin as part of that build:

```powershell
dotnet build plugin\AmlMcp.Editor.sln -c Release
```

Then add `build\Plugins\Aml.Editor.Plugin.AmlMcp\Release` as a source in the PlugIn Manager of the
editor and install "AmlMcp" from there. Published releases carry the same package, and once it is on
nuget.org the PlugIn Manager finds it by itself. The editor is not needed for anything else here.

## Tools

| Tool | Answers |
|---|---|
| `open_aml_document` | What is in this file: container parts, external libraries and whether they resolve, class libraries, hierarchies with element counts, and how the hierarchies are connected. Without a path it reads the document the editor has open |
| `get_tree` | The containment tree of a hierarchy or element |
| `find_elements` | Elements by text, class or role; class and role filters follow inheritance. It searches the instance hierarchies; matches inside the templates of system unit classes are counted, not listed. For the classes themselves use `list_classes` |
| `get_element` | One element: class, roles, own and inherited attributes, interfaces, children, and every link, reference and mirror relation in both directions. An interface ID answers about its owner and says so |
| `get_neighbors` | What an element is connected to, up to four hops, optionally only across hierarchies |
| `find_path` | The shortest chain of connections between two elements |
| `get_class` | One class: inheritance, attributes with defaults, interfaces, subclasses, how often it is used |
| `list_classes` | The classes of all libraries available to the document |
| `check_references` | Class paths that do not resolve, missing libraries, an alias whose library does not carry the class, links without partners, dangling references, mirrors without master, duplicate IDs with the elements behind them |
| `check_guidelines` | What the document makes of the AutomationML association's conventions for modelling libraries: naming and casing of libraries, files, classes and attributes, what a library says about its origin, versioning, attributes derived from attribute types, units that fit their data type, and where external libraries are kept. Every finding names the rule it comes from. These are conventions, not the standard: nothing here refuses a write or an edit |
| `check_fpb` | Checks the VDI 3682 processes of a document against the rules the server can decide from the file: system limit, ends of a flow, branches, names, connections, geometry, decomposition, the copies of a state on several layers and the validity limits of a characteristic. Every finding names its rule and severity. It refuses nothing |
| `show_in_editor` | Expands and selects one element in the AutomationML Editor the user is working in, so an answer becomes a place in their tree. The editor confirms; without an answer the tool reports that nothing was shown |
| `write_aml_document` | Creates a document from a description, not from XML: the server renders the CAEX, generates every ID, writes the link partners in the form that resolves and adds the classes a description uses when it names no library. A library can carry its Description, Version and origin, and an attribute the attribute type it derives from, which is what the library conventions ask for. With `preview` it renders and checks without writing. It refuses a description that would not resolve, and writes nothing in that case |
| `write_fpb_process` | Writes a process in the words of VDI 3682: states (product, energy, information), operators with the states each takes and gives, and technical resources. The server renders the FPD AutomationML, arranges it in layers from top to bottom and writes it against the FPD library you name. A state produced by nobody is a boundary state coming in, one consumed by nobody a boundary state going out. Goes through the same schema and reference check as `write_aml_document`, and also takes `preview` |
| `edit_aml_document` | Changes an existing document through a list of operations, applied in order and all or none: add, remove, rename, set a class or a role, set or remove an attribute, add or remove an interface, add or remove a link, add a class to a library, set a Description or a Version on a library, a class or an element. Everything the operations do not touch stays byte for byte as it was, and a document the server cannot reproduce exactly is refused rather than rewritten. The answer is a diff on the model. With `preview` it applies and checks without writing. It refuses an edit that would break the schema or leave a reference dangling that resolved before |

### The library conventions

`check_guidelines` answers a different question from `check_references`. That one asks whether the
document holds together, which is the standard's own question and the one that gates a write. This
one asks whether the document is a library anyone else would want to use, which the AutomationML
association has written down with an ID and a priority per rule.

The catalogue in [`src/AmlMcp/GuidelineRules.cs`](src/AmlMcp/GuidelineRules.cs) carries all 66
rules of the guideline. The server decides 26 of them from the file and its name; the rest need a
signature, another version of the library, the association's publication state or a judgement about
intent, and each of those says so instead of being left out. Two of them the file would answer and
the server does not check yet; those are counted apart, because calling them undecidable would be
the same lie as leaving them out. The answer repeats every count, so a clean result is not mistaken
for a clean document.

A rule that is only half decidable says so in its finding. PascalCasing, for instance, is judged by
the first letter and the separators, because `Rollconveyor` and `Roboter` differ only in a word
boundary that the name does not record.

A finding never refuses anything. Roughly a third of the rules are recommendations, most documents
are not libraries at all, and a server that refused legal CAEX over a convention would be the first
thing anyone turns off. A write or an edit that produced a library with mandatory findings says so
in one line and points here.

Source: *AutomationML Guideline fuer Bibliotheksentwicklung* V1.4.6 (2025-02), in full. Its English
edition, *Conventions for modelling AutomationML libraries* V1.0.0 (2023-11), is older and does not
carry the extension families, the version references or the rule about globally unique IDs. Neither
document is part of this repository.

### Process descriptions

`write_fpb_process` takes a process, not CAEX. The description names what the process is and the server
decides how AutomationML says it:

```json
{
  "name": "Drilling",
  "library": "C:/libs/fpd",
  "states": [{"name": "Blank", "kind": "Product"}, {"name": "Drilled blank", "kind": "Product"}],
  "operators": [{"name": "Drill", "inputs": [{"state": "Blank"}], "outputs": [{"state": "Drilled blank"}], "uses": ["Drill press"]}],
  "resources": [{"name": "Drill press"}]
}
```

A flow exists because an operator names a state, with `flow` set to `normal` (the default), `parallel` or
`alternative`. `library` is the FPD library file (`VDI_FPD_DomainLibrary_v0.7.aml`) or the directory that
holds it; the three libraries it refers to have to lie beside it, and all of them inside a `--root`
directory. Which class plays which part, and which attributes (`refObj` and the types derived from it) name
the original of a copy, is read from
[`src/AmlMcp/packs/vdi3682/pack.json`](src/AmlMcp/packs/vdi3682/pack.json), so no class name of the library is
written in the code. Decomposing an operator comes later.

The acceptance test is a set of eight descriptions in [`test/fpb-oracle/cases`](test/fpb-oracle/cases).
A C# test proves the server writes the committed documents, and a Node test lets the importer of FPB.js read
them and compares what it finds, by names and kinds, with an expectation written by hand. The Node test
needs a checkout of FPB.js:

```bash
cd test/fpb-oracle
npm install
FPBJS_DIR=/path/to/FPB.JS npx vitest run
```

It does not run in CI yet. A golden document that is missing is written by a run with `FPB_WRITE_GOLDEN=1`.

### Checking a process

`check_fpb` reads the processes in a document and checks them against the rules of VDI 3682 that the
server can decide from the file. Every finding names its rule, its severity (error, warning or note),
the places it concerns and what the server cannot see there. A document with no FPD process is
answered with that sentence, not with an error. The document has to be written against the VDI_FPD
library v0.7 or later, as `write_fpb_process` does.

The validity limits of a characteristic (E5) are read as the AML import of FPB.js reads them and compared
only where both are numbers, as its model checker does.

The answer also counts the rules the server does not check. X1 and X2 are listed in the catalogue
and the file would answer them, but the server does not decide them yet. It counts what the rules could
not look at as well, and says so even when nothing was found: objects without geometry, which B1, B2, B3
and B6 skip, and links in a process that are not read as a flow or a usage. `check_fpb` never refuses a
write: after `write_fpb_process` it adds one line when the process has an error or a warning, and says
nothing when it has none.

Each tool returns text for the model and `structuredContent` for programs; the record types are in
[`src/AmlMcp/Dto.cs`](src/AmlMcp/Dto.cs). There are two resources, `aml://documents` and
`aml://libraries`, and three prompts, `explain_document`, `trace_to_plant` and `review_document`.

## Options

| Option | Effect |
|---|---|
| `--root <dir>` | Read only below this directory, repeatable. Also applies to the libraries an `ExternalReference` points at. Environment: `AML_MCP_ROOTS`, several directories separated by `;` on Windows and `:` elsewhere |
| `--follow <file>` | Answer about the document whose path this file holds, as long as the client names none. The editor panel keeps it up to date, so switching documents needs no restart. Environment: `AML_MCP_FOLLOW` |
| `--select <file>` | Where `show_in_editor` writes its request, as JSON with `nonce`, `document`, `id` and `path`. The editor panel watches the file, selects the element and answers in `<file>.ack`. Environment: `AML_MCP_SELECT` |
| `--write <dir>` | Allow writing below this directory, repeatable. Without it nothing is written. A readable directory is not a writable one, and a writable directory should be named in `--root` too, or the read tools refuse what was written there. The server warns at startup when it is not. Environment: `AML_MCP_WRITE`, several directories separated by `;` on Windows and `:` elsewhere |
| `--strict-conventions` | Interpret only what CAEX and the shared libraries define. Without it an attribute named `refSomething` whose value is an ID counts as a reference, and `ViewInformation`, `PortCoordinate`, `LabelOffset` and `Waypoint...` count as layout. Environment: `AML_MCP_STRICT=1` |
| `--help`, `--version` | Print usage or version |

Unknown arguments are refused, so a typo such as `--roots` cannot silently start a server without a
restriction. A directory that does not exist is accepted, though, and then nothing is readable: the
server prints the line `aml-mcp: readable directories: ...` to stderr when it starts, which is where
a mistyped path shows. Without `--root` the server reads whatever the user who started it can read.

## What it understands

- **CAEX 2.15** documents have no XML namespace and write link partners as `ID:Interface` or
  `Path:Interface`; both forms resolve.
- **AMLX containers** are recognised by content, opened through their root document relationship, and
  external references resolve inside the package. The check reports a container that is not self contained.
- **External libraries** are loaded from disk next to the document, nested references included. A
  missing library is reported once, with the class paths it takes down with it.
- **Class inheritance**: attributes an element does not set itself are shown with their defaults and the
  class they come from.
- **Mirror objects** are navigable in both directions and are not reported as broken class paths. A base
  class written without its library is a class, not a mirror; the check says which library is missing.
- **Names are not unique** in CAEX. A path that leads to two elements is refused with both IDs, and an
  ID used twice names every element that carries it.
- **Layout** attributes (bounds, waypoints, port coordinates) are hidden unless asked for.
- **A written document** is proved before it lands: validated against the CAEX 3.0 schema the server
  carries, then written beside the target, read back with the same reader and run through the same
  check. A document the schema rejects, or that `check_references` would call a problem, is never
  written.

Graph traversal happens in the server, not in the model, which keeps small local models usable.

## Notes

The server writes only where it was allowed to: the file given with `--select`, to tell an editor
which element to show, and a document below a directory given with `--write`. Without `--write`
nothing is written, an existing file is kept unless the caller asks for it to be replaced, and the
document an editor has open is never replaced. XML is parsed with DTD processing disabled, so a
document carrying a DOCTYPE is refused and an external entity is never resolved. Descriptions and attribute values reach the language model as they
are, so treat documents from untrusted sources accordingly.

## Related

[AMLFPB.js](https://github.com/hsu-aut/AMLFPB.js) and
[AMLPetriNet](https://github.com/hsu-aut/AMLPetriNet) edit VDI/VDE 3682 process descriptions and
Petri nets inside AML documents; their domain libraries are in
[aml-graphical-description-languages](https://github.com/hsu-aut/aml-graphical-description-languages).

## Licence

MIT. Developed at the Institute of Automation Technology, Helmut Schmidt University Hamburg.
