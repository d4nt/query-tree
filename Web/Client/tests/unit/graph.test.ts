// Unit tests for the client model of the Engine JSON contract (src/lib/graph.ts).
// Run with `npm test` (Node's built-in runner; Node strips the TypeScript types).
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  AGG,
  AGG_FUNCTIONS,
  GROUP_BY,
  OPERATORS,
  PALETTE,
  chartSpec,
  computeColumns,
  connect,
  createNode,
  describeNode,
  disconnect,
  fromEngineNodes,
  initialInputs,
  insertRelated,
  isChart,
  JOIN_TYPES,
  joinUsesColumns,
  moveColumns,
  outputMove,
  relationshipsOf,
  removeNode,
  newId,
  operatorMeta,
  operatorsFor,
  parseDefinition,
  serializeDefinition,
  SCHEMA_VERSION,
  suggestJoin,
  toEngineNodes,
  upstreamOf,
  validateNodes,
  aggNeedsNumber,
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

test('a cross join needs no match columns: column flow, validation and summary', () => {
  assert.ok(JOIN_TYPES.some((j) => j.value === 'Cross'), 'the builder offers Cross');
  const cross: CanvasNode = { ...createNode('Join', { x: 0, y: 0 }, ['o', 'c']), Id: 'j', JoinType: 'Cross' };
  assert.equal(cross.Table1Column, '');
  assert.equal(joinUsesColumns(cross), false);
  assert.equal(joinUsesColumns({ JoinType: 'Inner' }), true);
  assert.equal(joinUsesColumns({}), true, 'no JoinType = the Engine default, Inner');

  const nodes: CanvasNode[] = [table('orders', 'o'), table('customers', 'c'), cross];
  const cols = computeColumns(nodes, tables);
  // Every column of both inputs, first input first, as the Engine's select list.
  assert.deepEqual(cols.get('j')!.map((c) => c.name), [...tables[0].columns, ...tables[1].columns].map((c) => c.name));
  assert.deepEqual(validateNodes(nodes, tables), []);
  assert.equal(describeNode(cross, cols, nodes).sub, 'Every combination of rows');

  // Stale columns from a legacy report, or kept from before switching to Cross, are ignored...
  const stale = { ...cross, Table1Column: 'gone', Table2Column: 'also_gone' };
  assert.deepEqual(validateNodes([nodes[0], nodes[1], stale], tables), []);
  // ...but the same join as Inner must name columns that exist.
  assert.match(validateNodes([nodes[0], nodes[1], { ...stale, JoinType: 'Inner' }], tables)[0].message, /no longer exists/);
  assert.match(validateNodes([nodes[0], nodes[1], { ...cross, JoinType: 'Inner' }], tables)[0].message, /Choose the columns/);
  // A cross join still needs both inputs.
  assert.match(validateNodes([nodes[0], { ...cross, Inputs: ['o', ''] }], tables)[0].message, /two inputs/);
});

test('connect does not pre-fill match columns for a cross join', () => {
  const nodes: CanvasNode[] = [table('orders', 'o'), table('customers', 'c'), { ...createNode('Join', { x: 0, y: 0 }, ['o']), Id: 'j', JoinType: 'Cross' }];
  const joined = connect(nodes, 'c', 'j', 1, tables).find((n) => n.Id === 'j')!;
  assert.deepEqual(joined.Inputs, ['o', 'c']);
  assert.equal(joined.Table1Column, '');
  assert.equal(joined.Table2Column, '');
});

