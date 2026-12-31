// Client model of the report node graph and its Engine JSON contract (Engine/*.cs).
//
// Two layers:
//  - Engine nodes (NodeDef): exactly what the server stores and the Engine parses.
//  - Canvas nodes (CanvasNode): what the builders edit. Identical to engine nodes except a
//    Filter can hold several conditions ("rows must match all"). On save a multi-condition
//    Filter becomes a chain of single-condition engine Filter nodes; the last link keeps
//    the canvas node's Id so downstream inputs and SelectedNodeId stay valid, and the
//    earlier links carry `Group` so the chain folds back into one node on load. The
//    legacy builder simply shows the chain as consecutive Filter nodes.
//
// Column flow mirrors each Engine node's GetColumns()/GetColumnTypes(), so the builders
// can offer column pickers without a server round-trip. Index-based settings (Filter,
// Select, Summarize, Extract, chart series) refer to positions in the input's columns —
// exactly as the Engine does.

import type { NodeDef, NodeType, QueryDefinition, Table } from './types';
// '.ts' so the node:test unit tests (type stripping, no bundler) can load it too.
import { isDateType, isNumericType, isTimeOfDayType } from './util.ts';

// ------------------------------------------------------------------ ids

const BASE58 = '123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz';

/**
 * A short node id: 6 base58 characters (~38 billion values).
 *
 * The Engine puts node ids into *unquoted* SQL aliases (`node_<id>`, `table_<id>`), so ids
 * must be identifier-safe (base58 is alphanumeric), and must stay distinct after the case
 * folding PostgreSQL (and case-insensitive SQL Server collations) apply to unquoted
 * identifiers — hence the case-insensitive check against `taken`. Ids are opaque to the
 * Engine: reports saved with the old GUID ids keep working unchanged.
 */
export function newId(taken: Iterable<string> = []): string {
  const used = new Set([...taken].map((t) => t.toLowerCase()));
  const bytes = new Uint8Array(6);
  for (;;) {
    crypto.getRandomValues(bytes);
    let id = '';
    // 256 % 58 bias is negligible for ids.
    for (const b of bytes) id += BASE58[b % 58];
    if (!used.has(id.toLowerCase())) return id;
  }
}

// ------------------------------------------------------------------ metadata

export interface NodeMeta {
  label: string;
  /** CSS class for the type chip (nt-*). */
  chip: string;
  /** Palette dot colour. */
  dot: string;
  /** Number of input ports: 0 (source), 1, 2 (join) or 'many' (append). */
  inputs: 0 | 1 | 2 | 'many';
  hint: string;
}

export const NODE_META: Record<NodeType, NodeMeta> = {
  'Data Table': { label: 'Data table', chip: 'nt-table', dot: '#0369a1', inputs: 0, hint: 'Start from a table in the database.' },
  Append: { label: 'Append (stack)', chip: 'nt-append', dot: '#7c3aed', inputs: 'many', hint: 'Stack rows from several inputs (UNION ALL).' },
  Join: { label: 'Join', chip: 'nt-join', dot: '#7c3aed', inputs: 2, hint: 'Combine two inputs on matching columns.' },
  Filter: { label: 'Filter', chip: 'nt-filter', dot: '#b45309', inputs: 1, hint: 'Keep only rows that match conditions.' },
  Select: { label: 'Select columns', chip: 'nt-select', dot: '#15803d', inputs: 1, hint: 'Choose, order and rename columns.' },
  Sort: { label: 'Sort', chip: 'nt-sort', dot: '#dc2626', inputs: 1, hint: 'Order rows by one or more columns.' },
  Summarize: { label: 'Summarise', chip: 'nt-sum', dot: '#4f46e5', inputs: 1, hint: 'Group rows and calculate totals, counts…' },
  Extract: { label: 'Extract value', chip: 'nt-extract', dot: '#0ea5e9', inputs: 1, hint: 'Pull part of a text value into a new column.' },
  'Bar Chart': { label: 'Bar chart', chip: 'nt-chart', dot: '#db2777', inputs: 1, hint: 'Show the results as bars.' },
  'Line Chart': { label: 'Line chart', chip: 'nt-chart', dot: '#db2777', inputs: 1, hint: 'Show the results as a line over an axis.' },
  'Pie Chart': { label: 'Pie chart', chip: 'nt-chart', dot: '#db2777', inputs: 1, hint: 'Show shares of a total.' },
  'Area Chart': { label: 'Area chart', chip: 'nt-chart', dot: '#db2777', inputs: 1, hint: 'Show the results as filled lines, stacked or overlapping.' },
  'Scatter Chart': { label: 'Scatter chart', chip: 'nt-chart', dot: '#db2777', inputs: 1, hint: 'Plot numbers against each other as points.' },
  'Box Plot': { label: 'Box plot', chip: 'nt-chart', dot: '#db2777', inputs: 1, hint: 'Show how the numbers in each group are spread out.' },
};

const CHART_TYPES: NodeType[] = ['Bar Chart', 'Line Chart', 'Area Chart', 'Scatter Chart', 'Box Plot', 'Pie Chart'];

/** The columns a box plot calculates after its axis, as the Engine names them (Engine/BoxPlotNode.cs). */
const BOX_PLOT_CALCULATIONS = ['Minimum', 'Lower quartile', 'Median', 'Upper quartile', 'Maximum'];

export const PALETTE: { group: string; types: NodeType[] }[] = [
  { group: 'Starting points', types: ['Data Table', 'Append'] },
  { group: 'Transform', types: ['Join', 'Filter', 'Select', 'Sort', 'Summarize', 'Extract'] },
  { group: 'Charts', types: CHART_TYPES },
];

export function isChart(type: NodeType): boolean {
  return CHART_TYPES.includes(type);
}

/** What ChartView needs to know about a chart node besides its results. */
export interface ChartSpec {
  type: NodeType;
  /** Area chart: stack the series. */
  stacked: boolean;
  /** Scatter chart: position of the colour column in the results (the last one), or null. */
  colorColumn: number | null;
}

export function chartSpec(n: NodeDef | undefined): ChartSpec | null {
  if (!n || !isChart(n.Type)) return null;
  const colored = n.Type === 'Scatter Chart' && n.ColorColumnIndex != null;
  return {
    type: n.Type,
    stacked: n.Type === 'Area Chart' && !!n.Stacked,
    colorColumn: colored ? 1 + (n.DataSeriesColumnIndexes ?? []).length : null,
  };
}

function maxInputs(type: NodeType): number {
  const n = NODE_META[type].inputs;
  return n === 'many' ? Infinity : n;
}

// ------------------------------------------------------------------ filter operators

export interface OperatorMeta {
  value: string;
  label: string;
  symbol: string;
  /** What the value box holds: a literal/column, a number of days, or nothing. */
  needs: 'value' | 'days' | 'none';
  /** Relative to today or now: only offered for columns that hold a date (not a time of day). */
  dateOnly?: boolean;
  textOnly?: boolean;
}

