import path from 'path';
import fs from 'fs';
import { fileURLToPath } from 'url';

/**
 * Turns what FPB.js's AML importer returns (the JSON of its exchange format) into the process
 * shapes its model checker reads, the way FPB.js's JSONImporter builds them on the canvas:
 * elements are taken by walking the containers (an id no container lists is never built), every
 * connection gets its ends by id within its own process, and the decomposition links are resolved
 * from the ids the importer writes. The shapes are those of ModelChecker.test.js in FPB.js:
 * `type`, bounds, `incoming`/`outgoing` of connection shapes, and a business object that answers
 * `$instanceOf` with the type hierarchy of fpb-moddle.
 *
 * What it leaves out, because no document this server writes needs it: the automatic layout of
 * elements without visual information (they keep no bounds here, so the geometry rules skip them)
 * and the moddle objects of the characteristics (they stay the plain JSON, which compares alike).
 */

const here = path.dirname(fileURLToPath(import.meta.url));
const fpbjs = path.resolve(process.env.FPBJS_DIR ?? path.join(here, '../../../../FPB.JS'));

// The type hierarchy of fpb-moddle, read from the checkout so it cannot drift from FPB.js.
const schema = JSON.parse(fs.readFileSync(path.join(fpbjs, 'app/fpb/fpb-moddle/resources/fpb.json'), 'utf8'));
const superOf = new Map(schema.types.map((t) => [`${schema.prefix}:${t.name}`, (t.superClass || []).map((s) => `${schema.prefix}:${s}`)]));

function ancestors(type) {
  const all = new Set([type]);
  for (const t of all) for (const s of superOf.get(t) || []) all.add(s);
  return all;
}

const KNOWN = ['fpb:SystemLimit', 'fpb:ProcessOperator', 'fpb:Product', 'fpb:Information', 'fpb:Energy',
  'fpb:Flow', 'fpb:AlternativeFlow', 'fpb:ParallelFlow', 'fpb:TechnicalResource', 'fpb:Usage'];
const STATES_AND_OPERATORS = ['fpb:ProcessOperator', 'fpb:Product', 'fpb:Information', 'fpb:Energy'];
const FLOWS = ['fpb:Flow', 'fpb:AlternativeFlow', 'fpb:ParallelFlow'];

function businessObject(data, type) {
  const kinds = ancestors(type);
  return { ...data, $type: type, $instanceOf: (t) => kinds.has(t) };
}

const isConnection = (element) => !!element.businessObject && element.businessObject.$instanceOf('fpb:Flow');
const mid = (shape) => ({ x: shape.x + shape.width / 2, y: shape.y + shape.height / 2 });
const isText = (value) => typeof value === 'string' || value instanceof String;

/** One process: its root shape, every element built, in build order, and its connections. */
function buildProcess(entry) {
  const data = entry.elementDataInformation || [];
  const visual = entry.elementVisualInformation || [];
  const pro = entry.process;
  const root = {
    id: pro.id,
    type: 'fpb:Process',
    businessObject: {
      ...businessObject({}, 'fpb:Process'),
      id: pro.id,
      elementsContainer: [],
      parent: pro.parent,
      isDecomposedProcessOperator: pro.isDecomposedProcessOperator,
      consistsOfProcesses: pro.consistsOfProcesses || [],
    },
  };
  const built = new Set();
  const elements = []; // JSONImporter's updateElements: shapes and connections, not the system limit
  const connections = [];

  const visualOf = (id) => visual.find((v) => v.id === id);

  function take(id, container) {
    const d = data.find((e) => e.id === id);
    if (!d || built.has(id) || !KNOWN.includes(d.$type)) return; // FPB.js warns and skips
    built.add(id);
    const type = d.$type;
    const v = visualOf(id);

    if (type === 'fpb:SystemLimit') {
      const limit = { id, type, ...bounds(v), incoming: [], outgoing: [],
        businessObject: { ...businessObject(d, type), elementsContainer: [] } };
      root.businessObject.elementsContainer.push(limit);
      (d.elementsContainer || []).forEach((inner) => take(inner, limit));
      return;
    }
    if (STATES_AND_OPERATORS.includes(type) || type === 'fpb:TechnicalResource') {
      const shape = { id, type, ...bounds(v), incoming: [], outgoing: [], businessObject: businessObject(d, type) };
      // states and operators go where they are listed; resources always to the process
      (type === 'fpb:TechnicalResource' ? root : container).businessObject.elementsContainer.push(shape);
      elements.push(shape);
      return;
    }
    // a flow goes where it is listed, a usage always to the process
    const connection = {
      id, type, source: null, target: null,
      waypoints: v && Array.isArray(v.waypoints) ? v.waypoints.map((p) => ({ x: p.x, y: p.y })) : [],
      businessObject: businessObject(d, type),
    };
    const home = FLOWS.includes(type) ? container : root;
    home.businessObject.elementsContainer.push(connection);
    elements.push(connection);
    connections.push({ connection, home });
  }

  (pro.elementsContainer || []).forEach((id) => take(id, root));
  return { root, elements, connections };
}