test('a legacy cross join report keeps its shape through the canvas model', () => {
  // The old jQuery builder saved Cross with its (unused) column dropdowns' values.
  const legacy: NodeDef[] = [
    { Id: 'a', Type: 'Data Table', Table: 'orders', Top: 0, Left: 0 },
    { Id: 'b', Type: 'Data Table', Table: 'customers', Top: 200, Left: 0 },
    { Id: 'j', Type: 'Join', Inputs: ['a', 'b'], JoinType: 'Cross', Table1Column: 'customer_id', Table2Column: 'customer_id', Top: 100, Left: 250 },
  ];
  const nodes = fromEngineNodes(legacy);
  assert.deepEqual(validateNodes(nodes, tables), []);
  assert.equal(computeColumns(nodes, tables).get('j')!.length, 7);
  const back = toEngineNodes(nodes).find((n) => n.Id === 'j')!;
  assert.equal(back.JoinType, 'Cross');
  assert.deepEqual(back.Inputs, ['a', 'b']);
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

test('definitions are saved with the current SchemaVersion first, and unversioned ones still parse', () => {
  const raw = serializeDefinition([table('orders', 'o')], 'o', { Builder: 'visual' });
  assert.equal(SCHEMA_VERSION, 1);
  assert.deepEqual(Object.keys(JSON.parse(raw)), ['SchemaVersion', 'Builder', 'Nodes', 'SelectedNodeId']);
  assert.equal(parseDefinition(raw)!.SchemaVersion, SCHEMA_VERSION);
  // an extra key can't override the version
  assert.equal(JSON.parse(serializeDefinition([table('orders', 'o')], 'o', { SchemaVersion: 99 })).SchemaVersion, SCHEMA_VERSION);

  // a report saved by the legacy jQuery builder (no SchemaVersion, legacy snapshot keys)
  const legacy = parseDefinition(
    '{"Nodes":[{"Id":"3f2504e0-4f89-11d3-9a0c-0305e82c3301","Type":"Data Table","Table":"orders","Name":"orders","Top":30,"Left":30,"Columns":[],"ColumnTypes":[]}],"SelectedNodeId":"3f2504e0-4f89-11d3-9a0c-0305e82c3301"}',
  )!;
  assert.equal(legacy.SchemaVersion, undefined);
  assert.equal(legacy.Nodes[0].Table, 'orders');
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

// ------------------------------------------------------------------ editing operations

test('new nodes: a Join always has two slots, sources have no inputs', () => {
  assert.deepEqual(initialInputs('Join'), ['', '']);
  assert.deepEqual(initialInputs('Join', 'a'), ['a', '']);
  assert.deepEqual(initialInputs('Filter', 'a'), ['a']);
  assert.deepEqual(initialInputs('Filter'), []);
  assert.deepEqual(initialInputs('Data Table', 'a'), []);
});

test('connect fills the chosen Join slot and pre-fills its match columns from the foreign key', () => {
  let nodes: CanvasNode[] = [table('orders', 'o'), table('customers', 'c'), { ...createNode('Join', { x: 0, y: 0 }, ['', '']), Id: 'j' }];
  nodes = connect(nodes, 'c', 'j', 1, tables);
  assert.deepEqual(nodes[2].Inputs, ['', 'c']);
  nodes = connect(nodes, 'o', 'j', 0, tables);
  assert.deepEqual(nodes[2].Inputs, ['o', 'c']);
  assert.equal(nodes[2].Table1Column, 'customer_id');
  assert.equal(nodes[2].Table2Column, 'customer_id');
});

test('connect: Append collects inputs, others replace theirs, loops are refused', () => {
  let nodes: CanvasNode[] = [
    table('orders', 'a'),
    table('orders', 'b'),
    { ...createNode('Append', { x: 0, y: 0 }), Id: 'p', Inputs: [] },
    { ...createNode('Sort', { x: 0, y: 0 }), Id: 's', Inputs: ['a'] },
  ];
  nodes = connect(connect(connect(nodes, 'a', 'p', 0, tables), 'b', 'p', 0, tables), 'a', 'p', 0, tables);
  assert.deepEqual(nodes[2].Inputs, ['a', 'b']);
  nodes = connect(nodes, 'p', 's', 0, tables);
  assert.deepEqual(nodes[3].Inputs, ['p']);
  assert.equal(connect(nodes, 's', 'p', 0, tables), nodes);
  assert.equal(connect(nodes, 's', 's', 0, tables), nodes);
});

test('disconnect and removeNode keep the other side of a Join in place', () => {
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    table('customers', 'c'),
    { ...createNode('Join', { x: 0, y: 0 }), Id: 'j', Inputs: ['o', 'c'] },
    { ...createNode('Sort', { x: 0, y: 0 }), Id: 's', Inputs: ['j'] },
  ];
  assert.deepEqual(disconnect(nodes, 'j', 0)[2].Inputs, ['', 'c']);
  assert.deepEqual(disconnect(nodes, 's', 0)[3].Inputs, []);

  const without = removeNode(nodes, 'o');
  assert.deepEqual(without.map((n) => n.Id), ['c', 'j', 's']);
  assert.deepEqual(without[1].Inputs, ['', 'c']);
  assert.deepEqual(removeNode(nodes, 'j')[2].Inputs, []);
});

test('insertRelated adds the related table and a Join, and rewires what consumed the original', () => {
  const nodes: CanvasNode[] = [table('orders', 'o'), { ...createNode('Sort', { x: 0, y: 0 }), Id: 's', Inputs: ['o'] }];
  const rel = relationshipsOf('orders', tables).parents[0];
  const added = insertRelated(nodes, 'o', rel, 'parent')!;
  assert.equal(added.table.Table, 'customers');
  assert.deepEqual(added.join.Inputs, ['o', added.table.Id]);
  assert.equal(added.join.Table1Column, 'customer_id');
  assert.equal(added.join.Table2Column, 'customer_id');
  assert.deepEqual(added.nodes.find((n) => n.Id === 's')!.Inputs, [added.join.Id]);
  assert.equal(new Set(added.nodes.map((n) => n.Id.toLowerCase())).size, 4);
  assert.equal(insertRelated(nodes, 'missing', rel, 'parent'), null);
});

test('summarise output names follow the engine: month / year groups, aggregate labels, count', () => {
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    {
      ...createNode('Summarize', { x: 0, y: 0 }),
      Id: 'm',
      Inputs: ['o'],
      GroupByColumnIndexes: [1, 1, 3],
      GroupByFunctions: [GROUP_BY.Month, GROUP_BY.Year, GROUP_BY.Value],
      AggFunctions: [AGG.Count, AGG.Total, AGG.Average],
      AggColumnIndexes: [0, 4, 4],
    },
  ];
  assert.deepEqual(
    computeColumns(nodes, tables).get('m')!.map((c) => c.name),
    ['order_date Month', 'order_date Year', 'status', 'Count', 'Total total_amount', 'Average total_amount']
  );
});

test('median is offered, is the Engine enum value 6, needs a number column and is named like the engine', () => {
  assert.equal(AGG.Median, '6');
  const median = AGG_FUNCTIONS.find((a) => a.value === AGG.Median);
  assert.ok(median, 'Median is in the calculation list');
  assert.equal(median.short, 'Median');
  assert.equal(median.needsColumn, true);
  assert.ok(aggNeedsNumber(AGG.Median));
  assert.ok(aggNeedsNumber(AGG.Total) && aggNeedsNumber(AGG.Average));
  assert.ok(!aggNeedsNumber(AGG.Count) && !aggNeedsNumber(AGG.Minimum) && !aggNeedsNumber(AGG.Maximum));

  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    {
      ...createNode('Summarize', { x: 0, y: 0 }),
      Id: 'm',
      Inputs: ['o'],
      GroupByColumnIndexes: [3],
      GroupByFunctions: [GROUP_BY.Value],
      AggFunctions: [AGG.Median, AGG.Count, AGG.Median],
      AggColumnIndexes: [4, 0, 2],
    },
  ];
  const cols = computeColumns(nodes, tables).get('m')!;
  // Engine: SummarizeNode.GetAggFunctionUIText ("Median " + column), type double.
  assert.deepEqual(cols.map((c) => c.name), ['status', 'Median total_amount', 'Count', 'Median order_id']);
  assert.deepEqual(cols.map((c) => c.type), ['text', 'double', 'double', 'double']);
  assert.deepEqual(validateNodes(nodes, tables), []);
  assert.deepEqual(toEngineNodes(nodes).find((n) => n.Id === 'm')!.AggFunctions, ['6', '1', '6']);
});

test('a median of a non-number column is flagged (the Engine refuses it)', () => {
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    { ...createNode('Summarize', { x: 0, y: 0 }), Id: 'm', Inputs: ['o'], GroupByColumnIndexes: [], GroupByFunctions: [], AggFunctions: [AGG.Median], AggColumnIndexes: [3] },
  ];
  assert.deepEqual(validateNodes(nodes, tables), [{ nodeId: 'm', message: 'Median needs a column of numbers.' }]);

  const dates = nodes.map((n) => (n.Id === 'm' ? { ...n, AggColumnIndexes: [1] } : n));
  assert.deepEqual(validateNodes(dates, tables).map((i) => i.message), ['Median needs a column of numbers.']);

  const minimum = nodes.map((n) => (n.Id === 'm' ? { ...n, AggFunctions: [AGG.Minimum] } : n));
  assert.deepEqual(validateNodes(minimum, tables), [], 'minimum of text is fine');
});