export const OPERATORS: OperatorMeta[] = [
  { value: 'EqualTo', label: 'is', symbol: '=', needs: 'value' },
  { value: 'DoesNotEqual', label: 'is not', symbol: '≠', needs: 'value' },
  { value: 'GreaterThan', label: 'is greater than / after', symbol: '>', needs: 'value' },
  { value: 'GreaterThanOrEqualTo', label: 'is at least / on or after', symbol: '≥', needs: 'value' },
  { value: 'LessThan', label: 'is less than / before', symbol: '<', needs: 'value' },
  { value: 'LessThanOrEqualTo', label: 'is at most / on or before', symbol: '≤', needs: 'value' },
  { value: 'Contains', label: 'contains', symbol: '∋', needs: 'value', textOnly: true },
  { value: 'DoesNotContain', label: 'does not contain', symbol: '∌', needs: 'value', textOnly: true },
  { value: 'StartsWith', label: 'starts with', symbol: 'starts', needs: 'value', textOnly: true },
  { value: 'EndsWith', label: 'ends with', symbol: 'ends', needs: 'value', textOnly: true },
  { value: 'IsEmpty', label: 'is empty', symbol: 'is empty', needs: 'none' },
  { value: 'IsNotEmpty', label: 'is not empty', symbol: 'is not empty', needs: 'none' },
  { value: 'Last24Hours', label: 'in the last 24 hours', symbol: 'last 24h', needs: 'none', dateOnly: true },
  { value: 'Last7Days', label: 'in the last 7 days', symbol: 'last 7 days', needs: 'none', dateOnly: true },
  { value: 'Last90Days', label: 'in the last 90 days', symbol: 'last 90 days', needs: 'none', dateOnly: true },
  { value: 'LastNDays', label: 'in the last N days', symbol: 'last N days', needs: 'days', dateOnly: true },
  { value: 'ThisMonth', label: 'this month', symbol: 'this month', needs: 'none', dateOnly: true },
  { value: 'LastMonth', label: 'last month', symbol: 'last month', needs: 'none', dateOnly: true },
  { value: 'NextMonth', label: 'next month', symbol: 'next month', needs: 'none', dateOnly: true },
  { value: 'Next24Hours', label: 'in the next 24 hours', symbol: 'next 24h', needs: 'none', dateOnly: true },
  { value: 'Next7Days', label: 'in the next 7 days', symbol: 'next 7 days', needs: 'none', dateOnly: true },
  { value: 'Next90Days', label: 'in the next 90 days', symbol: 'next 90 days', needs: 'none', dateOnly: true },
  { value: 'NextNDays', label: 'in the next N days', symbol: 'next N days', needs: 'days', dateOnly: true },
];

export function operatorMeta(op: string | undefined): OperatorMeta {
  return OPERATORS.find((o) => o.value === op) ?? OPERATORS[0];
}

/** The operators to offer for a column type, plus the selected one even if it doesn't suit the type (saved filters). */
export function operatorsFor(type: string | undefined, selected?: string): OperatorMeta[] {
  const isDate = isDateType(type);
  const hasDate = isDate && !isTimeOfDayType(type);
  const isText = !isDate && !isNumericType(type);
  return OPERATORS.filter((o) => ((!o.dateOnly || hasDate) && (!o.textOnly || isText)) || o.value === selected);
}

/** Engine `AggregationFunction` values (the Engine stores enums as numeric strings). */
export const AGG = { Count: '1', Total: '2', Minimum: '3', Maximum: '4', Average: '5', Median: '6' } as const;
/** Engine `GroupByFunction` values: group on the exact value, or on its month / year. */
export const GROUP_BY = { Value: '1', Month: '2', Year: '3' } as const;

export const AGG_FUNCTIONS = [
  { value: AGG.Count, label: 'Count of rows', short: 'Count', needsColumn: false },
  { value: AGG.Total, label: 'Total (sum)', short: 'Total', needsColumn: true },
  { value: AGG.Average, label: 'Average', short: 'Average', needsColumn: true },
  { value: AGG.Median, label: 'Median (middle value)', short: 'Median', needsColumn: true },
  { value: AGG.Minimum, label: 'Minimum', short: 'Minimum', needsColumn: true },
  { value: AGG.Maximum, label: 'Maximum', short: 'Maximum', needsColumn: true },
] as const;

/** Total, average and median only make sense on numbers; count, minimum and maximum work on anything. */
export const aggNeedsNumber = (fn: string) => fn === AGG.Total || fn === AGG.Average || fn === AGG.Median;

export const GROUP_FUNCTIONS = [
  { value: GROUP_BY.Value, label: 'exact value' },
  { value: GROUP_BY.Month, label: 'month' },
  { value: GROUP_BY.Year, label: 'year' },
] as const;

/** Output column name of a Summarize group-by, as the Engine names it. */
function groupColumnName(column: string, fn: string): string {
  return fn === GROUP_BY.Month ? `${column} Month` : fn === GROUP_BY.Year ? `${column} Year` : column;
}

/** Output column name of a Summarize aggregate, as the Engine names it. */
function aggColumnName(fn: string, column: string | undefined): string {
  if (fn === AGG.Count) return 'Count';
  return `${AGG_FUNCTIONS.find((a) => a.value === fn)?.short ?? fn} ${column ?? '?'}`;
}

export const JOIN_TYPES = [
  { value: 'Inner', label: 'Inner join', help: 'Only rows that match on both sides.' },
  { value: 'LeftOuter', label: 'Left join', help: 'All rows from the first input, matched rows from the second.' },
  { value: 'RightOuter', label: 'Right join', help: 'All rows from the second input, matched rows from the first.' },
  { value: 'FullOuter', label: 'Full join', help: 'All rows from both inputs.' },
  { value: 'Cross', label: 'Cross join', help: 'Every row of the first input with every row of the second: no columns to match.' },
] as const;

/**
 * Whether a Join matches rows on a pair of columns. A cross join doesn't: the Engine emits
 * `CROSS JOIN` with no `ON`, so its Table1Column / Table2Column are unused (left as they are,
 * so switching back to another join type keeps them; legacy reports may carry stale ones).
 */
export function joinUsesColumns(n: Pick<CanvasNode, 'JoinType'>): boolean {
  return n.JoinType !== 'Cross';
}

export const EXTRACT_START = [
  { value: 'TheBeginning', label: 'the beginning', needs: 'none' },
  { value: 'SpecificPosition', label: 'character position', needs: 'position' },
  { value: 'OnFirstOccurrenceOf', label: 'the first occurrence of', needs: 'search' },
  { value: 'AfterFirstOccurrenceOf', label: 'just after the first occurrence of', needs: 'search' },
] as const;

