// Unit tests for the client model of the Engine JSON contract (src/lib/graph.ts).
// Run with `npm test` (Node's built-in runner; Node strips the TypeScript types).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  computeColumns,
  createNode,
  fromEngineNodes,
  newId,
  parseDefinition,
  serializeDefinition,
  suggestJoin,
  toEngineNodes,
  upstreamOf,
  validateNodes,
  wouldCycle,
} from '../../src/lib/graph.ts';
import type { CanvasNode } from '../../src/lib/graph.ts';
import type { NodeDef, Table } from '../../src/lib/types.ts';
import { formatSql, nodeStepSql } from '../../src/lib/sql.ts';

const tables: Table[] = [
  {
    name: 'orders',
    displayName: 'orders',
    columns: [
      { name: 'customer_id', dataType: 'integer', isPrimaryKey: false, referencesTable: 'customers', referencesColumn: 'customer_id' },
      { name: 'order_date', dataType: 'date', isPrimaryKey: false },
      { name: 'order_id', dataType: 'integer', isPrimaryKey: true },
      { name: 'status', dataType: 'text', isPrimaryKey: false },
      { name: 'total_amount', dataType: 'numeric', isPrimaryKey: false },
    ],
  },
  {
    name: 'customers',
    displayName: 'customers',
    columns: [
      { name: 'customer_id', dataType: 'integer', isPrimaryKey: true },
      { name: 'name', dataType: 'text', isPrimaryKey: false },
    ],
  },
];

const table = (name: string, id = name): CanvasNode => ({ ...createNode('Data Table', { x: 0, y: 0 }), Id: id, Table: name });

test('multi-condition filter expands to an engine chain and folds back', () => {
  const t = table('orders', 't');
  const f: CanvasNode = {
    ...createNode('Filter', { x: 300, y: 0 }, ['t']),
    Id: 'f',
    Conditions: [
      { FilterColumnIndex: 3, Operator: 'DoesNotEqual', FilterCompareColumnIndex: null, FilterValue1: 'Cancelled', CaseSensitive: false },
      { FilterColumnIndex: 4, Operator: 'GreaterThan', FilterCompareColumnIndex: null, FilterValue1: '100', CaseSensitive: false },
      { FilterColumnIndex: 1, Operator: 'ThisMonth', FilterCompareColumnIndex: null, FilterValue1: '', CaseSensitive: false },
    ],
  };
  const sort: CanvasNode = { ...createNode('Sort', { x: 600, y: 0 }, ['f']), Id: 's', SortColumns: ['order_date'], SortDirections: [false] };

  const engine = toEngineNodes([t, f, sort]);
  const filters = engine.filter((n) => n.Type === 'Filter');
  assert.equal(filters.length, 3, 'one engine Filter per condition');
  // The last link keeps the canvas id so downstream inputs stay valid.
  assert.equal(filters[2].Id, 'f');
  assert.deepEqual(engine.find((n) => n.Id === 's')!.Inputs, ['f']);
  // Chain wiring: t → f~0 → f~1 → f
  assert.deepEqual(filters[0].Inputs, ['t']);
  assert.deepEqual(filters[1].Inputs, [filters[0].Id]);
  assert.deepEqual(filters[2].Inputs, [filters[1].Id]);
  // Value-less operators send "" (the Engine treats null as "not configured").
  assert.equal(filters[2].FilterValue1, '');
  // No canvas-only keys leak into the engine JSON.
  assert.ok(engine.every((n) => !('Conditions' in n)));

  const back = fromEngineNodes(engine);
  assert.equal(back.length, 3);
  const folded = back.find((n) => n.Id === 'f')!;
  assert.deepEqual(folded.Inputs, ['t']);
  assert.equal(folded.Conditions!.length, 3);
  assert.equal(folded.Conditions![1].FilterValue1, '100');
});