test('legacy numeric Extract enum values are mapped to names', () => {
  const [n] = fromEngineNodes([{ Id: 'x', Type: 'Extract', Inputs: [], StartType: '3', EndType: '5' } as NodeDef]);
  assert.equal(n.StartType, 'OnFirstOccurrenceOf');
  assert.equal(n.EndType, 'AfterNextOccurrenceOf');
});

// ------------------------------------------------------------------ column moves
// orders columns: 0 customer_id, 1 order_date, 2 order_id, 3 status, 4 total_amount

/** Applies an edit to one node the way the builder does: patch it, then move what's downstream. */
function edit(nodes: CanvasNode[], id: string, patch: Partial<CanvasNode>): CanvasNode[] {
  const before = nodes.find((n) => n.Id === id)!;
  const after = { ...before, ...patch };
  const next = nodes.map((n) => (n.Id === id ? after : n));
  const move = outputMove(before, after);
  return move ? moveColumns(next, id, move, computeColumns(nodes, tables)) : next;
}
const byId = (nodes: CanvasNode[], id: string) => nodes.find((n) => n.Id === id)!;
const cond = (col: number, value = '100') => ({ FilterColumnIndex: col, Operator: 'GreaterThan', FilterCompareColumnIndex: null, FilterValue1: value, CaseSensitive: false });