export const EXTRACT_END = [
  { value: 'TheEnd', label: 'the end', needs: 'none' },
  { value: 'SpecificPosition', label: 'character position', needs: 'position' },
  { value: 'SpecificLength', label: 'a length of', needs: 'position' },
  { value: 'OnNextOccurrenceOf', label: 'just before the next occurrence of', needs: 'search' },
  { value: 'AfterNextOccurrenceOf', label: 'the end of the next occurrence of', needs: 'search' },
] as const;

// ------------------------------------------------------------------ canvas model

export interface FilterCondition {
  FilterColumnIndex: number | null;
  Operator: string;
  FilterCompareColumnIndex: number | null;
  FilterValue1: string;
  CaseSensitive: boolean;
}

export interface CanvasNode extends NodeDef {
  /** Filter nodes only: all conditions must match. */
  Conditions?: FilterCondition[];
}

export function emptyCondition(): FilterCondition {
  return { FilterColumnIndex: null, Operator: 'EqualTo', FilterCompareColumnIndex: null, FilterValue1: '', CaseSensitive: false };
}

export function createNode(
  type: NodeType,
  position: { x: number; y: number },
  inputs: string[] = [],
  /** Ids already in the graph (new id is unique among them, case-insensitively). */
  taken: Iterable<string> = []
): CanvasNode {
  const base: CanvasNode = { Id: newId(taken), Type: type, Name: NODE_META[type].label, Left: Math.round(position.x), Top: Math.round(position.y) };
  if (NODE_META[type].inputs !== 0) base.Inputs = inputs;

  switch (type) {
    case 'Data Table':
      return { ...base, Table: '' };
    case 'Join':
      return { ...base, JoinType: 'Inner', Table1Column: '', Table2Column: '' };
    case 'Filter':
      return { ...base, Conditions: [emptyCondition()] };
    case 'Sort':
      return { ...base, SortColumns: [], SortDirections: [] };
    case 'Select':
      return { ...base, IncludedColumnIndexes: [], ColumnAliases: [] };
    case 'Summarize':
      return { ...base, GroupByColumnIndexes: [], GroupByFunctions: [], AggFunctions: [AGG.Count], AggColumnIndexes: [0] };
    case 'Extract':
      return {
        ...base,
        InputColumnIndex: 0,
        StartType: 'TheBeginning',
        StartPosition: 1,
        StartSearch: '',
        EndType: 'TheEnd',
        EndPosition: 1,
        EndSearch: '',
        ResultColumnName: 'Extracted',
      };
    case 'Append':
      return { ...base, IncludeUniqueColumns: false };
    case 'Area Chart':
      return { ...base, HorizontalAxis: '', DataSeriesColumnIndexes: [], Stacked: true };
    case 'Scatter Chart':
      return { ...base, HorizontalAxis: '', DataSeriesColumnIndexes: [], ColorColumnIndex: null };
    default:
      return { ...base, HorizontalAxis: '', DataSeriesColumnIndexes: [] };
  }
}

// ------------------------------------------------------------------ (de)serialisation

/**
 * Engine node ids of the earlier links of a filter chain. Must be SQL-identifier-safe:
 * the Engine builds unquoted aliases from ids (only "-" is replaced).
 */
const chainId = (groupId: string, i: number) => `${groupId}_c${i}`;

interface EngineNode extends NodeDef {
  Group?: string;
}

/** Canvas nodes → engine node list (expands multi-condition filters). */
export function toEngineNodes(nodes: CanvasNode[]): NodeDef[] {
  const out: EngineNode[] = [];
  for (const n of nodes) {
    if (n.Type !== 'Filter') {
      const { Conditions: _ignored, ...rest } = n;
      out.push(rest);
      continue;
    }
    const conditions = n.Conditions && n.Conditions.length > 0 ? n.Conditions : [emptyCondition()];
    const { Conditions: _c, FilterColumnIndex: _a, Operator: _b, FilterCompareColumnIndex: _d, FilterValue1: _e, CaseSensitive: _f, ...shell } = n;
    let previous = n.Inputs ?? [];
    conditions.forEach((c, i) => {
      const last = i === conditions.length - 1;
      const id = last ? n.Id : chainId(n.Id, i);
      const engineNode: EngineNode = {
        ...shell,
        Id: id,
        Inputs: previous,
        FilterColumnIndex: c.FilterColumnIndex ?? 0,
        Operator: c.Operator,
        FilterCompareColumnIndex: c.FilterCompareColumnIndex,
        // The Engine treats a null value as "not configured", so value-less operators send "".
        FilterValue1: c.FilterCompareColumnIndex != null ? null : c.FilterValue1 ?? '',
        CaseSensitive: c.CaseSensitive,
      };
      if (!last) {
        engineNode.Group = n.Id;
        // Lay the hidden links out to the left so the legacy builder shows a tidy chain.
        engineNode.Left = (n.Left ?? 0) - 130 * (conditions.length - 1 - i);
        engineNode.Name = `${n.Name ?? 'Filter'} (${i + 1})`;
      } else if (conditions.length > 1) {
        engineNode.Group = n.Id;
      }
      out.push(engineNode);
      previous = [id];
    });
  }
  return out;
}

/** Engine node list → canvas nodes (folds filter chains, normalises legacy shapes). */
export function fromEngineNodes(raw: NodeDef[]): CanvasNode[] {
  const nodes = raw.map((n) => normaliseNode({ ...(n as EngineNode) }));
  const byId = new Map(nodes.map((n) => [n.Id, n]));
  const result: CanvasNode[] = [];
  const consumed = new Set<string>();

  for (const n of nodes) {
    if (consumed.has(n.Id)) continue;
    if (n.Type === 'Filter') {
      const group = (n as EngineNode).Group;
      if (group && n.Id !== group && byId.has(group)) {
        // An earlier link: folded in when its head (Id === group) is reached.
        continue;
      }
      // Walk back up the chain collecting the links that belong to this group.
      const chain: EngineNode[] = [n];
      if (group === n.Id) {
        let cursor: EngineNode = n;
        for (;;) {
          const prevId: string | undefined = cursor.Inputs?.[0];
          const prev = prevId ? (byId.get(prevId) as EngineNode | undefined) : undefined;
          if (!prev || prev.Type !== 'Filter' || prev.Group !== n.Id) break;
          chain.unshift(prev);
          consumed.add(prev.Id);
          cursor = prev;
        }
      }
      const head = chain[0];
      const { Group: _g, ...rest } = n as EngineNode;
      result.push({
        ...rest,
        Name: n.Name && !/ \(\d+\)$/.test(n.Name) ? n.Name : 'Filter',
        Inputs: head.Inputs ?? [],
        Conditions: chain.map((c) => ({
          FilterColumnIndex: c.FilterColumnIndex ?? 0,
          Operator: c.Operator ?? 'EqualTo',
          FilterCompareColumnIndex: c.FilterCompareColumnIndex ?? null,
          FilterValue1: c.FilterValue1 ?? '',
          CaseSensitive: !!c.CaseSensitive,
        })),
      });
      continue;
    }
    result.push(n);
  }
  return autoLayout(result);
}

