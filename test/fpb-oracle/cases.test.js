import { describe, it, expect } from 'vitest';
import fs from 'fs';
import path from 'path';
import { fileURLToPath } from 'url';
import { importPlan } from './importer.js';

const casesDir = path.join(path.dirname(fileURLToPath(import.meta.url)), 'cases');
const names = fs.readdirSync(casesDir).filter((f) => f.endsWith('.aml')).map((f) => f.slice(0, -4)).sort();

const bare = (type) => type.replace(/^fpb:/, '');
const byText = (a, b) => JSON.stringify(a).localeCompare(JSON.stringify(b));

/** What FPB.js read, as names and kinds. Never as IDs: this server and the mapper derive them differently. */
function readModel(entries) {
  const process = entries.find((e) => e.elementDataInformation);
  const data = process.elementDataInformation;
  const visual = process.elementVisualInformation;
  const nameOf = new Map(data.map((e) => [e.id, e.name]));
  const flowTypes = ['fpb:Flow', 'fpb:ParallelFlow', 'fpb:AlternativeFlow'];
  const states = data.filter((e) => ['fpb:Product', 'fpb:Energy', 'fpb:Information'].includes(e.$type));
  const flows = data.filter((e) => flowTypes.includes(e.$type));
  const usages = data.filter((e) => e.$type === 'fpb:Usage');
  const limit = data.find((e) => e.$type === 'fpb:SystemLimit');
  const resourceNames = data.filter((e) => e.$type === 'fpb:TechnicalResource').map((e) => e.name);
  const operatorNames = data.filter((e) => e.$type === 'fpb:ProcessOperator').map((e) => e.name);
  return {
    data, visual, states, flows, usages, limit,
    summary: {
      systemLimit: limit?.name,
      operators: operatorNames.sort(),
      states: states.map((s) => ({ name: s.name, kind: bare(s.$type) })).sort(byText),
      flows: flows.map((f) => ({ from: nameOf.get(f.sourceRef), to: nameOf.get(f.targetRef), kind: bare(f.$type) })).sort(byText),
      resources: resourceNames.sort(),
      usages: usages.map((u) => {
        const ends = [nameOf.get(u.sourceRef), nameOf.get(u.targetRef)];
        return { operator: ends.find((n) => operatorNames.includes(n)), resource: ends.find((n) => resourceNames.includes(n)) };
      }).sort(byText),
      boundaryIn: states.filter((s) => s.incoming.length === 0).map((s) => s.name).sort(),
      boundaryOut: states.filter((s) => s.outgoing.length === 0).map((s) => s.name).sort(),
    },
  };
}

const sorted = (expected) => ({
  ...expected,
  operators: [...expected.operators].sort(),
  states: [...expected.states].sort(byText),
  flows: [...expected.flows].sort(byText),
  resources: [...expected.resources].sort(),
  usages: [...expected.usages].sort(byText),
  boundaryIn: [...expected.boundaryIn].sort(),
  boundaryOut: [...expected.boundaryOut].sort(),
});

describe('FPB.js reads what the server wrote as the plan that was described', () => {
  it('has cases', () => expect(names.length).toBeGreaterThanOrEqual(6));

  describe.each(names)('%s', (name) => {
    const expected = JSON.parse(fs.readFileSync(path.join(casesDir, `${name}.expected.json`), 'utf8'));
    let imported;
    const load = async () => (imported ??= await importPlan(path.join(casesDir, `${name}.aml`)));

    it('reads the same operators, states, flows, resources and usages', async () => {
      const { model } = await load();
      expect(readModel(model).summary).toEqual(sorted(expected));
    });

    it('reads it without a warning', async () => {
      const { warnings } = await load();
      expect(warnings).toEqual([]);
    });

    it('draws every object and every flow', async () => {
      const m = readModel((await load()).model);
      const drawn = new Set(m.visual.map((v) => v.id));
      for (const e of m.data.filter((x) => x.$type !== 'fpb:Usage')) {
        // Usages are not drawn by the importer's own mapper either; everything else has a place.
        expect(drawn.has(e.id), `${e.$type} ${e.name ?? e.id}`).toBe(true);
      }
      for (const v of m.visual.filter((x) => x.waypoints)) expect(v.waypoints.length).toBeGreaterThanOrEqual(2);
    });

    it('puts boundary states on the upper and lower border of the system limit', async () => {
      const m = readModel((await load()).model);
      const box = m.visual.find((v) => v.id === m.limit.id);
      const centre = (n) => { const v = m.visual.find((x) => x.id === m.states.find((s) => s.name === n).id); return v.y + v.height / 2; };
      for (const n of expected.boundaryIn) expect(centre(n)).toBeCloseTo(box.y, 0);
      for (const n of expected.boundaryOut) expect(centre(n)).toBeCloseTo(box.y + box.height, 0);
    });
  });
});