test('ticking a Select column keeps the filter after it on the same column', () => {
  // Select keeps order_id, total_amount; the Filter is total_amount > 100 (its input position 1).
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    { ...createNode('Select', { x: 0, y: 0 }, ['o']), Id: 'sel', IncludedColumnIndexes: [2, 4], ColumnAliases: [null, 'Amount'] },
    { ...createNode('Filter', { x: 0, y: 0 }, ['sel']), Id: 'f', Conditions: [cond(1)] },
  ];
  // Tick status (3): the Select now outputs order_id, status, Amount.
  const next = edit(nodes, 'sel', { IncludedColumnIndexes: [2, 3, 4], ColumnAliases: [null, null, 'Amount'] });

  const f = byId(next, 'f');
  assert.equal(f.Conditions![0].FilterColumnIndex, 2);
  assert.equal(computeColumns(next, tables).get('sel')![f.Conditions![0].FilterColumnIndex!].name, 'Amount');
});

test('unticking a column clears references to it and shifts the rest, through Filter and Sort', () => {
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    { ...createNode('Select', { x: 0, y: 0 }, ['o']), Id: 'sel', IncludedColumnIndexes: [1, 3, 4], ColumnAliases: [null, null, null] },
    { ...createNode('Filter', { x: 0, y: 0 }, ['sel']), Id: 'f', Conditions: [cond(1, 'open'), cond(2)] },
    { ...createNode('Sort', { x: 0, y: 0 }, ['f']), Id: 's', SortColumns: ['total_amount'], SortDirections: [true] },
    { ...createNode('Summarize', { x: 0, y: 0 }, ['s']), Id: 'sum', GroupByColumnIndexes: [1, 0], GroupByFunctions: [GROUP_BY.Value, GROUP_BY.Month], AggFunctions: [AGG.Count, AGG.Total], AggColumnIndexes: [0, 2] },
  ];
  // Untick status (output position 1): total_amount moves from 2 to 1.
  const next = edit(nodes, 'sel', { IncludedColumnIndexes: [1, 4], ColumnAliases: [null, null] });

  assert.deepEqual(byId(next, 'f').Conditions!.map((c) => c.FilterColumnIndex), [null, 1]);
  const sum = byId(next, 'sum');
  // The group on status is gone with its function; order_date stays; the Total follows total_amount.
  assert.deepEqual(sum.GroupByColumnIndexes, [0]);
  assert.deepEqual(sum.GroupByFunctions, [GROUP_BY.Month]);
  assert.deepEqual(sum.AggFunctions, [AGG.Count, AGG.Total]);
  assert.deepEqual(sum.AggColumnIndexes, [0, 1]);
  assert.ok(validateNodes(next, tables).some((i) => i.nodeId === 'f'), 'the cleared condition is flagged');
});