/** Fills defaults and repairs shapes older saved reports may have. */
function normaliseNode(n: CanvasNode): CanvasNode {
  // Legacy UI dropped columns/types snapshots into every node; the Engine ignores them.
  const legacy = n as CanvasNode & { Columns?: unknown; ColumnTypes?: unknown; Tables?: unknown };
  delete legacy.Columns;
  delete legacy.ColumnTypes;
  delete legacy.Tables;

  if (n.Type === 'Summarize') {
    const aggs = (n.AggFunctions ?? []).map(String);
    let idx = (n.AggColumnIndexes ?? []).map(Number);
    // The legacy builder compacted AggColumnIndexes (skipping Count); the Engine reads
    // them positionally, so expand to one entry per aggregate.
    if (idx.length < aggs.length) {
      const queue = [...idx];
      idx = aggs.map((f) => (f === AGG.Count ? 0 : queue.shift() ?? 0));
    }
    const groups = (n.GroupByColumnIndexes ?? []).map(Number);
    const fns = (n.GroupByFunctions ?? []).map((f) => (f == null ? GROUP_BY.Value : String(f)));
    while (fns.length < groups.length) fns.push(GROUP_BY.Value);
    n.AggFunctions = aggs;
    n.AggColumnIndexes = idx;
    n.GroupByColumnIndexes = groups;
    n.GroupByFunctions = fns.slice(0, groups.length);
  }
  if (n.Type === 'Sort') {
    n.SortColumns = n.SortColumns ?? [];
    n.SortDirections = (n.SortDirections ?? []).slice(0, n.SortColumns.length);
    while (n.SortDirections.length < n.SortColumns.length) n.SortDirections.push(true);
  }
  if (n.Type === 'Select') {
    n.IncludedColumnIndexes = (n.IncludedColumnIndexes ?? []).map(Number);
    n.ColumnAliases = n.ColumnAliases ?? [];
  }
  if (isChart(n.Type)) {
    n.DataSeriesColumnIndexes = (n.DataSeriesColumnIndexes ?? []).map(Number);
  }
  if (n.Type === 'Extract') {
    // Enum values may have been stored as numbers ("1") by older clients.
    // EXTRACT_START / EXTRACT_END are in the Engine's enum order (1-based).
    if (n.StartType && /^\d+$/.test(n.StartType)) n.StartType = EXTRACT_START[Number(n.StartType) - 1]?.value ?? 'TheBeginning';
    if (n.EndType && /^\d+$/.test(n.EndType)) n.EndType = EXTRACT_END[Number(n.EndType) - 1]?.value ?? 'TheEnd';
  }
  return n;
}

/** Gives nodes without a stored position a left-to-right layered position. */
function autoLayout(nodes: CanvasNode[]): CanvasNode[] {
  if (nodes.every((n) => typeof n.Left === 'number' && typeof n.Top === 'number')) return nodes;
  const depth = new Map<string, number>();
  const byId = new Map(nodes.map((n) => [n.Id, n]));
  const depthOf = (id: string, seen = new Set<string>()): number => {
    if (depth.has(id)) return depth.get(id)!;
    if (seen.has(id)) return 0;
    seen.add(id);
    const n = byId.get(id);
    const d = n && n.Inputs && n.Inputs.length > 0 ? Math.max(...n.Inputs.map((i) => depthOf(i, seen))) + 1 : 0;
    depth.set(id, d);
    return d;
  };
  const rows = new Map<number, number>();
  return nodes.map((n) => {
    if (typeof n.Left === 'number' && typeof n.Top === 'number') return n;
    const d = depthOf(n.Id);
    const row = rows.get(d) ?? 0;
    rows.set(d, row + 1);
    return { ...n, Left: 60 + d * 280, Top: 60 + row * 170 };
  });
}

export function parseDefinition(raw: string | null | undefined): (QueryDefinition & Record<string, unknown>) | null {
  if (!raw) return null;
  try {
    const parsed = JSON.parse(raw) as Record<string, unknown> & { Nodes?: NodeDef[]; SelectedNodeId?: string };
    if (!Array.isArray(parsed.Nodes) || parsed.Nodes.length === 0) return null;
    return {
      ...parsed,
      Nodes: parsed.Nodes,
      SelectedNodeId: parsed.SelectedNodeId ?? parsed.Nodes[parsed.Nodes.length - 1].Id,
    };
  } catch {
    return null;
  }
}

/**
 * The saved-definition version this SPA reads and writes (`SchemaVersion`, Engine/QuerySchema.cs).
 * The API serves every report upgraded to the server's current version and upgrades older
 * ones on save, so the SPA only handles this one; keep it equal to `QuerySchema.CurrentVersion`.
 */
export const SCHEMA_VERSION = 1;

export function serializeDefinition(nodes: CanvasNode[], selectedNodeId: string, extra: Record<string, unknown> = {}): string {
  const { SchemaVersion: _version, ...rest } = extra; // nodes are always written in this version
  return JSON.stringify({ SchemaVersion: SCHEMA_VERSION, ...rest, Nodes: toEngineNodes(nodes), SelectedNodeId: selectedNodeId });
}

// ------------------------------------------------------------------ column flow

export interface ColumnInfo {
  name: string;
  type: string;
}

