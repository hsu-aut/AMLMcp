# Security

## Reporting

Report a vulnerability through [private vulnerability reporting](https://github.com/hsu-aut/AMLMcp/security/advisories/new)
on this repository. If that is not possible, open an issue that says a security report is waiting,
without details, and we will arrange a channel.

## What this server does

It reads AutomationML files and answers questions about them over stdio, opens no network
connection, and runs with the rights of the user who started it. It writes in two places, both of
which the operator has to switch on: the file given with `--select`, which holds the element an
editor should show and next to which the editor answers, and a document written with
`write_aml_document`, `write_fpb_process` or `edit_aml_document` below a directory given with `--write`.

Three things follow from that, and all three are the operator's decision:

**Reading is fenced with `--root`.** Without it the server reads any file the client asks for.
With it, that directory and everything below it is all it will touch, including the libraries an
`ExternalReference` points at and the document an editor points at through `--follow`. Unknown
command line arguments are refused, so a typo cannot widen the fence unnoticed. The server prints
the readable directories to stderr when it starts.

**Writing is off until it is switched on, and fenced separately with `--write`.** Without it
nothing is written at all: an assistant that asks is told that the server may not write, and may ask
for a preview instead, which renders and checks a described document without touching the disk. A
directory the server may read is not a directory it may write into; a directory given to both has to
be named in both. The path is resolved before it is checked: the target itself and the
deepest directory of it that already exists, so a link at either of those two places cannot
widen the fence. A link further up the chain is not followed; on Windows creating one needs
administrator rights or developer mode, and the server never creates one. An existing file is kept unless the caller explicitly asks
for it to be replaced, and the document an editor has open through `--follow` is never replaced. A document is also changed only through
`edit_aml_document`, and only one the server can reproduce byte for byte: it is parsed, written out
again and compared with the file before any change is made, and a document that does not come back
identical is refused rather than rewritten. An edit reads the document before it changes it, so a document outside the readable directories is refused even for a preview: a directory given to `--write` but not to `--root` can be written into and not edited. An edit leaves every byte it did not touch alone, and
it is refused if it would break the CAEX 3.0 schema or leave a reference dangling that resolved
before. What
is written is proved first: it is rendered, validated against the CAEX 3.0 schema the server carries,
written beside the target, read back with the ordinary reader and run through the ordinary reference
check, and a document the schema rejects or the check calls a problem is not written at all. The server prints the writable directories to stderr when it starts. The editor panel sets a write
directory only when the user ticks the box beside the readable directory, and it shows the entry it
writes before writing it.

**Document content reaches the language model as it is.** Descriptions, names and attribute values
are passed through verbatim. A document from an untrusted source is untrusted input to whatever
model the client uses; treat it that way. XML is parsed with DTD processing disabled: a document that carries a DOCTYPE is refused, so an
external entity is never resolved.

## Supported versions

The latest release. Fixes go into a new version rather than into older ones.
