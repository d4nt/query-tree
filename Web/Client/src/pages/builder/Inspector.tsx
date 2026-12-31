// Builder inspector (design: builder.html right panel): per-node settings, issues and
// the node's generated SQL.
import type { ReactNode } from 'react';
import {
  AGG,
  GROUP_BY,
  aggNeedsNumber,
  AGG_FUNCTIONS,
  EXTRACT_END,
  EXTRACT_START,
  GROUP_FUNCTIONS,
  JOIN_TYPES,
  NODE_META,
  emptyCondition,
  inputColumns,
  isChart,
  joinUsesColumns,
  operatorMeta,
  operatorsFor,
  relationshipsOf,
  seriesIndexes,
} from '../../lib/graph';
import type { CanvasNode, ColumnInfo, FilterCondition, Relationship } from '../../lib/graph';
import type { Table } from '../../lib/types';
import { Button, Field, IconBtn, Input, Loading, Select } from '../../components/ui';
import { IconAlert, IconPlus, IconTrash, IconX } from '../../components/icons';
import { SqlBox } from '../../components/SqlBox';
import { nodeStepSql } from '../../lib/sql';
import { isDateType, isNumericType, isTimeOfDayType } from '../../lib/util';

type Patch = Partial<CanvasNode> | ((n: CanvasNode) => Partial<CanvasNode>);

export interface InspectorProps {
  node: CanvasNode;
  columns: Map<string, ColumnInfo[]>;
  tables: Table[];
  issues: string[];
  isOutput: boolean;
  dialect: string;
  sql: { state: 'idle' | 'loading' | 'error' | 'ready'; text?: string; error?: string };
  onChange: (patch: Patch) => void;
  onRemove: () => void;
  onSetOutput: () => void;
  onClose: () => void;
  onAddRelated: (rel: Relationship, direction: 'parent' | 'child') => void;
  onPreview: () => void;
}

const HEADINGS: Record<string, { title: string; help: string }> = {
  'Data Table': { title: 'Table', help: 'The starting rows for this branch of the report.' },
  Join: { title: 'Join settings', help: 'Rows from input 1 and input 2 are matched on the chosen columns.' },
  Append: { title: 'Append settings', help: 'Rows from every input are stacked on top of each other.' },
  Filter: { title: 'Conditions', help: 'Rows must match all conditions to pass through.' },
  Select: { title: 'Columns', help: 'Tick the columns to keep. Rename them for the final report.' },
  Sort: { title: 'Sort order', help: 'Rows are ordered by the first column, then the next…' },
  Summarize: { title: 'Summarise', help: 'Turns many rows into one row per group.' },
  Extract: { title: 'Extract a value', help: 'Copies part of a text column into a new column.' },
  'Bar Chart': { title: 'Chart', help: 'One bar per row; the axis column labels the bars.' },
  'Line Chart': { title: 'Chart', help: 'Values are plotted in order of the axis column.' },
  'Pie Chart': { title: 'Chart', help: 'Each row is a slice sized by the value column.' },
  'Area Chart': { title: 'Chart', help: 'Values are plotted in order of the axis column, filled down to the axis.' },
  'Scatter Chart': { title: 'Chart', help: 'One point per row, placed by its numbers.' },
  'Box Plot': { title: 'Chart', help: 'One box per group, calculated from all the rows that reach it.' },
};