/** Output columns of every node, computed the way the Engine computes them. */
export function computeColumns(nodes: CanvasNode[], tables: Table[]): Map<string, ColumnInfo[]> {
  const map = new Map<string, ColumnInfo[]>();
  const byId = new Map(nodes.map((n) => [n.Id, n]));
  const tableByName = new Map(tables.map((t) => [t.displayName, t]));
  const visiting = new Set<string>();

  const colsOf = (id: string | undefined): ColumnInfo[] => {
    if (!id) return [];
    if (map.has(id)) return map.get(id)!;
    const node = byId.get(id);
    if (!node || visiting.has(id)) return [];
    visiting.add(id);
    const result = outputOf(node);
    visiting.delete(id);
    map.set(id, result);
    return result;
  };

  const outputOf = (n: CanvasNode): ColumnInfo[] => {
    const input = colsOf(n.Inputs?.[0]);
    switch (n.Type) {
      case 'Data Table': {
        const t = tableByName.get(n.Table ?? '');
        return t ? t.columns.map((c) => ({ name: c.name, type: c.dataType })) : [];
      }
      case 'Join': {
        if ((n.Inputs ?? []).length < 2) return [];
        return [...input, ...colsOf(n.Inputs![1])];
      }
      case 'Append': {
        const lists = (n.Inputs ?? []).map((i) => colsOf(i));
        if (lists.length === 0) return [];
        let names = lists[0].map((c) => c.name);
        for (const l of lists.slice(1)) {
          const other = l.map((c) => c.name);
          names = n.IncludeUniqueColumns
            ? [...new Set([...names, ...other])]
            : [...new Set(names)].filter((x) => other.includes(x));
        }
        return names.map((name) => {
          for (const l of lists) {
            const c = l.find((x) => x.name === name);
            if (c) return c;
          }
          return { name, type: '' };
        });
      }
      case 'Filter':
      case 'Sort':
        return input;
      case 'Select': {
        const out: ColumnInfo[] = [];
        for (const idx of n.IncludedColumnIndexes ?? []) {
          if (idx < input.length) {
            const alias = n.ColumnAliases?.[out.length];
            out.push({ name: alias || input[idx].name, type: input[idx].type });
          }
        }
        return out;
      }
      case 'Summarize': {
        const out: ColumnInfo[] = [];
        (n.GroupByColumnIndexes ?? []).forEach((idx, i) => {
          if (idx >= input.length || i >= (n.GroupByFunctions ?? []).length) return;
          const fn = String(n.GroupByFunctions![i] ?? GROUP_BY.Value);
          const c = input[idx];
          out.push({ name: groupColumnName(c.name, fn), type: fn === GROUP_BY.Value ? c.type : 'int' });
        });
        (n.AggFunctions ?? []).forEach((fn, i) => {
          const c = fn === AGG.Count ? undefined : input[n.AggColumnIndexes?.[i] ?? -1];
          out.push({ name: aggColumnName(fn, c?.name), type: 'double' });
        });
        return out;
      }
      case 'Extract':
        return [...input, { name: n.ResultColumnName || 'Extracted', type: 'varchar' }];
      case 'Box Plot': {
        const axis = input.find((c) => c.name === n.HorizontalAxis);
        const value = input[n.DataSeriesColumnIndexes?.[0] ?? -1];
        return [...(axis ? [axis] : []), ...(value ? BOX_PLOT_CALCULATIONS.map((c) => ({ name: `${c} ${value.name}`, type: 'double' })) : [])];
      }
      default: {
        // other charts: horizontal axis (by name) + series (by index) + a scatter chart's colour column
        const out: ColumnInfo[] = [];
        const axis = input.find((c) => c.name === n.HorizontalAxis);
        if (axis) out.push(axis);
        for (const i of seriesIndexes(n, input)) {
          if (i < input.length) out.push(input[i]);
        }
        const color = n.Type === 'Scatter Chart' ? input[n.ColorColumnIndex ?? -1] : undefined;
        if (color) out.push(color);
        return out;
      }
    }
  };

  for (const n of nodes) colsOf(n.Id);
  return map;
}

export function seriesIndexes(n: NodeDef, input: ColumnInfo[]): number[] {
  if ((n.DataSeriesColumnIndexes ?? []).length > 0) return n.DataSeriesColumnIndexes!;
  if (n.Values1) {
    const i = input.findIndex((c) => c.name === n.Values1);
    return i >= 0 ? [i] : [];
  }
  return [];
}

/** Columns flowing *into* a node (its first input), for configuring it. */
export function inputColumns(node: CanvasNode, columns: Map<string, ColumnInfo[]>, slot = 0): ColumnInfo[] {
  const id = node.Inputs?.[slot];
  return id ? columns.get(id) ?? [] : [];
}

// ------------------------------------------------------------------ validation

export interface NodeIssue {
  nodeId: string;
  message: string;
}

export function validateNodes(nodes: CanvasNode[], tables: Table[], columns = computeColumns(nodes, tables)): NodeIssue[] {
  const issues: NodeIssue[] = [];
  const add = (n: CanvasNode, message: string) => issues.push({ nodeId: n.Id, message });

  for (const n of nodes) {
    const input = inputColumns(n, columns);
    const needsInputs = NODE_META[n.Type].inputs;
    const inputCount = (n.Inputs ?? []).filter(Boolean).length;

    if (needsInputs === 2 && inputCount < 2) {
      add(n, 'Connect two inputs.');
      continue;
    }
    if ((needsInputs === 1 || needsInputs === 'many') && inputCount === 0) {
      add(n, 'Connect an input.');
      continue;
    }

    switch (n.Type) {
      case 'Data Table':
        if (!n.Table) add(n, 'Pick a table.');
        else if (!tables.some((t) => t.displayName === n.Table)) add(n, `Table “${n.Table}” no longer exists in the database.`);
        break;
      case 'Join': {
        const a = input;
        const b = inputColumns(n, columns, 1);
        if (!joinUsesColumns(n)) break;
        if (!n.Table1Column || !n.Table2Column) add(n, 'Choose the columns to match on.');
        else if (!a.some((c) => c.name === n.Table1Column) || !b.some((c) => c.name === n.Table2Column))
          add(n, 'A join column no longer exists in its input.');
        break;
      }
      case 'Append':
        if ((columns.get(n.Id) ?? []).length === 0) add(n, 'The inputs share no columns — turn on “include all columns”.');
        break;
      case 'Filter':
        (n.Conditions ?? []).forEach((c, i) => {
          const label = (n.Conditions ?? []).length > 1 ? `Condition ${i + 1}: ` : '';
          const op = operatorMeta(c.Operator);
          if (c.FilterColumnIndex == null || c.FilterColumnIndex >= input.length) add(n, `${label}choose a column.`);
          else if (op.needs === 'value' && c.FilterCompareColumnIndex == null && c.FilterValue1 === '')
            add(n, `${label}enter a value to compare with.`);
          else if (op.needs === 'days' && !/^\d+$/.test(c.FilterValue1)) add(n, `${label}enter a whole number of days.`);
        });
        break;
      case 'Select':
        if ((n.IncludedColumnIndexes ?? []).length === 0) add(n, 'Keep at least one column.');
        else if ((n.IncludedColumnIndexes ?? []).some((i) => i >= input.length)) add(n, 'Some selected columns no longer exist.');
        break;
      case 'Sort':
        if ((n.SortColumns ?? []).length === 0) add(n, 'Add a column to sort by.');
        else if ((n.SortColumns ?? []).some((c) => !input.some((x) => x.name === c))) add(n, 'A sort column no longer exists.');
        break;
      case 'Summarize':
        if ((n.AggFunctions ?? []).length === 0) add(n, 'Add at least one calculation.');
        if ((n.GroupByColumnIndexes ?? []).some((i) => i >= input.length)) add(n, 'A group-by column no longer exists.');
        (n.AggFunctions ?? []).forEach((f, i) => {
          const col = n.AggColumnIndexes?.[i] ?? input.length;
          if (f !== AGG.Count && col >= input.length) add(n, 'Choose a column for each calculation.');
          // The Engine refuses a median of text, dates or booleans: say so before running it.
          else if (f === AGG.Median && !isNumericType(input[col]?.type)) add(n, 'Median needs a column of numbers.');
        });
        break;
      case 'Extract':
        if (!n.ResultColumnName?.trim()) add(n, 'Name the new column.');
        const from = n.InputColumnIndex ?? 0;
        if (from < 0 || from >= input.length) add(n, 'Choose the column to extract from.');
        break;
      case 'Area Chart':
      case 'Scatter Chart': {
        const axis = input.find((c) => c.name === n.HorizontalAxis);
        const series = seriesIndexes(n, input);
        const scatter = n.Type === 'Scatter Chart';
        if (!axis) add(n, 'Choose the horizontal axis column.');
        else if (scatter && !isNumericType(axis.type)) add(n, 'The horizontal axis needs a column of numbers.');
        if (series.length === 0) add(n, 'Choose at least one value to plot.');
        else if (series.some((i) => i >= input.length)) add(n, 'A plotted column no longer exists.');
        else if (series.some((i) => !isNumericType(input[i].type))) add(n, 'The values to plot need to be columns of numbers.');
        if (scatter && n.ColorColumnIndex != null && !input[n.ColorColumnIndex]) add(n, 'The colour column no longer exists.');
        break;
      }
      case 'Box Plot': {
        // The Engine refuses each of these too.
        const series = seriesIndexes(n, input);
        if (!input.some((c) => c.name === n.HorizontalAxis)) add(n, 'Choose the column to group by.');
        if (series.length === 0) add(n, 'Choose the values to summarise.');
        else if (!input[series[0]]) add(n, 'The column of values no longer exists.');
        else if (!isNumericType(input[series[0]].type)) add(n, 'A box plot needs a column of numbers.');
        break;
      }
      default:
        if (!input.some((c) => c.name === n.HorizontalAxis)) add(n, 'Choose the horizontal axis column.');
        if (seriesIndexes(n, input).length === 0) add(n, 'Choose at least one value to plot.');
        break;
    }
  }
  return issues;
}

