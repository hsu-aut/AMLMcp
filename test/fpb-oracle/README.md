# FPB.js oracle

Proves that the AutomationML this server writes is read by FPB.js's own importer as the plan that was described,
and that `check_fpb` finds in a document what FPB.js's own model checker finds there.
The importer, the model checker and `amlengine-js` are loaded from an FPB.js checkout; nothing in FPB.js is changed.

    cd test/fpb-oracle
    npm install
    FPBJS_DIR=C:/Dev/02_VDI3682/FPB.JS npx vitest run

`FPBJS_DIR` defaults to `../../../../FPB.JS` relative to this folder. It runs under vitest because the importer's
own imports have no file extensions, which plain Node does not resolve. The model checker
(`app/fpb/validation/ModelChecker.js`) loads the same way and needs nothing in `vitest.config.js`: its imports
(`i18n`, `help/utils`, `min-dash`) resolve from the checkout and need no browser. It runs locally only, not in CI.

## The plans (`cases.test.js`)

Each `cases/*.json` is a description; `cases/*.aml` is what the server writes for it (held by `FpbGoldenTests`),
and `cases/*.expected.json` is the plan written by hand that FPB.js must read from it.

## The rules (`rules.test.js`)

- The catalogue in `src/AmlMcp/packs/vdi3682/rules.json` lists the rules of `RULES` in the model checker with the
  same IDs, severities and titles, in the same order; only the `X` rules are this server's own.
- FPB.js's model checker finds no error in any of the eight documents of `cases`.
- `faulty/*.aml` are the documents of `cases` (or the hand-built two-layer document of the C# tests) with one
  change each, said in the document's `Description`. `faulty/manifest.json` holds, per document but the two of A2 (see below), the rules FPB.js
  reports there, sorted, each as often as it is reported. `FpbOracleManifestTests` holds `check_fpb` to exactly
  that. Where the two differ, the checker is fixed, never the manifest.

`shapes.js` stands in for FPB.js's JSON import: it builds the process shapes the model checker reads from the
JSON the AML importer returns, by walking the containers as `JSONImporter` does (a process's `elementsContainer`
holds its system limit, resources and usages; the system limit's holds states, operators and flows). Ends of
connections are found by ID in the same process; `decomposedView` on an operator, and `isDecomposedProcessOperator`
and `parent` on a process, are the IDs the importer writes and are resolved to the operator and to the process
shapes. The types answer `$instanceOf` with the hierarchy of `fpb-moddle`, read from the checkout.

Generating, in this order, after a change to `FpbFaultyDocuments`:

    FPB_WRITE_GOLDEN=1 dotnet test        # from the repository root: writes a faulty document that is missing
    FPB_WRITE_MANIFEST=1 npx vitest run   # here: writes manifest.json from what FPB.js reports

then both suites without the variables. Read what was written before committing it.

The oracle cannot hold A2. FPB.js's AML importer keeps only the first system limit of a process and leaves a
process without one empty, so FPB.js's checker never sees A2 on an imported document. The two documents that
break A2 (`a2-second-limit.aml`, `a2-no-limit.aml`) are therefore not in the manifest but in
`faulty/known-differences.json`, written by hand: what FPB.js reports, what `check_fpb` must report, and why.
The Node test fails the day FPB.js reports A2 there, and the entry can then go.