export function Inspector(props: InspectorProps) {
  const { node, issues, isOutput, onRemove, onSetOutput, onClose, sql, dialect, onPreview } = props;
  const meta = NODE_META[node.Type];
  const heading = HEADINGS[node.Type];

  return (
    <aside className="inspector" aria-label="Node settings">
      <div className="insp-head">
        <div className="row">
          <span className={`node-type ${meta.chip}`}>{meta.label}</span>
          {isOutput && <span className="badge badge-primary">Report output</span>}
          <span className="spacer" />
          <IconBtn label="Close settings" onClick={onClose}>
            <IconX />
          </IconBtn>
        </div>
        <h3 style={{ marginTop: 8 }}>{heading.title}</h3>
        <p className="faint" style={{ fontSize: 12, marginTop: 3 }}>{heading.help}</p>
      </div>
      <div className="insp-body">
        {issues.length > 0 && (
          <ul className="issue-list" aria-label="Problems with this node">
            {issues.map((i) => (
              <li key={i}>
                <IconAlert /> {i}
              </li>
            ))}
          </ul>
        )}
        <NodeSettings {...props} />

        <div className="divider" />
        <h4 className="insp-subhead">
          Generated SQL <span className="badge" style={{ fontSize: 10 }}>{dialect}</span>
        </h4>
        {sql.state === 'loading' && <Loading label="Generating…" inline />}
        {sql.state === 'idle' && <p className="faint" style={{ fontSize: 12 }}>Finish this node's settings to see its SQL.</p>}
        {sql.state === 'error' && <p className="faint" style={{ fontSize: 12 }}>{sql.error}</p>}
        {sql.state === 'ready' && sql.text && <SqlBox sql={nodeStepSql(sql.text, node.Id)} comment={`node: ${meta.label} (this step; Preview SQL shows the full query)`} />}
      </div>
      <div className="insp-foot">
        <Button variant="ghost" size="sm" className="text-danger" onClick={onRemove}>
          Remove node
        </Button>
        <span className="spacer" />
        {!isOutput && (
          <Button size="sm" onClick={onSetOutput} title="Use this node's rows as the report's results">
            Use as output
          </Button>
        )}
        <Button variant="primary" size="sm" onClick={onPreview}>
          Preview
        </Button>
      </div>
    </aside>
  );
}

// ------------------------------------------------------------------ per type

function NodeSettings(p: InspectorProps) {
  switch (p.node.Type) {
    case 'Data Table':
      return <TableSettings {...p} />;
    case 'Join':
      return <JoinSettings {...p} />;
    case 'Append':
      return <AppendSettings {...p} />;
    case 'Filter':
      return <FilterSettings {...p} />;
    case 'Select':
      return <SelectSettings {...p} />;
    case 'Sort':
      return <SortSettings {...p} />;
    case 'Summarize':
      return <SummarizeSettings {...p} />;
    case 'Extract':
      return <ExtractSettings {...p} />;
    default:
      return isChart(p.node.Type) ? <ChartSettings {...p} /> : null;
  }
}

function NeedsInput({ children }: { children?: ReactNode }) {
  return <p className="muted" style={{ fontSize: 12.5 }}>{children ?? 'Connect an input to this node: drag from another node’s right-hand port onto its left-hand port.'}</p>;
}

function ColumnSelect({
  columns,
  value,
  onChange,
  placeholder = 'Choose a column…',
  filter,
  id,
  label,
}: {
  columns: ColumnInfo[];
  value: number | null | undefined;
  onChange: (i: number | null) => void;
  placeholder?: string;
  filter?: (c: ColumnInfo) => boolean;
  id?: string;
  label?: string;
}) {
  return (
    <Select id={id} aria-label={label} value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}>
      <option value="">{placeholder}</option>
      {columns.map((c, i) =>
        !filter || filter(c) || i === value ? (
          <option key={i} value={i}>
            {c.name}
          </option>
        ) : null
      )}
    </Select>
  );
}

function TableSettings({ node, tables, onChange, onAddRelated }: InspectorProps) {
  const rel = node.Table ? relationshipsOf(node.Table, tables) : { parents: [], children: [] };
  return (
    <>
      <Field label="Table">
        {(id) => (
          <Select id={id} value={node.Table ?? ''} onChange={(e) => onChange({ Table: e.target.value, Name: e.target.value || 'Data table' })}>
            <option value="">Choose a table…</option>
            {tables.map((t) => (
              <option key={t.displayName} value={t.displayName}>
                {t.displayName}
              </option>
            ))}
          </Select>
        )}
      </Field>
      {rel.parents.length + rel.children.length > 0 && (
        <>
          <h4 className="insp-subhead" style={{ marginTop: 14 }}>Add a related table</h4>
          <p className="faint" style={{ fontSize: 12, marginBottom: 8 }}>Adds the table and a join wired on its key.</p>
          <div className="row wrap" style={{ gap: 6 }}>
            {rel.parents.map((r) => (
              <button key={`p${r.childColumn}`} type="button" className="rel-chip" onClick={() => onAddRelated(r, 'parent')} title={`${r.childTable}.${r.childColumn} = ${r.parentTable}.${r.parentColumn}`}>
                <IconPlus width={12} height={12} /> {r.parentTable} · many : 1
              </button>
            ))}
            {rel.children.map((r) => (
              <button key={`c${r.childTable}${r.childColumn}`} type="button" className="rel-chip" onClick={() => onAddRelated(r, 'child')} title={`${r.childTable}.${r.childColumn} = ${r.parentTable}.${r.parentColumn}`}>
                <IconPlus width={12} height={12} /> {r.childTable} · 1 : many
              </button>
            ))}
          </div>
        </>
      )}
    </>
  );
}