/** All nodes upstream of (and including) `id`. Only these run when previewing it. */
export function upstreamOf(nodes: CanvasNode[], id: string): Set<string> {
  const byId = new Map(nodes.map((n) => [n.Id, n]));
  const seen = new Set<string>();
  const walk = (x: string) => {
    if (seen.has(x)) return;
    seen.add(x);
    for (const i of byId.get(x)?.Inputs ?? []) walk(i);
  };
  walk(id);
  return seen;
}

/** True when `target` is reachable downstream from `source` (would create a cycle). */
export function wouldCycle(nodes: CanvasNode[], source: string, target: string): boolean {
  return upstreamOf(nodes, source).has(target);
}

// ------------------------------------------------------------------ editing
//
// Pure graph edits used by the builder. A Join always has exactly two input slots, and an
// unconnected slot holds '' so the other input keeps its side (left/right); every other
// node type just lists its connected inputs.

/** Inputs for a new node, optionally wired to `from`. */
export function initialInputs(type: NodeType, from?: string): string[] {
  if (type === 'Join') return [from ?? '', ''];
  return from && NODE_META[type].inputs !== 0 ? [from] : [];
}

/** Removes a node and every link to it. */
export function removeNode(nodes: CanvasNode[], id: string): CanvasNode[] {
  return nodes
    .filter((n) => n.Id !== id)
    .map((n) => {
      if (!n.Inputs?.includes(id)) return n;
      return { ...n, Inputs: n.Type === 'Join' ? n.Inputs.map((i) => (i === id ? '' : i)) : n.Inputs.filter((i) => i !== id) };
    });
}

/** Removes the link into input `slot` of `target`. */
export function disconnect(nodes: CanvasNode[], target: string, slot: number): CanvasNode[] {
  return nodes.map((n) => {
    if (n.Id !== target) return n;
    const inputs = n.Inputs ?? [];
    return { ...n, Inputs: n.Type === 'Join' ? inputs.map((i, j) => (j === slot ? '' : i)) : inputs.filter((_, j) => j !== slot) };
  });
}

/**
 * Links `source` into `target`: a Join into the given slot (0 = left, 1 = right), an Append
 * as one more input, anything else as its only input. When that completes a Join without
 * match columns, they are pre-filled from foreign keys / shared names. Unchanged when the
 * link would be a loop.
 */
export function connect(nodes: CanvasNode[], source: string, target: string, slot: number, tables: Table[]): CanvasNode[] {
  if (source === target || wouldCycle(nodes, source, target)) return nodes;
  return nodes.map((n) => {
    if (n.Id !== target) return n;
    let inputs: string[];
    if (n.Type === 'Join') {
      inputs = [n.Inputs?.[0] ?? '', n.Inputs?.[1] ?? ''];
      inputs[slot === 1 ? 1 : 0] = source;
    } else if (maxInputs(n.Type) === Infinity) {
      inputs = [...new Set([...(n.Inputs ?? []), source])];
    } else {
      inputs = [source];
    }
    const next = { ...n, Inputs: inputs };
    if (n.Type === 'Join' && joinUsesColumns(n) && inputs[0] && inputs[1] && (!n.Table1Column || !n.Table2Column)) {
      const cols = computeColumns(nodes.map((x) => (x.Id === n.Id ? next : x)), tables);
      const tableOf = (id: string) => nodes.find((x) => x.Id === id && x.Type === 'Data Table')?.Table;
      const s = suggestJoin(cols.get(inputs[0]) ?? [], cols.get(inputs[1]) ?? [], tableOf(inputs[0]), tableOf(inputs[1]), tables);
      if (s) return { ...next, Table1Column: s.left, Table2Column: s.right };
    }
    return next;
  });
}

/**
 * Brings in the table on the other end of `rel` from node `fromId`: adds a Data Table for
 * it and a Join matching the key columns, and rewires whatever consumed `fromId` to consume
 * the Join instead. Null when `fromId` isn't in the graph.
 */
export function insertRelated(
  nodes: CanvasNode[],
  fromId: string,
  rel: Relationship,
  direction: 'parent' | 'child'
): { nodes: CanvasNode[]; table: CanvasNode; join: CanvasNode } | null {
  const from = nodes.find((n) => n.Id === fromId);
  if (!from) return null;
  const otherTable = direction === 'parent' ? rel.parentTable : rel.childTable;
  const taken = nodes.map((n) => n.Id);
  const table = { ...createNode('Data Table', { x: from.Left ?? 0, y: (from.Top ?? 0) + 190 }, [], taken), Table: otherTable, Name: otherTable };
  const join = {
    ...createNode('Join', { x: (from.Left ?? 0) + 280, y: (from.Top ?? 0) + 90 }, [from.Id, table.Id], [...taken, table.Id]),
    Table1Column: direction === 'parent' ? rel.childColumn : rel.parentColumn,
    Table2Column: direction === 'parent' ? rel.parentColumn : rel.childColumn,
  };
  const rewired = nodes.map((n) => (n.Inputs?.includes(fromId) ? { ...n, Inputs: n.Inputs.map((i) => (i === fromId ? join.Id : i)) } : n));
  return { nodes: [...rewired, table, join], table, join };
}

