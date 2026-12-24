// main.js imports the widgets and helpers, and they import main.js back. An ES module graph runs every module main.js
// imports before main.js's own body, so a binding of main.js (a `let`, `const`, `class` or `export function` result
// such as `store`) is not ready while those modules load: reading it at module scope throws, and the panel stays black
// (#2321 nearly shipped `store.get(...)` at the top of widgets/basic.js). Functions that run later may use it freely.
// This reads each module the panel loads with acorn and fails on a read of a main.js binding that runs while the
// module loads: at module scope, in a function called from there, or in an imported function called from there.
const { test, expect } = require('@playwright/test');
const acorn = require('acorn');
const fs = require('fs');
const path = require('path');

const WWW = path.join(__dirname, '../../android/app/src/main/assets/www');
const FN = new Set(['FunctionDeclaration', 'FunctionExpression', 'ArrowFunctionExpression']);

function children(node, visit) {
  for (const key in node) {
    if (key === 'loc') continue;
    const value = node[key];
    if (Array.isArray(value)) value.forEach((v) => v && typeof v.type === 'string' && visit(v));
    else if (value && typeof value.type === 'string') visit(value);
  }
}

/**
 * Reads of main.js bindings that run while the modules load, as "file:line what". `read(file)` gives a module's
 * source; `entry` is main.js's path. Paths are joined with path.posix, so the test can use made-up ones.
 */
function startupReads(read, entry) {
  const resolve = (from, spec) => (spec.startsWith('.') ? path.posix.join(path.posix.dirname(from), spec) : null);
  const ast = new Map();
  const parse = (file) => {
    if (!ast.has(file)) ast.set(file, acorn.parse(read(file), { ecmaVersion: 'latest', sourceType: 'module', locations: true }));
    return ast.get(file);
  };
  // every module the entry loads statically (an import() runs later, after main.js)
  const modules = [], seen = new Set(), queue = [entry];
  while (queue.length) {
    const file = queue.shift();
    if (seen.has(file)) continue;
    seen.add(file); modules.push(file);
    for (const n of parse(file).body)
      if ((n.type === 'ImportDeclaration' || n.type === 'ExportNamedDeclaration' || n.type === 'ExportAllDeclaration') && n.source) {
        const next = resolve(file, n.source.value);
        if (next) queue.push(next);
      }
  }
  const exported = new Map(); // module -> Map(export name -> what it reads)
  let found = [];
  for (let pass = 0; pass < 3; pass++) { // an imported function's reads are known once its module has been through
    found = [];
    for (const file of modules) {
      if (file === entry) continue;
      const body = parse(file).body;
      const bound = new Map(); // local name -> what reading it means
      for (const n of body) {
        if (n.type !== 'ImportDeclaration') continue;
        const from = resolve(file, n.source.value);
        for (const s of n.specifiers) {
          const name = s.imported ? s.imported.name : 'default';
          if (from === entry) bound.set(s.local.name, { read: s.local.name });
          else if (exported.get(from)?.has(name)) bound.set(s.local.name, { call: exported.get(from).get(name) });
        }
      }
      if (!bound.size) { exported.set(file, new Map()); continue; }
      // the module's own functions, and which of them read a main.js binding when called
      const fns = new Map();
      for (const n of body) {
        const d = n.type === 'ExportNamedDeclaration' || n.type === 'ExportDefaultDeclaration' ? n.declaration : n;
        if (d?.type === 'FunctionDeclaration' && d.id) fns.set(d.id.name, d.body);
        if (d?.type === 'VariableDeclaration') for (const v of d.declarations) if (v.id.type === 'Identifier' && v.init && FN.has(v.init.type)) fns.set(v.id.name, v.init.body);
      }
      const direct = (node) => { // names read or called in `node` itself, not in the functions it defines
        const names = new Set();
        (function walk(n) {
          if (FN.has(n.type) || n.type === 'MethodDefinition') return;
          if (n.type === 'Identifier') names.add(n.name);
          if (n.type === 'MemberExpression' && !n.computed) { walk(n.object); return; }
          if (n.type === 'Property' && !n.computed && !n.shorthand) { walk(n.value); return; }
          children(n, walk);
        })(node);
        return names;
      };
      const reads = new Map();
      for (let changed = true; changed;) {
        changed = false;
        for (const [name, fnBody] of fns) {
          if (reads.has(name)) continue;
          for (const used of direct(fnBody)) {
            const b = bound.get(used);
            const why = b ? (b.read ?? b.call) : reads.has(used) && used !== name ? `${used}() -> ${reads.get(used)}` : null;
            if (why) { reads.set(name, why); changed = true; break; }
          }
        }
      }
      const ex = new Map();
      for (const n of body) {
        if (n.type !== 'ExportNamedDeclaration' || !n.declaration) continue;
        const d = n.declaration;
        const names = d.type === 'FunctionDeclaration' ? [d.id.name] : d.type === 'VariableDeclaration' ? d.declarations.map((v) => v.id.name) : [];
        for (const name of names) if (reads.has(name)) ex.set(name, `${path.posix.basename(file)}:${name}() -> ${reads.get(name)}`);
      }
      exported.set(file, ex);
      // what runs while the module loads: its top level, the classes' static parts, functions called right there
      const rel = path.posix.relative(path.posix.dirname(entry), file);
      (function walk(n) {
        if (n.type === 'FunctionDeclaration' || n.type === 'ImportDeclaration' || n.type === 'ExportSpecifier') return;
        if (FN.has(n.type)) return; // a function value runs only when called
        if (n.type === 'MethodDefinition' || (n.type === 'PropertyDefinition' && !n.static)) return;
        if (n.type === 'CallExpression') {
          if (FN.has(n.callee.type)) walk(n.callee.body); // (() => { ... })()
          const b = n.callee.type === 'Identifier' && bound.get(n.callee.name);
          if (b?.call) found.push(`${rel}:${n.loc.start.line} calls ${n.callee.name}(), which reads ${b.call}`);
          if (n.callee.type === 'Identifier' && reads.has(n.callee.name)) found.push(`${rel}:${n.loc.start.line} calls ${n.callee.name}(), which reads ${reads.get(n.callee.name)}`);
        }
        if (n.type === 'Identifier' && bound.get(n.name)?.read) found.push(`${rel}:${n.loc.start.line} reads ${n.name}`);
        if (n.type === 'MemberExpression' && !n.computed) { walk(n.object); return; }
        if (n.type === 'Property' && !n.computed && !n.shorthand) { walk(n.value); return; }
        children(n, walk);
      })(parse(file));
    }
  }
  return { modules: modules.length, found };
}