test('a move carries through a Join (either side) and an Extract into a chart', () => {
  const nodes: CanvasNode[] = [
    table('customers', 'c'),
    table('orders', 'o'),
    { ...createNode('Select', { x: 0, y: 0 }, ['o']), Id: 'sel', IncludedColumnIndexes: [0, 4], ColumnAliases: [null, null] },
    // customers (2 columns) on the left, the Select on the right: total_amount is Join position 3.
    { ...createNode('Join', { x: 0, y: 0 }, ['c', 'sel']), Id: 'j', Table1Column: 'customer_id', Table2Column: 'customer_id' },
    { ...createNode('Extract', { x: 0, y: 0 }, ['j']), Id: 'x', InputColumnIndex: 1, ResultColumnName: 'Initial' },
    { ...createNode('Bar Chart', { x: 0, y: 0 }, ['x']), Id: 'chart', HorizontalAxis: 'Initial', DataSeriesColumnIndexes: [3] },
  ];
  // Tick order_date (1) on the right side: total_amount moves to Join position 4.
  const next = edit(nodes, 'sel', { IncludedColumnIndexes: [0, 1, 4], ColumnAliases: [null, null, null] });

  assert.equal(byId(next, 'x').InputColumnIndex, 1, 'left-side columns keep their place');
  assert.deepEqual(byId(next, 'chart').DataSeriesColumnIndexes, [4]);
  assert.equal(computeColumns(next, tables).get('x')![4].name, 'total_amount');
});

test('removing a Summarise group moves the calculations after it; in-place edits move nothing', () => {
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    { ...createNode('Summarize', { x: 0, y: 0 }, ['o']), Id: 'sum', GroupByColumnIndexes: [3, 1], GroupByFunctions: [GROUP_BY.Value, GROUP_BY.Year], AggFunctions: [AGG.Count, AGG.Total], AggColumnIndexes: [0, 4] },
    // output: status, Year(order_date), Count, Total total_amount -> filter on the Total (3)
    { ...createNode('Filter', { x: 0, y: 0 }, ['sum']), Id: 'f', Conditions: [cond(3)] },
  ];
  const removed = edit(nodes, 'sum', { GroupByColumnIndexes: [1], GroupByFunctions: [GROUP_BY.Year] });
  assert.equal(byId(removed, 'f').Conditions![0].FilterColumnIndex, 2);

  // Changing which column a group uses keeps the count, so downstream positions stay put.
  const sum = byId(nodes, 'sum');
  assert.equal(outputMove(sum, { ...sum, GroupByColumnIndexes: [2, 1] }), null);
  assert.equal(outputMove(sum, { ...sum, Name: 'Renamed' }), null);
});