// ------------------------------------------------------------------ column moves
//
// Several settings name an input column by its *position* (Filter conditions, Select,
// Summarise, Extract, chart series). When a node's output columns move (a Select column is
// ticked or unticked, a Summarise group or calculation is added or removed), every position
// downstream must be moved with them, or the settings silently point at different columns.

/** How a node's output columns moved: `oldToNew[i]` is the new position of old column i (null = gone). */
export interface ColumnMove {
  oldToNew: (number | null)[];
  newLength: number;
}

const isIdentity = (m: ColumnMove) => m.newLength === m.oldToNew.length && m.oldToNew.every((v, i) => v === i);

/** Positions that keep their entries in order, given which old entries survive (by index). */
function compact(keep: boolean[]): ColumnMove {
  let next = 0;
  const oldToNew = keep.map((k) => (k ? next++ : null));
  return { oldToNew, newLength: next };
}

/** Old entries matched in order to new ones (equal keys), so a removal anywhere is found. */
function matchInOrder(before: string[], after: string[]): (number | null)[] {
  const out: (number | null)[] = [];
  let j = 0;
  for (const key of before) {
    let k = j;
    while (k < after.length && after[k] !== key) k++;
    if (k < after.length) {
      out.push(k);
      j = k + 1;
    } else out.push(null);
  }
  return out;
}

/**
 * How `after`'s output columns moved relative to `before` (the same node before and after an
 * edit), or null when they didn't move. Select: columns follow their input column. Summarise:
 * when groups or calculations are added or removed, the rest keep their place; an edit that
 * keeps the count (changing a group's column) leaves positions as they are.
 */
export function outputMove(before: CanvasNode, after: CanvasNode): ColumnMove | null {
  let move: ColumnMove | null = null;
  if (before.Type === 'Select' && after.Type === 'Select') {
    const was = before.IncludedColumnIndexes ?? [];
    const now = after.IncludedColumnIndexes ?? [];
    move = { oldToNew: was.map((idx) => (now.includes(idx) ? now.indexOf(idx) : null)), newLength: now.length };
  } else if (before.Type === 'Summarize' && after.Type === 'Summarize') {
    const groupKeys = (n: CanvasNode) => (n.GroupByColumnIndexes ?? []).map((c, i) => `${c}:${n.GroupByFunctions?.[i] ?? GROUP_BY.Value}`);
    const aggKeys = (n: CanvasNode) => (n.AggFunctions ?? []).map((f, i) => (f === AGG.Count ? f : `${f}:${n.AggColumnIndexes?.[i]}`));
    const sameCountOrMatched = (a: string[], b: string[]) => (a.length === b.length ? a.map((_, i) => i) : matchInOrder(a, b));
    const g0 = groupKeys(before), g1 = groupKeys(after);
    const a0 = aggKeys(before), a1 = aggKeys(after);
    const groups = sameCountOrMatched(g0, g1);
    const aggs = sameCountOrMatched(a0, a1).map((p) => (p == null ? null : g1.length + p));
    move = { oldToNew: [...groups, ...aggs], newLength: g1.length + a1.length };
  }
  return move && !isIdentity(move) ? move : null;
}

/**
 * Applies a move of `sourceId`'s output columns to everything downstream: position settings
 * are remapped (references to removed columns are cleared, or the entry removed), and the move
 * carries on through nodes whose output follows their input (Filter, Sort, Extract, Join,
 * Select, Summarise). `columns` are the output columns *before* the edit (for Join offsets).
 * Append matches columns by name and charts end the flow, so the move stops there.
 */
export function moveColumns(nodes: CanvasNode[], sourceId: string, move: ColumnMove, columns: Map<string, ColumnInfo[]>): CanvasNode[] {
  const out = new Map(nodes.map((n) => [n.Id, n]));
  const queue: [string, ColumnMove][] = [[sourceId, move]];
  const seen = new Set<string>();

  while (queue.length) {
    const [from, m] = queue.shift()!;
    const pos = (i: number | null | undefined): number | null => (i == null ? null : i < m.oldToNew.length ? m.oldToNew[i] : i);
    for (const n of out.values()) {
      const slot = (n.Inputs ?? []).indexOf(from);
      if (slot < 0 || seen.has(`${n.Id}<${from}`)) continue;
      seen.add(`${n.Id}<${from}`);
      let next: CanvasNode = n;
      let carry: ColumnMove | null = null;

      if (n.Type === 'Join') {
        const leftLen = (columns.get(n.Inputs![0]) ?? []).length;
        const rightLen = (columns.get(n.Inputs![1]) ?? []).length;
        carry =
          slot === 0
            ? { oldToNew: [...m.oldToNew, ...Array.from({ length: rightLen }, (_, j) => m.newLength + j)], newLength: m.newLength + rightLen }
            : { oldToNew: [...Array.from({ length: leftLen }, (_, j) => j), ...m.oldToNew.map((p) => (p == null ? null : leftLen + p))], newLength: leftLen + m.newLength };
      } else if (slot === 0) {
        switch (n.Type) {
          case 'Filter':
            next = { ...n, Conditions: (n.Conditions ?? []).map((c) => ({ ...c, FilterColumnIndex: pos(c.FilterColumnIndex), FilterCompareColumnIndex: pos(c.FilterCompareColumnIndex) })) };
            carry = m;
            break;
          case 'Sort':
            carry = m;
            break;
          case 'Extract':
            next = { ...n, InputColumnIndex: pos(n.InputColumnIndex ?? 0) ?? -1 };
            carry = { oldToNew: [...m.oldToNew, m.newLength], newLength: m.newLength + 1 };
            break;
          case 'Select': {
            const was = n.IncludedColumnIndexes ?? [];
            const mapped = was.map((i) => pos(i));
            const keep = mapped.map((p) => p != null);
            next = {
              ...n,
              IncludedColumnIndexes: mapped.filter((p): p is number => p != null),
              ColumnAliases: (n.ColumnAliases ?? []).filter((_, j) => keep[j] ?? true),
            };
            carry = compact(keep);
            break;
          }
          case 'Summarize': {
            const groups = (n.GroupByColumnIndexes ?? []).map((i) => pos(i));
            const keepGroup = groups.map((p) => p != null);
            const fns = n.AggFunctions ?? [];
            const aggCols = fns.map((f, i) => (f === AGG.Count ? n.AggColumnIndexes?.[i] ?? 0 : pos(n.AggColumnIndexes?.[i] ?? 0)));
            const keepAgg = aggCols.map((p, i) => fns[i] === AGG.Count || p != null);
            next = {
              ...n,
              GroupByColumnIndexes: groups.filter((p): p is number => p != null),
              GroupByFunctions: (n.GroupByFunctions ?? []).filter((_, j) => keepGroup[j] ?? true),
              AggFunctions: fns.filter((_, j) => keepAgg[j]),
              AggColumnIndexes: aggCols.filter((_, j) => keepAgg[j]).map((p) => p ?? 0),
            };
            carry = compact([...keepGroup, ...keepAgg]);
            break;
          }
          case 'Append':
            break;
          default:
            if (isChart(n.Type)) {
              const series = (n.DataSeriesColumnIndexes ?? []).map((i) => pos(i)).filter((p): p is number => p != null);
              next = { ...n, DataSeriesColumnIndexes: series };
              if (n.ColorColumnIndex != null) next.ColorColumnIndex = pos(n.ColorColumnIndex);
            }
        }
      }

      if (next !== n) out.set(n.Id, next);
      if (carry && !isIdentity(carry)) queue.push([n.Id, carry]);
    }
  }
  return nodes.map((n) => out.get(n.Id)!);
}