function JoinSettings({ node, columns, onChange }: InspectorProps) {
  const left = inputColumns(node, columns, 0);
  const right = inputColumns(node, columns, 1);
  if ((node.Inputs ?? []).filter(Boolean).length < 2) return <NeedsInput>Connect two inputs: one to port 1 and one to port 2.</NeedsInput>;
  const jt = JOIN_TYPES.find((j) => j.value === node.JoinType);
  return (
    <>
      <Field label="Join type" hint={jt?.help}>
        {(id) => (
          <Select id={id} value={node.JoinType ?? 'Inner'} onChange={(e) => onChange({ JoinType: e.target.value })}>
            {JOIN_TYPES.map((j) => (
              <option key={j.value} value={j.value}>
                {j.label}
              </option>
            ))}
          </Select>
        )}
      </Field>
      {joinUsesColumns(node) && (
        <>
          <Field label="Match column from input 1">
            {(id) => (
              <Select id={id} value={node.Table1Column ?? ''} onChange={(e) => onChange({ Table1Column: e.target.value })}>
                <option value="">Choose…</option>
                {left.map((c, i) => (
                  <option key={i} value={c.name}>
                    {c.name}
                  </option>
                ))}
              </Select>
            )}
          </Field>
          <Field label="…equals column from input 2">
            {(id) => (
              <Select id={id} value={node.Table2Column ?? ''} onChange={(e) => onChange({ Table2Column: e.target.value })}>
                <option value="">Choose…</option>
                {right.map((c, i) => (
                  <option key={i} value={c.name}>
                    {c.name}
                  </option>
                ))}
              </Select>
            )}
          </Field>
        </>
      )}
    </>
  );
}

function AppendSettings({ node, onChange }: InspectorProps) {
  return (
    <>
      <p className="muted" style={{ fontSize: 12.5, marginBottom: 10 }}>
        {(node.Inputs ?? []).length} input{(node.Inputs ?? []).length === 1 ? '' : 's'} connected. Connect more nodes to the input port to stack them.
      </p>
      <label className="check-row">
        <input type="checkbox" checked={!!node.IncludeUniqueColumns} onChange={(e) => onChange({ IncludeUniqueColumns: e.target.checked })} />
        Include columns that only some inputs have (empty elsewhere)
      </label>
    </>
  );
}