test('every engine FilterOperator is offered, so saved filters keep their operator', () => {
  // Engine/FilterNode.cs FilterOperator, in enum order.
  const engine = [
    'EqualTo', 'DoesNotEqual', 'GreaterThan', 'GreaterThanOrEqualTo', 'LessThan', 'LessThanOrEqualTo',
    'StartsWith', 'EndsWith', 'Contains', 'DoesNotContain', 'IsEmpty', 'IsNotEmpty',
    'Last24Hours', 'Next24Hours', 'Last7Days', 'Next7Days', 'ThisMonth', 'NextMonth', 'LastMonth',
    'Last90Days', 'Next90Days', 'LastNDays', 'NextNDays',
  ];
  assert.deepEqual([...OPERATORS.map((o) => o.value)].sort(), [...engine].sort());
  for (const op of engine) assert.equal(operatorMeta(op).value, op);
  const next24 = operatorMeta('Next24Hours');
  assert.equal(next24.label, 'in the next 24 hours');
  assert.equal(next24.needs, 'none');
  assert.equal(next24.dateOnly, true);
});

test('time-of-day columns get the comparisons but not the relative dates', () => {
  const values = (type: string, selected?: string) => operatorsFor(type, selected).map((o) => o.value);
  const comparisons = ['EqualTo', 'DoesNotEqual', 'GreaterThan', 'GreaterThanOrEqualTo', 'LessThan', 'LessThanOrEqualTo', 'IsEmpty', 'IsNotEmpty'];
  const relative = OPERATORS.filter((o) => o.dateOnly).map((o) => o.value);
  assert.equal(relative.length, 11);

  for (const type of ['time', 'TIME', 'time without time zone']) assert.deepEqual(values(type), comparisons, type);
  for (const type of ['date', 'datetime2', 'timestamp without time zone', 'TIMESTAMP_NTZ']) assert.deepEqual(values(type), [...comparisons, ...relative], type);
  assert.deepEqual(values('int'), comparisons);
  assert.ok(values('varchar').includes('Contains') && !values('varchar').includes('Last7Days'));
});

test('a saved filter keeps showing an operator its column type is no longer offered', () => {
  const offered = operatorsFor('time', 'Last7Days').filter((o) => o.dateOnly).map((o) => o.value);
  assert.deepEqual(offered, ['Last7Days']);
  assert.ok(operatorsFor('int', 'Contains').some((o) => o.value === 'Contains'));
});

// ------------------------------------------------------------------ area and scatter charts

/** Position of a column of orders. */
const orderCol = (name: string) => tables.find((t) => t.displayName === 'orders')!.columns.findIndex((c) => c.name === name);

function chart(type: 'Area Chart' | 'Scatter Chart' | 'Box Plot', patch: Partial<CanvasNode>): CanvasNode[] {
  return [table('orders', 'o'), { ...createNode(type, { x: 0, y: 0 }, ['o']), Id: 'chart', ...patch }];
}
const chartIssues = (nodes: CanvasNode[]) => validateNodes(nodes, tables).filter((i) => i.nodeId === 'chart').map((i) => i.message);

test('area and scatter charts are offered as charts, with their default settings', () => {
  const charts = PALETTE.find((g) => g.group === 'Charts')!.types;
  assert.ok(charts.includes('Area Chart') && charts.includes('Scatter Chart'));
  assert.ok(charts.every(isChart));
  assert.equal(createNode('Area Chart', { x: 0, y: 0 }).Stacked, true);
  assert.equal(createNode('Scatter Chart', { x: 0, y: 0 }).ColorColumnIndex, null);
});