// ------------------------------------------------------------------ descriptions

/** Title / subtitle / chips shown on a canvas node card. */
export function describeNode(
  n: CanvasNode,
  columns: Map<string, ColumnInfo[]>,
  nodes: CanvasNode[]
): { title: string; sub?: string; chips: string[] } {
  const input = inputColumns(n, columns);
  const out = columns.get(n.Id) ?? [];
  const byId = new Map(nodes.map((x) => [x.Id, x]));
  const col = (i: number | null | undefined) => (i != null && input[i] ? input[i].name : '?');

  switch (n.Type) {
    case 'Data Table':
      return { title: n.Table || 'Choose a table', chips: n.Table ? [`${out.length} columns`] : [] };
    case 'Join': {
      const jt = JOIN_TYPES.find((j) => j.value === n.JoinType)?.label ?? 'Join';
      const left = byId.get(n.Inputs?.[0] ?? '');
      const right = byId.get(n.Inputs?.[1] ?? '');
      const sub = !joinUsesColumns(n)
        ? 'Every combination of rows'
        : n.Table1Column && n.Table2Column
          ? `${shortName(left)}.${n.Table1Column} = ${shortName(right)}.${n.Table2Column}`
          : 'Choose matching columns';
      return { title: jt, sub, chips: out.length ? [`${out.length} columns merged`] : [] };
    }
    case 'Append':
      return { title: `Stack ${pluralWord((n.Inputs ?? []).length, 'input')}`, chips: out.length ? [`${out.length} shared columns`] : [] };
    case 'Filter': {
      const conds = n.Conditions ?? [];
      return {
        title: conds.length === 1 ? '1 condition' : `${conds.length} conditions`,
        chips: conds.slice(0, 3).map((c) => {
          const op = operatorMeta(c.Operator);
          if (op.needs === 'none') return `${col(c.FilterColumnIndex)} ${op.symbol}`;
          const value = c.FilterCompareColumnIndex != null ? col(c.FilterCompareColumnIndex) : op.needs === 'days' ? `${c.FilterValue1} days` : `“${c.FilterValue1}”`;
          return op.needs === 'days'
            ? `${col(c.FilterColumnIndex)} ${op.value === 'NextNDays' ? 'next' : 'last'} ${value}`
            : `${col(c.FilterColumnIndex)} ${op.symbol} ${value}`;
        }),
      };
    }
    case 'Select':
      return { title: `${pluralWord(out.length, 'column')} kept`, chips: out.slice(0, 3).map((c) => c.name).concat(out.length > 3 ? [`+${out.length - 3} more`] : []) };
    case 'Sort':
      return {
        title: (n.SortColumns ?? []).length ? `By ${n.SortColumns![0]}` : 'Choose sort columns',
        chips: (n.SortColumns ?? []).map((c, i) => `${c} ${n.SortDirections?.[i] === false ? '↓' : '↑'}`),
      };
    case 'Summarize': {
      const groups = (n.GroupByColumnIndexes ?? []).map((i) => col(i));
      return {
        title: groups.length ? `Group by ${groups.join(', ')}` : 'Overall totals',
        chips: out.slice(groups.length).map((c) => c.name),
      };
    }
    case 'Extract':
      return { title: `→ ${n.ResultColumnName || 'Extracted'}`, sub: `from ${col(n.InputColumnIndex)}`, chips: [] };
    default: {
      const series = seriesIndexes(n, input).map((i) => input[i]?.name).filter(Boolean) as string[];
      const scatter = n.Type === 'Scatter Chart';
      if (scatter && n.ColorColumnIndex != null) series.push(`coloured by ${col(n.ColorColumnIndex)}`);
      return { title: NODE_META[n.Type].label, sub: n.HorizontalAxis ? `${scatter ? 'against' : 'by'} ${n.HorizontalAxis}` : n.Type === 'Box Plot' ? 'Choose groups & values' : 'Choose axis & values', chips: series };
    }
  }
}

function shortName(n: CanvasNode | undefined): string {
  if (!n) return '?';
  if (n.Type === 'Data Table') return n.Table || 'table';
  return NODE_META[n.Type].label;
}

function pluralWord(n: number, w: string) {
  return `${n} ${n === 1 ? w : w + 's'}`;
}

// ------------------------------------------------------------------ relationships

export interface Relationship {
  /** The table holding the foreign key (the "many" side). */
  childTable: string;
  childColumn: string;
  /** The referenced table (the "one" side). */
  parentTable: string;
  parentColumn: string;
}

export function relationships(tables: Table[]): Relationship[] {
  const out: Relationship[] = [];
  for (const t of tables) {
    for (const c of t.columns) {
      if (c.referencesTable && c.referencesColumn) {
        out.push({ childTable: t.displayName, childColumn: c.name, parentTable: c.referencesTable, parentColumn: c.referencesColumn });
      }
    }
  }
  return out;
}

export function relationshipsOf(table: string, tables: Table[]): { parents: Relationship[]; children: Relationship[] } {
  const all = relationships(tables);
  return {
    parents: all.filter((r) => r.childTable === table),
    children: all.filter((r) => r.parentTable === table),
  };
}

/** Best-guess join columns between two inputs: a FK relationship, else same-named key columns. */
export function suggestJoin(
  left: ColumnInfo[],
  right: ColumnInfo[],
  leftTable: string | undefined,
  rightTable: string | undefined,
  tables: Table[]
): { left: string; right: string } | null {
  for (const r of relationships(tables)) {
    if (r.childTable === leftTable && r.parentTable === rightTable && left.some((c) => c.name === r.childColumn) && right.some((c) => c.name === r.parentColumn))
      return { left: r.childColumn, right: r.parentColumn };
    if (r.childTable === rightTable && r.parentTable === leftTable && right.some((c) => c.name === r.childColumn) && left.some((c) => c.name === r.parentColumn))
      return { left: r.parentColumn, right: r.childColumn };
  }
  const common = left.find((c) => /id$/i.test(c.name) && right.some((d) => d.name === c.name));
  return common ? { left: common.name, right: common.name } : null;
}