test('legacy single filters stay separate nodes', () => {
  const legacy: NodeDef[] = [
    { Id: 'a', Type: 'Data Table', Table: 'orders', Top: 0, Left: 0 },
    { Id: 'b', Type: 'Filter', Inputs: ['a'], FilterColumnIndex: 3, Operator: 'EqualTo', FilterValue1: 'Shipped', Top: 0, Left: 200 },
    { Id: 'c', Type: 'Filter', Inputs: ['b'], FilterColumnIndex: 4, Operator: 'LessThan', FilterValue1: '50', Top: 0, Left: 400 },
  ];
  const nodes = fromEngineNodes(legacy);
  assert.equal(nodes.filter((n) => n.Type === 'Filter').length, 2);
});

test('legacy compacted AggColumnIndexes are expanded positionally', () => {
  // Legacy UI skipped Count when writing AggColumnIndexes; the Engine reads them by position.
  const legacy: NodeDef[] = [
    { Id: 'a', Type: 'Data Table', Table: 'orders' },
    { Id: 's', Type: 'Summarize', Inputs: ['a'], GroupByColumnIndexes: [3], GroupByFunctions: [null], AggFunctions: ['1', '2'], AggColumnIndexes: [4] },
  ];
  const [, s] = fromEngineNodes(legacy);
  assert.deepEqual(s.AggColumnIndexes, [0, 4]);
  assert.deepEqual(s.GroupByFunctions, ['1']);
});

test('column flow mirrors the engine: join, select aliases by output position, summarise names', () => {
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    table('customers', 'c'),
    { ...createNode('Join', { x: 0, y: 0 }, ['o', 'c']), Id: 'j', Table1Column: 'customer_id', Table2Column: 'customer_id' },
    // keep name (6) and total_amount (4), in that order; alias the *second output* column
    { ...createNode('Select', { x: 0, y: 0 }, ['j']), Id: 'sel', IncludedColumnIndexes: [6, 4], ColumnAliases: [null, 'Amount'] },
    { ...createNode('Summarize', { x: 0, y: 0 }, ['sel']), Id: 'sum', GroupByColumnIndexes: [0], GroupByFunctions: ['1'], AggFunctions: ['1', '2'], AggColumnIndexes: [0, 1] },
  ];
  const cols = computeColumns(nodes, tables);
  assert.equal(cols.get('j')!.length, 7);
  assert.deepEqual(cols.get('sel')!.map((c) => c.name), ['name', 'Amount']);
  assert.deepEqual(cols.get('sum')!.map((c) => c.name), ['name', 'Count', 'Total Amount']);
});

test('append intersects columns unless unique columns are included', () => {
  const nodes: CanvasNode[] = [table('orders', 'o'), table('customers', 'c'), { ...createNode('Append', { x: 0, y: 0 }, ['o', 'c']), Id: 'a' }];
  assert.deepEqual(computeColumns(nodes, tables).get('a')!.map((c) => c.name), ['customer_id']);
  nodes[2] = { ...nodes[2], IncludeUniqueColumns: true };
  assert.equal(computeColumns(nodes, tables).get('a')!.length, 6);
});

test('validation flags unconfigured nodes and missing inputs', () => {
  const nodes: CanvasNode[] = [
    { ...createNode('Data Table', { x: 0, y: 0 }), Id: 't' },
    { ...createNode('Sort', { x: 0, y: 0 }), Id: 's' },
    { ...createNode('Join', { x: 0, y: 0 }, ['t', '']), Id: 'j' },
  ];
  const issues = validateNodes(nodes, tables);
  assert.ok(issues.some((i) => i.nodeId === 't' && /table/i.test(i.message)));
  assert.ok(issues.some((i) => i.nodeId === 's' && /input/i.test(i.message)));
  assert.ok(issues.some((i) => i.nodeId === 'j' && /two inputs/i.test(i.message)));
});