test('column flow: axis, values, then a scatter chart\'s colour column', () => {
  const amount = orderCol('total_amount');
  const names = (nodes: CanvasNode[]) => computeColumns(nodes, tables).get('chart')!.map((c) => c.name);

  assert.deepEqual(names(chart('Area Chart', { HorizontalAxis: 'order_date', DataSeriesColumnIndexes: [amount] })), ['order_date', 'total_amount']);
  const scatter = { HorizontalAxis: 'customer_id', DataSeriesColumnIndexes: [amount] };
  assert.deepEqual(names(chart('Scatter Chart', scatter)), ['customer_id', 'total_amount']);
  assert.deepEqual(names(chart('Scatter Chart', { ...scatter, ColorColumnIndex: orderCol('status') })), ['customer_id', 'total_amount', 'status']);
  assert.deepEqual(names(chart('Scatter Chart', { ...scatter, ColorColumnIndex: 99 })), ['customer_id', 'total_amount']);
});

test('area and scatter charts validate their columns', () => {
  const amount = orderCol('total_amount');
  const status = orderCol('status');

  assert.deepEqual(chartIssues(chart('Area Chart', { HorizontalAxis: 'order_date', DataSeriesColumnIndexes: [amount] })), []);
  assert.deepEqual(chartIssues(chart('Area Chart', {})), ['Choose the horizontal axis column.', 'Choose at least one value to plot.']);
  assert.deepEqual(chartIssues(chart('Area Chart', { HorizontalAxis: 'order_date', DataSeriesColumnIndexes: [status] })), ['The values to plot need to be columns of numbers.']);
  assert.deepEqual(chartIssues(chart('Area Chart', { HorizontalAxis: 'order_date', DataSeriesColumnIndexes: [99] })), ['A plotted column no longer exists.']);

  const scatter = { HorizontalAxis: 'customer_id', DataSeriesColumnIndexes: [amount] };
  assert.deepEqual(chartIssues(chart('Scatter Chart', scatter)), []);
  assert.deepEqual(chartIssues(chart('Scatter Chart', { ...scatter, ColorColumnIndex: status })), []);
  assert.deepEqual(chartIssues(chart('Scatter Chart', { ...scatter, HorizontalAxis: 'status' })), ['The horizontal axis needs a column of numbers.']);
  assert.deepEqual(chartIssues(chart('Scatter Chart', { ...scatter, ColorColumnIndex: 99 })), ['The colour column no longer exists.']);
});

test('a scatter chart\'s colour column follows its column, and is cleared with it', () => {
  const nodes: CanvasNode[] = [
    table('orders', 'o'),
    { ...createNode('Select', { x: 0, y: 0 }, ['o']), Id: 'sel', IncludedColumnIndexes: [0, 4, 3], ColumnAliases: [null, null, null] },
    { ...createNode('Scatter Chart', { x: 0, y: 0 }, ['sel']), Id: 'chart', HorizontalAxis: 'customer_id', DataSeriesColumnIndexes: [1], ColorColumnIndex: 2 },
  ];
  const moved = byId(edit(nodes, 'sel', { IncludedColumnIndexes: [0, 1, 4, 3], ColumnAliases: [null, null, null, null] }), 'chart');
  assert.deepEqual([moved.DataSeriesColumnIndexes, moved.ColorColumnIndex], [[2], 3]);
  const gone = byId(edit(nodes, 'sel', { IncludedColumnIndexes: [0, 4], ColumnAliases: [null, null] }), 'chart');
  assert.deepEqual([gone.DataSeriesColumnIndexes, gone.ColorColumnIndex], [[1], null]);
});

