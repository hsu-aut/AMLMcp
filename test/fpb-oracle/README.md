# FPB.js oracle

Proves that the AutomationML this server writes is read by FPB.js's own importer as the plan that was described.
The importer and `amlengine-js` are loaded from an FPB.js checkout; nothing in FPB.js is changed.

    cd test/fpb-oracle
    npm install
    FPBJS_DIR=C:/Dev/02_VDI3682/FPB.JS npx vitest run

`FPBJS_DIR` defaults to `../../../../FPB.JS` relative to this folder. It runs under vitest because the importer's
own imports have no file extensions, which plain Node does not resolve. It runs locally only, not in CI.