function bounds(v) {
  return v ? { x: v.x, y: v.y, width: v.width, height: v.height } : {};
}

/**
 * The process shapes of an imported model, ready for checkModel.
 * @param {Array} model the JSON array importPlan returns as `model`
 */
export function toShapes(model) {
  const entries = model.filter((e) => e && e.process && e.process.id);
  const processes = entries.map(buildProcess);
  const byId = new Map(processes.map((p) => [p.root.id, p]));

  // the entry layer's parent is the project, which has no business object (JSONImporter)
  const project = model.find((e) => e && e.$type === 'fpb:Project');
  const entryPoint = project && byId.has(project.entryPoint) ? project.entryPoint
    : (entries.find((e) => !e.process.isDecomposedProcessOperator) || entries[0] || { process: {} }).process.id;

  for (const p of processes) {
    const bo = p.root.businessObject;
    if (p.root.id === entryPoint) bo.parent = { $type: 'fpb:Project', entryPoint };
    else if (isText(bo.parent) && byId.has(bo.parent)) bo.parent = byId.get(bo.parent).root;
    bo.consistsOfProcesses = bo.consistsOfProcesses.map((id) => (isText(id) ? byId.get(id)?.root : id)).filter(Boolean);

    for (const element of p.elements) {
      if (isConnection(element)) {
        // ends are looked up among the elements of the same process; diagram-js adds the
        // connection to the end's incoming or outgoing as soon as that end is set
        const sourceRef = element.businessObject.sourceRef;
        const targetRef = element.businessObject.targetRef;
        const source = p.elements.find((e) => e.id === sourceRef);
        const target = p.elements.find((e) => e.id === targetRef);
        if (source) { element.source = source; source.outgoing.push(element); }
        if (target) { element.target = target; target.incoming.push(element); }
      } else if (element.businessObject.$instanceOf('fpb:ProcessOperator') && element.businessObject.decomposedView) {
        const child = byId.get(element.businessObject.decomposedView);
        element.businessObject.decomposedView = child ? child.root : null;
        if (child) child.root.businessObject.isDecomposedProcessOperator = element.businessObject;
      }
    }
  }

  // a sub-process without a resolvable parent takes the process that lists it
  for (const p of processes) {
    for (const child of p.root.businessObject.consistsOfProcesses) {
      const childBo = child.businessObject;
      if (!childBo.parent || isText(childBo.parent)) childBo.parent = p.root;
    }
  }

  for (const p of processes) {
    for (const { connection, home } of p.connections) {
      if (!connection.source || !connection.target) {
        // FPB.js drops a connection with an unresolved end from its container (with a warning)
        const list = home.businessObject.elementsContainer;
        list.splice(list.indexOf(connection), 1);
      } else if (connection.waypoints.length < 2) {
        connection.waypoints = [mid(connection.source), mid(connection.target)];
      }
    }
  }

  return processes.map((p) => p.root);
}