test('graph helpers: upstream set and cycle detection', () => {
  const nodes: CanvasNode[] = [table('orders', 'a'), { ...createNode('Sort', { x: 0, y: 0 }, ['a']), Id: 'b' }, { ...createNode('Select', { x: 0, y: 0 }, ['b']), Id: 'c' }];
  assert.deepEqual([...upstreamOf(nodes, 'c')].sort(), ['a', 'b', 'c']);
  assert.equal(wouldCycle(nodes, 'c', 'a'), true, 'connecting c → a would loop');
  assert.equal(wouldCycle(nodes, 'a', 'c'), false);
});

test('join suggestion prefers foreign keys', () => {
  const left = tables[0].columns.map((c) => ({ name: c.name, type: c.dataType }));
  const right = tables[1].columns.map((c) => ({ name: c.name, type: c.dataType }));
  assert.deepEqual(suggestJoin(left, right, 'orders', 'customers', tables), { left: 'customer_id', right: 'customer_id' });
  assert.deepEqual(suggestJoin(right, left, 'customers', 'orders', tables), { left: 'customer_id', right: 'customer_id' });
});

test('definitions round-trip with extra top-level keys preserved', () => {
  const nodes = [table('orders', 'o')];
  const raw = serializeDefinition(nodes, 'o', { Builder: 'wizard', Wizard: { table: 'orders' } });
  const def = parseDefinition(raw)!;
  assert.equal(def.SelectedNodeId, 'o');
  assert.equal(def.Builder, 'wizard');
  assert.deepEqual(def.Wizard, { table: 'orders' });
  assert.equal(parseDefinition('not json'), null);
  assert.equal(parseDefinition('{"Nodes":[]}'), null);
});

test('SQL helpers: per-node step extraction and clause line breaks', () => {
  const sql =
    'WITH node_a AS (SELECT t."x" AS Column_0 FROM "orders" AS t),node_b_c AS (SELECT * FROM node_a WHERE LOWER(node_a.Column_0) <> LOWER(\'x\'))SELECT Column_0 AS "x" FROM node_b_c ORDER BY Column_0 ASC';
  assert.equal(nodeStepSql(sql, 'b-c'), "SELECT * FROM node_a WHERE LOWER(node_a.Column_0) <> LOWER('x')");
  assert.equal(nodeStepSql(sql, 'missing'), sql);
  const formatted = formatSql(nodeStepSql(sql, 'b-c'));
  assert.deepEqual(formatted.split('\n').map((l) => l.split(' ')[0]), ['SELECT', 'FROM', 'WHERE']);
});

test('node ids are 6-character base58, unique case-insensitively', () => {
  const id = newId();
  assert.match(id, /^[1-9A-HJ-NP-Za-km-z]{6}$/);
  // Ids end up in unquoted SQL aliases; PostgreSQL folds those to lower case, so a new id
  // must not equal an existing one ignoring case.
  const taken = new Set<string>();
  for (let i = 0; i < 5000; i++) {
    const next = newId(taken);
    assert.ok(![...taken].some((t) => t.toLowerCase() === next.toLowerCase()));
    taken.add(next);
  }
  assert.notEqual(newId(['aBcDeF']).toLowerCase(), 'abcdef');
});

test('every engine node id is SQL-identifier safe (the Engine builds unquoted aliases from ids)', () => {
  const t = table('orders', newId());
  const f: CanvasNode = {
    ...createNode('Filter', { x: 0, y: 0 }, [t.Id]),
    Conditions: [
      { FilterColumnIndex: 3, Operator: 'DoesNotEqual', FilterCompareColumnIndex: null, FilterValue1: 'Cancelled', CaseSensitive: false },
      { FilterColumnIndex: 4, Operator: 'GreaterThan', FilterCompareColumnIndex: null, FilterValue1: '0', CaseSensitive: false },
    ],
  };
  // Legacy reports used GUIDs; the Engine replaces "-" so those stay valid too.
  const legacy = table('customers', '0f8fad5b-d9cb-469f-a165-70867728950e');
  for (const n of toEngineNodes([t, f, legacy])) {
    assert.match(`node_${n.Id.replace(/-/g, '_')}`, /^[A-Za-z_][A-Za-z0-9_]*$/, n.Id);
  }
});