function FilterSettings({ node, columns, onChange }: InspectorProps) {
  const input = inputColumns(node, columns);
  if (input.length === 0) return <NeedsInput />;
  const conditions = node.Conditions ?? [emptyCondition()];
  const update = (i: number, patch: Partial<FilterCondition>) =>
    onChange((n) => ({ Conditions: (n.Conditions ?? []).map((c, j) => (j === i ? { ...c, ...patch } : c)) }));

  return (
    <>
      {conditions.map((c, i) => {
        const col = c.FilterColumnIndex != null ? input[c.FilterColumnIndex] : undefined;
        const isDate = isDateType(col?.type);
        const isNum = isNumericType(col?.type);
        const op = operatorMeta(c.Operator);
        const isTime = isTimeOfDayType(col?.type);
        const ops = operatorsFor(col?.type, c.Operator);
        const comparingColumn = c.FilterCompareColumnIndex != null;
        return (
          <div className="cond-block" key={i}>
            {conditions.length > 1 && (
              <IconBtn label={`Remove condition ${i + 1}`} className="cond-remove" onClick={() => onChange((n) => ({ Conditions: (n.Conditions ?? []).filter((_, j) => j !== i) }))}>
                <IconTrash />
              </IconBtn>
            )}
            <Field label={conditions.length > 1 ? `Column (condition ${i + 1})` : 'Column'}>
              {(id) => <ColumnSelect id={id} columns={input} value={c.FilterColumnIndex} onChange={(v) => update(i, { FilterColumnIndex: v })} />}
            </Field>
            <div className="select-row">
              <Field label="Operator">
                {(id) => (
                  <Select id={id} value={c.Operator} onChange={(e) => update(i, { Operator: e.target.value })}>
                    {ops.map((o) => (
                      <option key={o.value} value={o.value}>
                        {o.label}
                      </option>
                    ))}
                  </Select>
                )}
              </Field>
              {op.needs === 'value' && !comparingColumn && (
                <Field label="Value">
                  {(id) => (
                    <Input
                      id={id}
                      type={isDate && !isTime ? 'date' : 'text'}
                      inputMode={isNum ? 'decimal' : undefined}
                      placeholder={isTime ? 'HH:MM' : undefined}
                      value={c.FilterValue1}
                      onChange={(e) => update(i, { FilterValue1: e.target.value })}
                    />
                  )}
                </Field>
              )}
              {op.needs === 'value' && comparingColumn && (
                <Field label="Column">
                  {(id) => <ColumnSelect id={id} columns={input} value={c.FilterCompareColumnIndex} onChange={(v) => update(i, { FilterCompareColumnIndex: v })} />}
                </Field>
              )}
              {op.needs === 'days' && (
                <Field label="Days">
                  {(id) => <Input id={id} inputMode="numeric" value={c.FilterValue1} onChange={(e) => update(i, { FilterValue1: e.target.value.replace(/[^\d]/g, '') })} />}
                </Field>
              )}
            </div>
            {op.needs === 'value' && (
              <div className="row wrap" style={{ gap: 14, marginBottom: 10 }}>
                <label className="check-row" style={{ fontSize: 12 }}>
                  <input
                    type="checkbox"
                    checked={comparingColumn}
                    onChange={(e) => update(i, { FilterCompareColumnIndex: e.target.checked ? 0 : null })}
                  />
                  Compare with another column
                </label>
                {!isDate && !isNum && (
                  <label className="check-row" style={{ fontSize: 12 }}>
                    <input type="checkbox" checked={c.CaseSensitive} onChange={(e) => update(i, { CaseSensitive: e.target.checked })} />
                    Match case
                  </label>
                )}
              </div>
            )}
          </div>
        );
      })}
      <Button variant="ghost" size="sm" className="btn-block" icon={<IconPlus />} onClick={() => onChange((n) => ({ Conditions: [...(n.Conditions ?? []), emptyCondition()] }))}>
        Add condition
      </Button>
    </>
  );
}

function SelectSettings({ node, columns, onChange }: InspectorProps) {
  const input = inputColumns(node, columns);
  if (input.length === 0) return <NeedsInput />;
  const included = node.IncludedColumnIndexes ?? [];
  const aliases = node.ColumnAliases ?? [];

  // Aliases are positional in the *output*; keep them attached to their column when toggling.
  const aliasFor = (idx: number) => {
    const pos = included.indexOf(idx);
    return pos >= 0 ? aliases[pos] ?? '' : '';
  };
  function toggle(idx: number, on: boolean) {
    const map = new Map(included.map((i, pos) => [i, aliases[pos] ?? null]));
    if (on) map.set(idx, null);
    else map.delete(idx);
    const next = input.map((_, i) => i).filter((i) => map.has(i));
    onChange({ IncludedColumnIndexes: next, ColumnAliases: next.map((i) => map.get(i) ?? null) });
  }
  function setAlias(idx: number, alias: string) {
    const pos = included.indexOf(idx);
    if (pos < 0) return;
    const next = [...aliases];
    while (next.length < included.length) next.push(null);
    next[pos] = alias.trim() ? alias : null;
    onChange({ ColumnAliases: next });
  }

  return (
    <>
      <div className="row" style={{ justifyContent: 'space-between', marginBottom: 8 }}>
        <span className="faint" style={{ fontSize: 12 }}>
          {included.length} of {input.length} kept
        </span>
        <span>
          <Button variant="ghost" size="sm" onClick={() => onChange({ IncludedColumnIndexes: input.map((_, i) => i), ColumnAliases: input.map((_, i) => aliasFor(i) || null) })}>
            All
          </Button>
          <Button variant="ghost" size="sm" onClick={() => onChange({ IncludedColumnIndexes: [], ColumnAliases: [] })}>
            None
          </Button>
        </span>
      </div>
      <div className="check-list">
        {input.map((c, i) => {
          const on = included.includes(i);
          return (
            <label key={i}>
              <input type="checkbox" checked={on} onChange={(e) => toggle(i, e.target.checked)} />
              <span className="grow" style={{ overflow: 'hidden', textOverflow: 'ellipsis' }}>{c.name}</span>
              {on && (
                <input
                  className="input alias"
                  placeholder="Rename…"
                  aria-label={`New name for ${c.name}`}
                  value={aliasFor(i)}
                  onClick={(e) => e.preventDefault()}
                  onChange={(e) => setAlias(i, e.target.value)}
                />
              )}
            </label>
          );
        })}
      </div>
    </>
  );
}