test('the scan finds a main.js binding read while a module loads, and leaves later reads alone', () => {
  const files = {
    '/w/main.js': "import './a.js';\nimport './b.js';\nexport const store = {};\nexport function h() {}\n",
    '/w/a.js': [
      "import { store, h } from './main.js';",
      "let id = Number(store.get('oc-req-seq')) || 0;", // 2: the #2321 line
      'function read() { return store.get(1); }',
      'read();', // 4
      'export function later() { return h(); }',
      'const onTap = () => store.set(1);',
      'class C { static s = store; m() { return store; } }', // 7: the static field
      '(() => h())();', // 8
      'export const view = { tap() { return store; }, other: () => h() };',
    ].join('\n'),
    '/w/b.js': "import { later } from './a.js';\nlater();\nexport const x = () => later();\n", // 2: through another module
  };
  const { found } = startupReads((f) => files[f], '/w/main.js');
  expect(found.sort()).toEqual([
    'a.js:2 reads store',
    'a.js:4 calls read(), which reads store',
    'a.js:7 reads store',
    'a.js:8 reads h',
    'b.js:2 calls later(), which reads a.js:later() -> h',
  ]);
});

test('no module the panel loads reads a main.js binding before main.js has run', () => {
  const { modules, found } = startupReads((f) => fs.readFileSync(f, 'utf8'), path.posix.join(WWW.split(path.sep).join('/'), 'main.js'));
  expect(modules).toBeGreaterThan(40);
  expect(found).toEqual([]);
});
