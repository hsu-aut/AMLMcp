import path from 'path';
import fs from 'fs';
import { fileURLToPath, pathToFileURL } from 'url';

// Both CAEXDocument and the importer come from the FPB.js checkout. A second copy of
// amlengine-js would give a second CAEXDocument class and the importer's instanceof
// checks would fail without a message.
const here = path.dirname(fileURLToPath(import.meta.url));
const fpbjs = path.resolve(process.env.FPBJS_DIR ?? path.join(here, '../../../../FPB.JS'));
const load = (p) => import(/* @vite-ignore */ pathToFileURL(p).href);

export async function importPlan(amlPath) {
  const { CAEXDocument } = await load(path.join(fpbjs, 'node_modules/amlengine-js/dist/index.js'));
  const { findFpdInstanceHierarchies, convertCaexToFpbJson } =
    await load(path.join(fpbjs, 'app/fpb/aml/mapper/CaexToFpbJson.js'));
  const text = fs.readFileSync(amlPath, 'utf8').replace(/^\uFEFF/, '');
  const doc = CAEXDocument.loadFromString(text);
  const hierarchies = findFpdInstanceHierarchies(doc);
  if (hierarchies.length === 0) throw new Error('no FPD instance hierarchy in ' + amlPath);
  const result = convertCaexToFpbJson(doc, hierarchies[0]);
  // The document's own Description: the faulty documents say there what was changed in them.
  return { model: JSON.parse(result.value), warnings: result.warnings, description: doc.caexFile.description ?? null };
}