function SortSettings({ node, columns, onChange }: InspectorProps) {
  const input = inputColumns(node, columns);
  if (input.length === 0) return <NeedsInput />;
  const cols = node.SortColumns ?? [];
  const dirs = node.SortDirections ?? [];
  const set = (c: string[], d: boolean[]) => onChange({ SortColumns: c, SortDirections: d });

  return (
    <>
      {cols.map((name, i) => (
        <div className="list-row-3" key={i}>
          <Select aria-label={`Sort column ${i + 1}`} value={name} onChange={(e) => set(cols.map((x, j) => (j === i ? e.target.value : x)), dirs)}>
            {!input.some((c) => c.name === name) && <option value={name}>{name} (missing)</option>}
            {input.map((c, j) => (
              <option key={j} value={c.name}>
                {c.name}
              </option>
            ))}
          </Select>
          <Select aria-label={`Direction ${i + 1}`} value={dirs[i] === false ? 'desc' : 'asc'} onChange={(e) => set(cols, dirs.map((d, j) => (j === i ? e.target.value === 'asc' : d)))}>
            <option value="asc">A → Z / 1 → 9</option>
            <option value="desc">Z → A / 9 → 1</option>
          </Select>
          <IconBtn label={`Remove sort ${i + 1}`} onClick={() => set(cols.filter((_, j) => j !== i), dirs.filter((_, j) => j !== i))}>
            <IconTrash />
          </IconBtn>
        </div>
      ))}
      <Button
        variant="ghost"
        size="sm"
        className="btn-block"
        icon={<IconPlus />}
        onClick={() => {
          const next = input.find((c) => !cols.includes(c.name)) ?? input[0];
          set([...cols, next.name], [...dirs, true]);
        }}
      >
        Add sort column
      </Button>
    </>
  );
}

