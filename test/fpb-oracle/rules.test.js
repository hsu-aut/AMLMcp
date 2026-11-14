import { describe, it, expect } from 'vitest';
import fs from 'fs';
import path from 'path';
import { fileURLToPath, pathToFileURL } from 'url';
import { importPlan } from './importer.js';
import { toShapes } from './shapes.js';

// The model checker comes from the FPB.js checkout, the same way importer.js loads the mapper.
const here = path.dirname(fileURLToPath(import.meta.url));
const fpbjs = path.resolve(process.env.FPBJS_DIR ?? path.join(here, '../../../../FPB.JS'));
const { checkModel, RULES } =
  await import(/* @vite-ignore */ pathToFileURL(path.join(fpbjs, 'app/fpb/validation/ModelChecker.js')).href);

const catalogue = JSON.parse(fs.readFileSync(path.join(here, '../../src/AmlMcp/packs/vdi3682/rules.json'), 'utf8'));
const casesDir = path.join(here, 'cases');
const cases = fs.readdirSync(casesDir).filter((f) => f.endsWith('.aml')).sort();
const faultyDir = path.join(here, 'faulty');
const manifestPath = path.join(faultyDir, 'manifest.json');
const faulty = fs.existsSync(faultyDir) ? fs.readdirSync(faultyDir).filter((f) => f.endsWith('.aml')).sort() : [];

/** What FPB.js reports on a document: its importer, then its model checker. */
async function findings(amlPath) {
  const { model } = await importPlan(amlPath);
  return checkModel(toShapes(model));
}

/** The manifest entry of one faulty document: its mutation and the rules FPB.js reports, sorted, each as often as reported. */
async function entryOf(file) {
  const amlPath = path.join(faultyDir, file);
  const { model, description } = await importPlan(amlPath);
  const rules = checkModel(toShapes(model)).map((i) => i.rule).sort();
  return { file, mutation: description, rules };
}

describe('the FPB.js model checker runs from this repository', () => {
  it('has the 24 rules of its catalogue', () => {
    expect(Object.keys(RULES).length).toBe(24);
  });
});

describe('The_catalogue_matches_the_checker', () => {
  it('lists the rules of FPB.js with their IDs, severities and titles, in that order', () => {
    // X1 and X2 are this server's own additions; everything else is FPB.js's numbering.
    const ported = catalogue.filter((r) => !r.id.startsWith('X'))
      .map((r) => ({ id: r.id, severity: r.severity, title: r.title }));
    const checker = Object.entries(RULES).map(([id, r]) => ({ id, severity: r.severity, title: r.title }));
    expect(ported).toEqual(checker);
  });
});

describe('FPB.js_finds_nothing_in_the_documents_the_server_writes', () => {
  it('has the eight cases', () => expect(cases.length).toBeGreaterThanOrEqual(8));

  it.each(cases)('%s has no error', async (file) => {
    const issues = await findings(path.join(casesDir, file));
    // warnings and notes are allowed here; an error means the server wrote a broken plan
    expect(issues.filter((i) => i.severity === 'error').map((i) => `${i.rule}: ${i.message}`)).toEqual([]);
  });
});

// The faulty documents are written by the C# half (FpbOracleManifestTests, FPB_WRITE_GOLDEN=1).
// FPB_WRITE_MANIFEST=1 writes manifest.json from what FPB.js reports on them; without it the
// manifest must still be what FPB.js reports. The C# half then holds check_fpb to the manifest.
// The documents of known-differences.json (written by hand) are not in the manifest: FPB.js cannot
// see their fault, and the file says what each side reports and why.
const knownPath = path.join(faultyDir, 'known-differences.json');
const known = fs.existsSync(knownPath) ? JSON.parse(fs.readFileSync(knownPath, 'utf8')) : [];
const isKnown = (file) => known.some((k) => k.file === file);
const compared = faulty.filter((file) => !isKnown(file));

describe('FPB.js reports what the manifest of the faulty documents holds', () => {
  it('has faulty documents', () => expect(compared.length).toBeGreaterThan(0));

  if (process.env.FPB_WRITE_MANIFEST === '1') {
    it('writes the manifest', async () => {
      const entries = [];
      for (const file of compared) entries.push(await entryOf(file));
      fs.writeFileSync(manifestPath, JSON.stringify(entries, null, 2) + '\n');
    });
    return;
  }

  const manifest = fs.existsSync(manifestPath) ? JSON.parse(fs.readFileSync(manifestPath, 'utf8')) : [];

  it('lists every faulty document that is not a known difference', () => {
    expect(fs.existsSync(manifestPath), `${manifestPath} is missing; run once with FPB_WRITE_MANIFEST=1`).toBe(true);
    expect(manifest.map((e) => e.file)).toEqual(compared);
  });

  it.each(compared)('%s', async (file) => {
    expect(await entryOf(file)).toEqual(manifest.find((e) => e.file === file));
  });
});

describe('FPB.js still cannot see the fault of the known differences', () => {
  it('names only faulty documents', () => {
    for (const k of known) expect(faulty).toContain(k.file);
  });

  // The day FPB.js reports A2 here, its importer has changed and the entry can go.
  it.each(known.map((k) => [k.file, k]))('%s', async (file, k) => {
    const { mutation, rules } = await entryOf(file);
    expect(mutation).toBe(k.mutation);
    expect(rules).toEqual(k.fpbjs);
    expect(rules).not.toContain('A2');
  });
});
