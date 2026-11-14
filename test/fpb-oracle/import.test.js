import path from 'node:path';
import { describe, it, expect } from 'vitest';
import { importPlan } from './importer.js';

const fpbjs = path.resolve(process.env.FPBJS_DIR ?? '../../../../FPB.JS');

describe('the FPB.js importer runs from this repository', () => {
  it('reads the golden document written by the C# mapper', async () => {
    const model = await importPlan(fpbjs + '/tests/unit/aml/oracle/expected/convert/fpbjs-temperieren.aml');
    expect(model).toBeTruthy();
    expect(JSON.stringify(model)).toContain('ProcessOperator');
  });
});