function SummarizeSettings({ node, columns, onChange }: InspectorProps) {
  const input = inputColumns(node, columns);
  if (input.length === 0) return <NeedsInput />;
  const groups = node.GroupByColumnIndexes ?? [];
  const fns = (node.GroupByFunctions ?? []).map((f) => String(f ?? GROUP_BY.Value));
  const aggs = node.AggFunctions ?? [];
  const aggCols = node.AggColumnIndexes ?? [];

  return (
    <>
      <h4 className="insp-subhead">Group by</h4>
      {groups.length === 0 && <p className="faint" style={{ fontSize: 12, marginBottom: 8 }}>No grouping — one row with overall totals.</p>}
      {groups.map((g, i) => {
        const isDate = isDateType(input[g]?.type);
        return (
          <div className="list-row-3" key={i}>
            <ColumnSelect label={`Group column ${i + 1}`} columns={input} value={g} onChange={(v) => onChange({ GroupByColumnIndexes: groups.map((x, j) => (j === i ? v ?? 0 : x)) })} />
            <Select aria-label={`Group by ${i + 1} as`} value={isDate ? fns[i] : GROUP_BY.Value} disabled={!isDate} onChange={(e) => onChange({ GroupByFunctions: fns.map((x, j) => (j === i ? e.target.value : x)) })}>
              {GROUP_FUNCTIONS.map((f) => (
                <option key={f.value} value={f.value}>
                  {f.label}
                </option>
              ))}
            </Select>
            <IconBtn label={`Remove group ${i + 1}`} onClick={() => onChange({ GroupByColumnIndexes: groups.filter((_, j) => j !== i), GroupByFunctions: fns.filter((_, j) => j !== i) })}>
              <IconTrash />
            </IconBtn>
          </div>
        );
      })}
      <Button variant="ghost" size="sm" icon={<IconPlus />} onClick={() => onChange({ GroupByColumnIndexes: [...groups, 0], GroupByFunctions: [...fns, GROUP_BY.Value] })}>
        Add grouping
      </Button>

      <div className="divider" style={{ margin: '14px 0' }} />
      <h4 className="insp-subhead">Calculations</h4>
      {aggs.map((f, i) => {
        const fnMeta = AGG_FUNCTIONS.find((a) => a.value === f);
        return (
          <div className={fnMeta?.needsColumn ? 'list-row-3' : 'list-row'} key={i} style={fnMeta?.needsColumn ? { gridTemplateColumns: '110px 1fr auto' } : undefined}>
            <Select aria-label={`Calculation ${i + 1}`} value={f} onChange={(e) => onChange({ AggFunctions: aggs.map((x, j) => (j === i ? e.target.value : x)) })}>
              {AGG_FUNCTIONS.map((a) => (
                <option key={a.value} value={a.value}>
                  {a.label}
                </option>
              ))}
            </Select>
            {fnMeta?.needsColumn && (
              <ColumnSelect
                label={`Column for calculation ${i + 1}`}
                columns={input}
                value={aggCols[i]}
                filter={aggNeedsNumber(f) ? (c) => isNumericType(c.type) : undefined}
                onChange={(v) => onChange({ AggColumnIndexes: aggs.map((_, j) => (j === i ? v ?? 0 : aggCols[j] ?? 0)) })}
              />
            )}
            <IconBtn label={`Remove calculation ${i + 1}`} onClick={() => onChange({ AggFunctions: aggs.filter((_, j) => j !== i), AggColumnIndexes: aggCols.filter((_, j) => j !== i) })}>
              <IconTrash />
            </IconBtn>
          </div>
        );
      })}
      <Button
        variant="ghost"
        size="sm"
        icon={<IconPlus />}
        onClick={() => {
          const firstNumeric = Math.max(0, input.findIndex((c) => isNumericType(c.type)));
          onChange({ AggFunctions: [...aggs, aggs.length === 0 ? AGG.Count : AGG.Total], AggColumnIndexes: [...aggs.map((_, j) => aggCols[j] ?? 0), firstNumeric] });
        }}
      >
        Add calculation
      </Button>
    </>
  );
}

function ExtractSettings({ node, columns, onChange }: InspectorProps) {
  const input = inputColumns(node, columns);
  if (input.length === 0) return <NeedsInput />;
  const start = EXTRACT_START.find((s) => s.value === node.StartType) ?? EXTRACT_START[0];
  const end = EXTRACT_END.find((s) => s.value === node.EndType) ?? EXTRACT_END[0];
  return (
    <>
      <Field label="From column">{(id) => <ColumnSelect id={id} columns={input} value={node.InputColumnIndex ?? 0} onChange={(v) => onChange({ InputColumnIndex: v ?? 0 })} />}</Field>
      <Field label="Start at">
        {(id) => (
          <Select id={id} value={start.value} onChange={(e) => onChange({ StartType: e.target.value })}>
            {EXTRACT_START.map((s) => (
              <option key={s.value} value={s.value}>
                {s.label}
              </option>
            ))}
          </Select>
        )}
      </Field>
      {start.needs === 'position' && (
        <Field label="Position (1 = first character)">{(id) => <Input id={id} inputMode="numeric" value={node.StartPosition ?? 1} onChange={(e) => onChange({ StartPosition: Number(e.target.value.replace(/[^\d]/g, '') || 1) })} />}</Field>
      )}
      {start.needs === 'search' && <Field label="Text to find">{(id) => <Input id={id} value={node.StartSearch ?? ''} onChange={(e) => onChange({ StartSearch: e.target.value })} />}</Field>}
      <Field label="End at">
        {(id) => (
          <Select id={id} value={end.value} onChange={(e) => onChange({ EndType: e.target.value })}>
            {EXTRACT_END.map((s) => (
              <option key={s.value} value={s.value}>
                {s.label}
              </option>
            ))}
          </Select>
        )}
      </Field>
      {end.needs === 'position' && (
        <Field label={end.value === 'SpecificLength' ? 'Number of characters' : 'Position'}>
          {(id) => <Input id={id} inputMode="numeric" value={node.EndPosition ?? 1} onChange={(e) => onChange({ EndPosition: Number(e.target.value.replace(/[^\d]/g, '') || 1) })} />}
        </Field>
      )}
      {end.needs === 'search' && <Field label="Text to find">{(id) => <Input id={id} value={node.EndSearch ?? ''} onChange={(e) => onChange({ EndSearch: e.target.value })} />}</Field>}
      <Field label="New column name">{(id) => <Input id={id} value={node.ResultColumnName ?? ''} onChange={(e) => onChange({ ResultColumnName: e.target.value })} />}</Field>
    </>
  );
}