test('chart settings survive saving, and tell the chart view how to draw', () => {
  const saved = (nodes: CanvasNode[]) => fromEngineNodes(parseDefinition(serializeDefinition(nodes, 'chart'))!.Nodes).find((n) => n.Id === 'chart')!;

  const area = saved(chart('Area Chart', { HorizontalAxis: 'order_date', DataSeriesColumnIndexes: [4], Stacked: false }));
  assert.deepEqual(chartSpec(area), { type: 'Area Chart', stacked: false, colorColumn: null });
  assert.equal(chartSpec({ ...area, Stacked: true })!.stacked, true);

  const scatter = saved(chart('Scatter Chart', { HorizontalAxis: 'customer_id', DataSeriesColumnIndexes: [4, 0], ColorColumnIndex: 3 }));
  assert.deepEqual(chartSpec(scatter), { type: 'Scatter Chart', stacked: false, colorColumn: 3 });
  assert.equal(chartSpec({ ...scatter, ColorColumnIndex: null })!.colorColumn, null);

  assert.equal(chartSpec(table('orders', 'o')), null);
  assert.equal(chartSpec(undefined), null);
});

test('a box plot returns its group and the five numbers, named as the Engine names them', () => {
  assert.ok(PALETTE.find((g) => g.group === 'Charts')!.types.includes('Box Plot') && isChart('Box Plot'));
  const flow = (patch: Partial<CanvasNode>) => computeColumns(chart('Box Plot', patch), tables).get('chart')!;

  const box = flow({ HorizontalAxis: 'status', DataSeriesColumnIndexes: [orderCol('total_amount')] });
  assert.deepEqual(box.map((c) => c.name), ['status', 'Minimum total_amount', 'Lower quartile total_amount', 'Median total_amount', 'Upper quartile total_amount', 'Maximum total_amount']);
  assert.equal(box[0].type, tables.find((t) => t.displayName === 'orders')!.columns[orderCol('status')].dataType);
  assert.ok(box.slice(1).every((c) => c.type === 'double'));
  assert.deepEqual(flow({ HorizontalAxis: 'gone', DataSeriesColumnIndexes: [99] }), []);
});

test('a box plot validates its group and values', () => {
  const box = { HorizontalAxis: 'status', DataSeriesColumnIndexes: [orderCol('total_amount')] };
  assert.deepEqual(chartIssues(chart('Box Plot', box)), []);
  assert.deepEqual(chartIssues(chart('Box Plot', {})), ['Choose the column to group by.', 'Choose the values to summarise.']);
  assert.deepEqual(chartIssues(chart('Box Plot', { ...box, HorizontalAxis: 'gone' })), ['Choose the column to group by.']);
  assert.deepEqual(chartIssues(chart('Box Plot', { ...box, DataSeriesColumnIndexes: [99] })), ['The column of values no longer exists.']);
  assert.deepEqual(chartIssues(chart('Box Plot', { ...box, DataSeriesColumnIndexes: [orderCol('status')] })), ['A box plot needs a column of numbers.']);
});

test('a box plot survives saving, and its values follow their column', () => {
  const nodes = chart('Box Plot', { HorizontalAxis: 'status', DataSeriesColumnIndexes: [4] });
  const saved = fromEngineNodes(parseDefinition(serializeDefinition(nodes, 'chart'))!.Nodes).find((n) => n.Id === 'chart')!;
  assert.deepEqual([saved.Type, saved.HorizontalAxis, saved.DataSeriesColumnIndexes], ['Box Plot', 'status', [4]]);
  assert.deepEqual(chartSpec(saved), { type: 'Box Plot', stacked: false, colorColumn: null });

  const viaSelect: CanvasNode[] = [
    table('orders', 'o'),
    { ...createNode('Select', { x: 0, y: 0 }, ['o']), Id: 'sel', IncludedColumnIndexes: [3, 4], ColumnAliases: [null, null] },
    { ...createNode('Box Plot', { x: 0, y: 0 }, ['sel']), Id: 'chart', HorizontalAxis: 'status', DataSeriesColumnIndexes: [1] },
  ];
  const moved = byId(edit(viaSelect, 'sel', { IncludedColumnIndexes: [3, 0, 4], ColumnAliases: [null, null, null] }), 'chart');
  assert.deepEqual(moved.DataSeriesColumnIndexes, [2]);
});