function ChartSettings({ node, columns, onChange }: InspectorProps) {
  const input = inputColumns(node, columns);
  if (input.length === 0) return <NeedsInput />;
  const series = seriesIndexes(node, input);
  const pie = node.Type === 'Pie Chart';
  const box = node.Type === 'Box Plot';
  const single = pie || box;
  const scatter = node.Type === 'Scatter Chart';
  return (
    <>
      <Field label={pie ? 'Slice labels' : box ? 'Group by' : 'Horizontal axis'} hint={box ? 'Each different value gets a box, such as a status or region.' : undefined}>
        {(id) => (
          <Select id={id} value={node.HorizontalAxis ?? ''} onChange={(e) => onChange({ HorizontalAxis: e.target.value })}>
            <option value="">Choose a column…</option>
            {input.map((c, i) =>
              !scatter || isNumericType(c.type) || c.name === node.HorizontalAxis ? (
                <option key={i} value={c.name}>
                  {c.name}
                </option>
              ) : null
            )}
          </Select>
        )}
      </Field>
      <div className="field">
        <label>{pie ? 'Slice size' : box ? 'Values to summarise' : 'Values to plot'}</label>
        <div className="check-list">
          {input.map((c, i) =>
            isNumericType(c.type) || series.includes(i) ? (
              <label key={i}>
                <input
                  type={single ? 'radio' : 'checkbox'}
                  name={`series-${node.Id}`}
                  checked={series.includes(i)}
                  onChange={(e) =>
                    onChange({
                      Values1: undefined,
                      DataSeriesColumnIndexes: single ? [i] : e.target.checked ? [...series, i].sort((a, b) => a - b) : series.filter((x) => x !== i),
                    })
                  }
                />
                {c.name}
              </label>
            ) : null
          )}
        </div>
        {!input.some((c) => isNumericType(c.type)) && <span className="hint">{box ? 'No numeric columns reach this chart.' : 'No numeric columns reach this chart — add a Summarise node before it.'}</span>}
        {box && <span className="hint">The box holds the middle half of the values, with a line at the median. The whiskers reach the minimum and maximum.</span>}
      </div>
      {node.Type === 'Area Chart' && (
        <Field label="Several values" hint={node.Stacked ? 'Areas add up to a total: use it for parts of a whole.' : 'Each area starts at zero, so they can be compared.'}>
          {(id) => (
            <Select id={id} value={node.Stacked ? 'stacked' : 'overlapping'} onChange={(e) => onChange({ Stacked: e.target.value === 'stacked' })}>
              <option value="stacked">Stacked</option>
              <option value="overlapping">Overlapping</option>
            </Select>
          )}
        </Field>
      )}
      {scatter && (
        <Field label="Colour points by" hint="Optional: a column of categories, such as a status or region.">
          {(id) => <ColumnSelect id={id} columns={input} value={node.ColorColumnIndex} placeholder="None" onChange={(v) => onChange({ ColorColumnIndex: v })} />}
        </Field>
      )}
    </>
  );
}
