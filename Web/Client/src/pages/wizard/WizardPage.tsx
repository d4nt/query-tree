// Guided report wizard (design: wizard.html): 1 Table → 2 Columns → 3 Filter, sort &
// summarise → 4 Review. Every change re-runs the query for a live row count.
//
// The wizard's own choices are saved alongside the generated graph (definition keys
// `Builder: "wizard"` and `Wizard: {...}`; the Engine ignores both), so a wizard report
// reopens in the wizard. The generated graph is a plain linear Engine graph:
//   Data Table → (Join related table)* → Filter → Select → Summarise → Sort
import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints } from '../../lib/api';
import type { Connection, PreviewResults, Query, Table } from '../../lib/types';
import { useApp, usePageTitle } from '../../state/session';
import { Breadcrumbs, Topbar } from '../../layout/Shell';
import { Alert, Badge, Button, ErrorAlert, Field, IconBtn, Input, Loading, Select, Textarea, useToast } from '../../components/ui';
import { IconCheck, IconCheckCircle, IconPlus, IconSave, IconSearch, IconTrash, IconWand } from '../../components/icons';
import { ResultsGrid } from '../../components/results/ResultsGrid';
import { UnsavedChangesGuard } from '../../components/UnsavedChangesGuard';
import { AGG_FUNCTIONS, OPERATORS, createNode, operatorMeta, parseDefinition, relationshipsOf, serializeDefinition, toEngineNodes } from '../../lib/graph';
import type { CanvasNode, Relationship } from '../../lib/graph';
import { formatNumber, isDateType, isNumericType, pluralize } from '../../lib/util';

// ------------------------------------------------------------------ wizard model

/** A column of the joined data: table slot (0 = starting table) + column name. */
interface ColRef {
  t: number;
  c: string;
}

interface RelatedTable {
  table: string;
  kind: 'parent' | 'child';
  rel: Relationship;
}

interface WizardState {
  table: string;
  related: RelatedTable[];
  columns: ColRef[];
  filters: { col: ColRef | null; op: string; value: string }[];
  groups: { col: ColRef; fn: string }[];
  aggs: { fn: string; col: ColRef | null }[];
  sorts: { name: string; desc: boolean }[];
}

const EMPTY: WizardState = { table: '', related: [], columns: [], filters: [], groups: [], aggs: [], sorts: [] };

const sameCol = (a: ColRef | null | undefined, b: ColRef | null | undefined) => !!a && !!b && a.t === b.t && a.c === b.c;

function slotTables(w: WizardState): string[] {
  return [w.table, ...w.related.map((r) => r.table)];
}

/** Display label for a joined column: "orders.status" when more than one table is in play. */
function colLabel(w: WizardState, ref: ColRef) {
  return w.related.length ? `${slotTables(w)[ref.t]}.${ref.c}` : ref.c;
}

interface Built {
  nodes: CanvasNode[];
  outputId: string;
  /** Names of the final output columns (for the sort step). */
  outputColumns: string[];
  /** Columns after Select (before summarising), labels in pick order. */
  selectedLabels: string[];
}

function buildGraph(w: WizardState, tables: Table[]): Built | null {
  const byName = new Map(tables.map((t) => [t.displayName, t]));
  const slots = slotTables(w).map((n) => byName.get(n));
  if (!w.table || slots.some((t) => !t)) return null;

  // Joined column positions: starting table's columns, then each related table's.
  const offsets: number[] = [];
  let acc = 0;
  for (const t of slots) {
    offsets.push(acc);
    acc += t!.columns.length;
  }
  const indexOf = (ref: ColRef) => {
    const ci = slots[ref.t]?.columns.findIndex((c) => c.name === ref.c) ?? -1;
    return ci < 0 ? -1 : offsets[ref.t] + ci;
  };

  const nodes: CanvasNode[] = [];
  let x = 60;
  const place = (n: CanvasNode, y = 120) => {
    n.Left = x;
    n.Top = y;
    nodes.push(n);
    return n;
  };

  let last = place(createNode('Data Table', { x: 0, y: 0 }, [], nodes.map((x) => x.Id)), 120);
  last.Table = w.table;
  last.Name = w.table;
  w.related.forEach((r, i) => {
    const dt = createNode('Data Table', { x: 0, y: 0 }, [], nodes.map((x) => x.Id));
    dt.Table = r.table;
    dt.Name = r.table;
    dt.Left = x;
    dt.Top = 300 + i * 150;
    nodes.push(dt);
    x += 260;
    const join = place(createNode('Join', { x: 0, y: 0 }, [last.Id, dt.Id], nodes.map((x) => x.Id)), 120);
    join.JoinType = 'LeftOuter';
    // Left side columns come from whichever slot holds the key: the starting table for
    // direct relations.
    join.Table1Column = r.kind === 'parent' ? r.rel.childColumn : r.rel.parentColumn;
    join.Table2Column = r.kind === 'parent' ? r.rel.parentColumn : r.rel.childColumn;
    last = join;
  });

  const validFilters = w.filters.filter((f) => f.col && indexOf(f.col) >= 0 && (operatorMeta(f.op).needs === 'none' || f.value !== ''));
  if (validFilters.length) {
    x += 260;
    last = place(
      {
        ...createNode('Filter', { x: 0, y: 0 }, [last.Id], nodes.map((x) => x.Id)),
        Conditions: validFilters.map((f) => ({
          FilterColumnIndex: indexOf(f.col!),
          Operator: f.op,
          FilterCompareColumnIndex: null,
          FilterValue1: f.value,
          CaseSensitive: false,
        })),
      },
      120
    );
  }

  const picked = w.columns.filter((c) => indexOf(c) >= 0);
  if (picked.length === 0) return null;
  const labels = picked.map((c) => colLabel(w, c));
  // Same column name from two tables → disambiguate with "table.column".
  const plain = picked.map((c) => c.c);
  const aliases = picked.map((c, i) => (plain.filter((p) => p === c.c).length > 1 ? labels[i] : null));
  x += 260;
  last = place({ ...createNode('Select', { x: 0, y: 0 }, [last.Id], nodes.map((x) => x.Id)), IncludedColumnIndexes: picked.map(indexOf), ColumnAliases: aliases }, 120);
  const selectedNames = picked.map((c, i) => aliases[i] ?? c.c);
  let outputColumns = selectedNames;

  const pos = (ref: ColRef | null) => (ref ? picked.findIndex((p) => sameCol(p, ref)) : -1);
  const groups = w.groups.filter((g) => pos(g.col) >= 0);
  const aggs = w.aggs.filter((a) => a.fn === '1' || pos(a.col) >= 0);
  if (groups.length || aggs.length) {
    x += 260;
    const sum = place(
      {
        ...createNode('Summarize', { x: 0, y: 0 }, [last.Id], nodes.map((x) => x.Id)),
        GroupByColumnIndexes: groups.map((g) => pos(g.col)),
        GroupByFunctions: groups.map((g) => g.fn),
        AggFunctions: aggs.length ? aggs.map((a) => a.fn) : ['1'],
        AggColumnIndexes: aggs.length ? aggs.map((a) => Math.max(0, pos(a.col))) : [0],
      },
      120
    );
    last = sum;
    outputColumns = [
      ...groups.map((g) => {
        const n = selectedNames[pos(g.col)];
        return g.fn === '2' ? `${n} Month` : g.fn === '3' ? `${n} Year` : n;
      }),
      ...(aggs.length ? aggs : [{ fn: '1', col: null }]).map((a) =>
        a.fn === '1' ? 'Count' : `${AGG_FUNCTIONS.find((f) => f.value === a.fn)?.short} ${selectedNames[pos(a.col)]}`
      ),
    ];
  }

  const sorts = w.sorts.filter((s) => outputColumns.includes(s.name));
  if (sorts.length) {
    x += 260;
    last = place({ ...createNode('Sort', { x: 0, y: 0 }, [last.Id], nodes.map((x) => x.Id)), SortColumns: sorts.map((s) => s.name), SortDirections: sorts.map((s) => !s.desc) }, 120);
  }

  return { nodes, outputId: last.Id, outputColumns, selectedLabels: labels };
}

// ------------------------------------------------------------------ page

export default function WizardPage() {
  const params = useParams();
  const { pathname } = useLocation();
  const reportId = pathname.startsWith('/reports/') ? Number(params.id) : null;

  const report = useQuery({ queryKey: ['query', reportId], queryFn: () => endpoints.getQuery(reportId!), enabled: reportId != null });
  const connectionId = reportId != null ? report.data?.connectionId : Number(params.id);
  const conn = useQuery({ queryKey: ['connection', connectionId], queryFn: () => endpoints.getConnection(connectionId!), enabled: connectionId != null });
  const tables = useQuery({ queryKey: ['tables', connectionId], queryFn: () => endpoints.connectionTables(connectionId!), enabled: connectionId != null, staleTime: 5 * 60_000 });
  usePageTitle(report.data ? `Edit ${report.data.name}` : 'New report');

  const error = report.error ?? conn.error ?? tables.error;
  if (error) return <main className="page page-mid"><ErrorAlert error={error} title="Couldn't open the wizard" /></main>;
  if ((reportId != null && report.isPending) || conn.isPending) return <main className="page page-mid"><Loading /></main>;
  if (!conn.data!.permissions.canModifyQuery) {
    return (
      <main className="page page-mid">
        <Alert tone="warning" title="You can view reports on this database, but not build them">
          Ask an administrator of <strong>{conn.data!.name}</strong> for the Report Builder role.
        </Alert>
      </main>
    );
  }
  if (tables.isPending) return <main className="page page-mid"><Loading label="Connecting to your database…" /></main>;
  return <Wizard key={reportId ?? 'new'} reportId={reportId} report={report.data ?? null} connection={conn.data!} tables={tables.data!} />;
}

const STEPS = ['Table', 'Columns', 'Filter, sort & summarise', 'Review'];

function Wizard({ reportId, report, connection, tables }: { reportId: number | null; report: Query | null; connection: Connection; tables: Table[] }) {
  const { settings } = useApp();
  const navigate = useNavigate();
  const toast = useToast();
  const qc = useQueryClient();

  const saved = useMemo(() => {
    const def = parseDefinition(report?.queryDefinition);
    return def?.Builder === 'wizard' && def.Wizard ? (def.Wizard as WizardState) : null;
  }, [report]);

  const [w, setW] = useState<WizardState>(saved ?? EMPTY);
  const [step, setStep] = useState(saved ? 3 : 0);
  const [name, setName] = useState(report?.name ?? '');
  const [description, setDescription] = useState(report?.description ?? '');
  const [dirty, setDirty] = useState(false);
  const [nameError, setNameError] = useState(false);
  const nameRef = useRef<HTMLInputElement>(null);

  const update = (fn: (w: WizardState) => WizardState) => {
    setW(fn);
    setDirty(true);
  };

  const built = useMemo(() => buildGraph(w, tables), [w, tables]);

  // Live preview of the current graph (debounced).
  const previewKey = built ? JSON.stringify(toEngineNodes(built.nodes).map(({ Left: _l, Top: _t, Id: _i, Inputs: _in, ...r }) => r)) : null;
  const [debounced, setDebounced] = useState(previewKey);
  useEffect(() => {
    const t = setTimeout(() => setDebounced(previewKey), 400);
    return () => clearTimeout(t);
  }, [previewKey]);
  const preview = useQuery({
    queryKey: ['wizard-preview', connection.id, debounced],
    enabled: !!built && !!debounced && debounced === previewKey,
    retry: false,
    staleTime: 60_000,
    queryFn: () => endpoints.preview(connection.id, toEngineNodes(built!.nodes), built!.outputId, 0, 200),
  });

  const save = useMutation({
    mutationFn: async (then: 'view' | 'stay') => {
      if (!built) throw new ApiError('validation', 400, 'Choose a table and at least one column first.');
      const queryDefinition = serializeDefinition(built.nodes, built.outputId, { Builder: 'wizard', Wizard: w });
      const payload = { name: name.trim(), description: description.trim() || null, queryDefinition };
      const q = reportId != null ? await endpoints.updateQuery(reportId, payload) : await endpoints.createQuery({ connectionId: connection.id, ...payload });
      return { q, then };
    },
    onSuccess: ({ q, then }) => {
      setDirty(false);
      qc.setQueryData(['query', q.id], q);
      qc.invalidateQueries({ queryKey: ['queries', connection.id] });
      qc.invalidateQueries({ queryKey: ['connections'] });
      qc.removeQueries({ queryKey: ['results', q.id] });
      toast(`Saved “${q.name}”`);
      setTimeout(() => navigate(then === 'view' ? `/reports/${q.id}` : `/reports/${q.id}/wizard`, { replace: then !== 'view' }));
    },
  });

  function trySave(then: 'view' | 'stay') {
    if (!name.trim()) {
      setNameError(true);
      nameRef.current?.focus();
      return;
    }
    save.mutate(then);
  }

  const canNext = step === 0 ? !!w.table : step === 1 ? w.columns.length > 0 : true;
  const title = name || report?.name || 'New report';

  return (
    <main className="page page-mid">
      <UnsavedChangesGuard when={dirty && !save.isPending} />
      <Topbar>
        <Breadcrumbs
          items={[
            { label: 'My databases', to: '/' },
            { label: connection.name, to: `/databases/${connection.id}` },
            { label: title, to: reportId != null ? `/reports/${reportId}` : undefined },
          ]}
        />
        <span className="spacer" />
        <Badge tone="primary">
          <IconWand /> Guided wizard
        </Badge>
        {settings.allowAdvancedQuery && (
          <Link className="badge" to={reportId != null ? `/reports/${reportId}/builder` : `/databases/${connection.id}/builder`} title="Open in the visual node builder">
            Switch to visual builder
          </Link>
        )}
        {dirty && (
          <Badge tone="warning" dot>
            Unsaved
          </Badge>
        )}
        <Button size="sm" icon={<IconSave />} onClick={() => trySave('stay')} loading={save.isPending} disabled={!built}>
          Save as draft
        </Button>
      </Topbar>

      <div className="page-head" style={{ marginBottom: 8 }}>
        <div className="grow">
          <h1>{reportId != null ? 'Edit report' : 'New report'}</h1>
          <p className="subtitle">Build it step by step — you'll see how many rows match at every stage before saving.</p>
        </div>
        <Field label="Report name" error={nameError && !name.trim() ? 'Give the report a name.' : undefined} style={{ marginBottom: 0, minWidth: 280 }}>
          {(id) => (
            <Input
              id={id}
              ref={nameRef}
              value={name}
              onChange={(e) => {
                setName(e.target.value);
                setDirty(true);
              }}
              placeholder="e.g. Monthly revenue by customer"
              invalid={nameError && !name.trim()}
            />
          )}
        </Field>
      </div>

      <ol className="steps" style={{ marginTop: 18, listStyle: 'none' }} aria-label="Progress">
        {STEPS.map((label, i) => (
          <li key={label} style={{ display: 'contents' }}>
            {i > 0 && <div className={`step-line ${i <= step ? 'done' : ''}`} aria-hidden="true" />}
            <button
              type="button"
              className={`step ${i < step ? 'done' : i === step ? 'current' : ''}`}
              style={{ background: 'none', border: 'none', cursor: i <= step || (i === step + 1 && canNext) ? 'pointer' : 'default', font: 'inherit', padding: 0 }}
              aria-current={i === step ? 'step' : undefined}
              disabled={i > step && !(i === step + 1 && canNext) && !(saved && built)}
              onClick={() => setStep(i)}
            >
              <span className="step-num">{i < step ? <IconCheck width={13} height={13} /> : i + 1}</span>
              <span className="step-label">{label}</span>
            </button>
          </li>
        ))}
      </ol>

      <FeedbackBar built={!!built} preview={preview} />

      {step === 0 && <TableStep w={w} tables={tables} update={update} />}
      {step === 1 && <ColumnsStep w={w} tables={tables} update={update} />}
      {step === 2 && <RefineStep w={w} tables={tables} update={update} built={built} />}
      {step === 3 && (
        <ReviewStep
          w={w}
          built={built}
          preview={preview.data}
          description={description}
          onDescription={(v) => {
            setDescription(v);
            setDirty(true);
          }}
          saveError={save.error}
        />
      )}

      {step > 0 && step < 3 && w.table && (
        <div className="card" style={{ marginTop: 16 }}>
          <div className="recap">
            <IconCheckCircle />
            <strong style={{ fontSize: 13.5 }}>Step{step > 1 ? `s 1–${step}` : ' 1'} complete</strong>
            <span className="faint" style={{ fontSize: 12.5 }}>
              Starting table <strong>{w.table}</strong>
              {w.related.length > 0 && <> + related <strong>{w.related.map((r) => r.table).join(', ')}</strong></>}
              {step > 1 && <> ({pluralize(w.columns.length, 'column')} included)</>}
            </span>
            <span className="spacer" />
            <Button variant="ghost" size="sm" onClick={() => setStep(0)}>
              Change
            </Button>
          </div>
        </div>
      )}

      <div className="row" style={{ justifyContent: 'flex-end', gap: 10, marginTop: 20 }}>
        {step > 0 && (
          <Button onClick={() => setStep(step - 1)}>
            ← Back to {STEPS[step - 1].toLowerCase()}
          </Button>
        )}
        {step < 3 ? (
          <Button variant="primary" size="lg" disabled={!canNext} onClick={() => setStep(step + 1)}>
            Continue to {STEPS[step + 1].toLowerCase()} →
          </Button>
        ) : (
          <Button variant="primary" size="lg" onClick={() => trySave('view')} loading={save.isPending} disabled={!built}>
            Save &amp; view report
          </Button>
        )}
      </div>
    </main>
  );
}

function FeedbackBar({ built, preview }: { built: boolean; preview: ReturnType<typeof useQuery<PreviewResults>> }) {
  if (!built) {
    return (
      <div className="feedback-bar">
        <span style={{ fontSize: 13 }} className="muted">
          Pick a table and columns to see live row counts.
        </span>
      </div>
    );
  }
  if (preview.isError) {
    const e = preview.error;
    return (
      <div className="feedback-bar error" role="alert">
        <span style={{ fontSize: 13, fontWeight: 600, color: 'var(--danger)' }}>
          {e instanceof ApiError && e.code === 'upstream_error' ? 'The database rejected this query' : 'This step needs attention'}
        </span>
        <span className="muted" style={{ fontSize: 12.5 }}>{e instanceof Error ? e.message : ''}</span>
      </div>
    );
  }
  const busy = preview.isFetching || !preview.data;
  return (
    <div className="feedback-bar" aria-live="polite">
      {busy && <span className="spinner" aria-hidden="true" />}
      <span style={{ fontSize: 13, fontWeight: 600 }}>{busy ? 'Building your report…' : 'Report is up to date'}</span>
      <span className="spacer" />
      {preview.data && (
        <span style={{ fontSize: 12.5, color: 'var(--text-2)' }}>
          {busy ? 'Last run: ' : ''}
          <span className="n">{formatNumber(preview.data.rowCount)} rows</span>&nbsp;· {formatNumber(preview.data.elapsedMs)} ms
        </span>
      )}
    </div>
  );
}

// ------------------------------------------------------------------ step 1: table

function TableStep({ w, tables, update }: { w: WizardState; tables: Table[]; update: (fn: (w: WizardState) => WizardState) => void }) {
  const [filter, setFilter] = useState('');
  const visible = tables.filter((t) => t.displayName.toLowerCase().includes(filter.trim().toLowerCase()));
  const rel = w.table ? relationshipsOf(w.table, tables) : { parents: [], children: [] };
  const options: RelatedTable[] = [
    ...rel.parents.map((r) => ({ table: r.parentTable, kind: 'parent' as const, rel: r })),
    ...rel.children.map((r) => ({ table: r.childTable, kind: 'child' as const, rel: r })),
  ].filter((o) => o.table !== w.table);
  const isOn = (o: RelatedTable) => w.related.some((r) => r.table === o.table && r.rel.childColumn === o.rel.childColumn && r.kind === o.kind);

  function choose(table: string) {
    update((s) => (s.table === table ? s : { ...EMPTY, table, columns: defaultColumns(table, tables) }));
  }

  return (
    <div className="card card-pad" style={{ padding: '20px 22px' }}>
      <div className="row" style={{ justifyContent: 'space-between', marginBottom: 12 }}>
        <h2>1 · Choose a starting table</h2>
        <label className="search search-box" style={{ maxWidth: 240 }}>
          <IconSearch />
          <input placeholder="Filter tables…" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Filter tables" />
        </label>
      </div>
      <div className="table-pick" role="radiogroup" aria-label="Starting table">
        {visible.map((t) => (
          <button
            key={t.displayName}
            type="button"
            role="radio"
            aria-checked={w.table === t.displayName}
            className={`option-card ${w.table === t.displayName ? 'selected' : ''}`}
            onClick={() => choose(t.displayName)}
          >
            <span className="radio" />
            <span>
              <span className="t" style={{ display: 'block' }}>{t.displayName}</span>
              <span className="d">{pluralize(t.columns.length, 'column')}</span>
            </span>
          </button>
        ))}
      </div>

      {w.table && (
        <>
          <div className="divider" />
          <h3 style={{ marginBottom: 4 }}>Pull in data from related tables</h3>
          <p className="faint" style={{ fontSize: 12.5, marginBottom: 12 }}>
            {options.length ? `Tables linked to ${w.table} by a foreign key. Their columns become available in the next step.` : `No related tables were found for ${w.table}.`}
          </p>
          <div className="related-list">
            {options.map((o) => (
              <label className="related-item" key={`${o.kind}${o.table}${o.rel.childColumn}`}>
                <input
                  type="checkbox"
                  checked={isOn(o)}
                  onChange={(e) =>
                    update((s) => {
                      if (e.target.checked) return { ...s, related: [...s.related, o] };
                      // Drop the table and anything that referred to its columns (slots shift).
                      const idx = s.related.findIndex((r) => r.table === o.table && r.kind === o.kind && r.rel.childColumn === o.rel.childColumn) + 1;
                      const shift = (c: ColRef | null) => (!c ? c : c.t === idx ? null : c.t > idx ? { ...c, t: c.t - 1 } : c);
                      return {
                        ...s,
                        related: s.related.filter((_, i) => i + 1 !== idx),
                        columns: s.columns.map(shift).filter(Boolean) as ColRef[],
                        filters: s.filters.map((f) => ({ ...f, col: shift(f.col) })).filter((f) => f.col),
                        groups: s.groups.map((g) => ({ ...g, col: shift(g.col)! })).filter((g) => g.col),
                        aggs: s.aggs.map((a) => ({ ...a, col: shift(a.col) })).filter((a) => a.fn === '1' || a.col),
                      };
                    })
                  }
                />
                <span className="grow">
                  <strong>{o.table}</strong>{' '}
                  <span className="faint" style={{ fontSize: 12 }}>
                    {o.kind === 'parent' ? `each ${w.table} row has one ${o.table}` : `each ${w.table} row may have many ${o.table}`} · {o.rel.childTable}.{o.rel.childColumn} = {o.rel.parentTable}.
                    {o.rel.parentColumn}
                  </span>
                </span>
                <Badge tone={o.kind === 'parent' ? 'info' : 'warning'}>{o.kind === 'parent' ? 'many : 1' : '1 : many'}</Badge>
              </label>
            ))}
          </div>
        </>
      )}
    </div>
  );
}

/** Starting selection: the table's non-key columns (like the legacy wizard). */
function defaultColumns(table: string, tables: Table[]): ColRef[] {
  const t = tables.find((x) => x.displayName === table);
  if (!t) return [];
  const useful = t.columns.filter((c) => !c.isPrimaryKey && !c.referencesTable);
  return (useful.length ? useful : t.columns).map((c) => ({ t: 0, c: c.name }));
}

// ------------------------------------------------------------------ step 2: columns

function ColumnsStep({ w, tables, update }: { w: WizardState; tables: Table[]; update: (fn: (w: WizardState) => WizardState) => void }) {
  const slots = slotTables(w).map((n) => tables.find((t) => t.displayName === n));
  const toggle = (ref: ColRef, on: boolean) =>
    update((s) => ({ ...s, columns: on ? [...s.columns, ref] : s.columns.filter((c) => !sameCol(c, ref)) }));

  return (
    <div className="card card-pad" style={{ padding: '20px 22px' }}>
      <div className="row" style={{ justifyContent: 'space-between', marginBottom: 12 }}>
        <h2>2 · Choose which columns to include</h2>
        <span className="faint" style={{ fontSize: 12.5 }}>{pluralize(w.columns.length, 'column')} selected</span>
      </div>
      {slots.map((t, slot) =>
        t ? (
          <div className="col-group" key={slot}>
            <div className="col-group-head">
              <strong>{t.displayName}</strong>
              <span className="faint" style={{ fontSize: 12 }}>{slot === 0 ? 'starting table' : 'related table'}</span>
              <span className="spacer" />
              <Button variant="ghost" size="sm" onClick={() => update((s) => ({ ...s, columns: [...s.columns.filter((c) => c.t !== slot), ...t.columns.map((c) => ({ t: slot, c: c.name }))] }))}>
                All
              </Button>
              <Button variant="ghost" size="sm" onClick={() => update((s) => ({ ...s, columns: s.columns.filter((c) => c.t !== slot) }))}>
                None
              </Button>
            </div>
            {t.columns.map((c) => {
              const ref = { t: slot, c: c.name };
              return (
                <label className="col-check" key={c.name}>
                  <input type="checkbox" checked={w.columns.some((x) => sameCol(x, ref))} onChange={(e) => toggle(ref, e.target.checked)} />
                  {c.name}
                  <span className="col-type">
                    {c.dataType}
                    {c.isPrimaryKey ? ' · PK' : c.referencesTable ? ' · FK' : ''}
                  </span>
                </label>
              );
            })}
          </div>
        ) : null
      )}
      {w.columns.length === 0 && <Alert tone="warning">Choose at least one column.</Alert>}
    </div>
  );
}

// ------------------------------------------------------------------ step 3: filter, sort, summarise

function RefineStep({ w, tables, update, built }: { w: WizardState; tables: Table[]; update: (fn: (w: WizardState) => WizardState) => void; built: Built | null }) {
  const slots = slotTables(w).map((n) => tables.find((t) => t.displayName === n));
  const typeOf = (ref: ColRef | null) => (ref ? slots[ref.t]?.columns.find((c) => c.name === ref.c)?.dataType : undefined);
  // Filters may use any column of the joined data; grouping/aggregates use the chosen columns.
  const allCols: ColRef[] = slots.flatMap((t, slot) => (t ? t.columns.map((c) => ({ t: slot, c: c.name })) : []));
  const key = (r: ColRef | null) => (r ? `${r.t}:${r.c}` : '');
  const fromKey = (k: string): ColRef | null => {
    if (!k) return null;
    const i = k.indexOf(':');
    return { t: Number(k.slice(0, i)), c: k.slice(i + 1) };
  };
  const summarising = w.groups.length > 0 || w.aggs.length > 0;

  return (
    <div className="card card-pad" style={{ padding: '20px 22px' }}>
      <h2 style={{ marginBottom: 12 }}>3 · Filter, sort &amp; summarise</h2>

      <h3>Filters</h3>
      <p className="faint" style={{ fontSize: 12.5, margin: '4px 0 12px' }}>
        Only rows meeting <em>all</em> conditions are included. Changes re-run the query so you always see real row counts.
      </p>
      {w.filters.map((f, i) => {
        const type = typeOf(f.col);
        const isDate = isDateType(type);
        const isNum = isNumericType(type);
        const op = operatorMeta(f.op);
        const set = (patch: Partial<WizardState['filters'][number]>) => update((s) => ({ ...s, filters: s.filters.map((x, j) => (j === i ? { ...x, ...patch } : x)) }));
        return (
          <div className="cond-row" key={i}>
            <Select aria-label={`Filter ${i + 1} column`} value={key(f.col)} onChange={(e) => set({ col: fromKey(e.target.value) })}>
              <option value="">Choose a column…</option>
              {allCols.map((c) => (
                <option key={key(c)} value={key(c)}>
                  {colLabel(w, c)}
                </option>
              ))}
            </Select>
            <Select aria-label={`Filter ${i + 1} operator`} value={f.op} onChange={(e) => set({ op: e.target.value })}>
              {OPERATORS.filter((o) => ((!o.dateOnly || isDate) && (!o.textOnly || (!isDate && !isNum))) || o.value === f.op).map((o) => (
                <option key={o.value} value={o.value}>
                  {o.label}
                </option>
              ))}
            </Select>
            {op.needs === 'none' ? (
              <span className="faint" style={{ fontSize: 12 }}>no value needed</span>
            ) : (
              <Input
                aria-label={`Filter ${i + 1} value`}
                type={isDate && op.needs === 'value' ? 'date' : 'text'}
                inputMode={op.needs === 'days' || isNum ? 'numeric' : undefined}
                placeholder={op.needs === 'days' ? 'number of days' : 'value'}
                value={f.value}
                onChange={(e) => set({ value: op.needs === 'days' ? e.target.value.replace(/[^\d]/g, '') : e.target.value })}
              />
            )}
            <IconBtn label={`Remove filter ${i + 1}`} className="remove" onClick={() => update((s) => ({ ...s, filters: s.filters.filter((_, j) => j !== i) }))}>
              <IconTrash />
            </IconBtn>
          </div>
        );
      })}
      <Button variant="ghost" size="sm" icon={<IconPlus />} onClick={() => update((s) => ({ ...s, filters: [...s.filters, { col: s.columns[0] ?? null, op: 'EqualTo', value: '' }] }))}>
        Add condition
      </Button>

      <div className="divider" />
      <div className="row" style={{ justifyContent: 'space-between', marginBottom: 12 }}>
        <h3>Summarise (group by)</h3>
        <Badge tone="info" dot>
          turns many rows into one row per group
        </Badge>
      </div>
      {w.groups.map((g, i) => {
        const isDate = isDateType(typeOf(g.col));
        return (
          <div className="agg-row" key={`g${i}`}>
            <Select aria-label={`Group ${i + 1} column`} value={key(g.col)} onChange={(e) => update((s) => ({ ...s, groups: s.groups.map((x, j) => (j === i ? { ...x, col: fromKey(e.target.value)! } : x)) }))}>
              {w.columns.map((c) => (
                <option key={key(c)} value={key(c)}>
                  One row per {colLabel(w, c)}
                </option>
              ))}
            </Select>
            <Select aria-label={`Group ${i + 1} granularity`} value={isDate ? g.fn : '1'} disabled={!isDate} onChange={(e) => update((s) => ({ ...s, groups: s.groups.map((x, j) => (j === i ? { ...x, fn: e.target.value } : x)) }))}>
              <option value="1">exact value</option>
              <option value="2">by month</option>
              <option value="3">by year</option>
            </Select>
            <IconBtn label={`Remove grouping ${i + 1}`} className="remove" onClick={() => update((s) => ({ ...s, groups: s.groups.filter((_, j) => j !== i) }))}>
              <IconTrash />
            </IconBtn>
          </div>
        );
      })}
      {w.aggs.map((a, i) => {
        const fn = AGG_FUNCTIONS.find((f) => f.value === a.fn);
        return (
          <div className="agg-row" key={`a${i}`}>
            <Select aria-label={`Calculation ${i + 1}`} value={a.fn} onChange={(e) => update((s) => ({ ...s, aggs: s.aggs.map((x, j) => (j === i ? { ...x, fn: e.target.value } : x)) }))}>
              {AGG_FUNCTIONS.map((f) => (
                <option key={f.value} value={f.value}>
                  {f.label}
                </option>
              ))}
            </Select>
            {fn?.needsColumn ? (
              <Select aria-label={`Calculation ${i + 1} column`} value={key(a.col)} onChange={(e) => update((s) => ({ ...s, aggs: s.aggs.map((x, j) => (j === i ? { ...x, col: fromKey(e.target.value) } : x)) }))}>
                <option value="">of column…</option>
                {w.columns
                  .filter((c) => a.fn === '3' || a.fn === '4' || isNumericType(typeOf(c)))
                  .map((c) => (
                    <option key={key(c)} value={key(c)}>
                      of {colLabel(w, c)}
                    </option>
                  ))}
              </Select>
            ) : (
              <span className="faint" style={{ fontSize: 12 }}>number of rows in each group</span>
            )}
            <IconBtn label={`Remove calculation ${i + 1}`} className="remove" onClick={() => update((s) => ({ ...s, aggs: s.aggs.filter((_, j) => j !== i) }))}>
              <IconTrash />
            </IconBtn>
          </div>
        );
      })}
      <div className="row" style={{ gap: 6 }}>
        <Button variant="ghost" size="sm" icon={<IconPlus />} disabled={w.columns.length === 0} onClick={() => update((s) => ({ ...s, groups: [...s.groups, { col: s.columns[0], fn: '1' }] }))}>
          Add grouping
        </Button>
        <Button
          variant="ghost"
          size="sm"
          icon={<IconPlus />}
          onClick={() =>
            update((s) => {
              const numeric = s.columns.find((c) => isNumericType(typeOf(c)));
              return { ...s, aggs: [...s.aggs, s.aggs.length === 0 || !numeric ? { fn: '1', col: null } : { fn: '2', col: numeric }] };
            })
          }
        >
          Add calculation
        </Button>
      </div>
      {summarising && w.aggs.length === 0 && <p className="faint" style={{ fontSize: 12, marginTop: 8 }}>A row count is added automatically when you group without a calculation.</p>}

      <div className="divider" />
      <h3 style={{ marginBottom: 12 }}>Sort results</h3>
      {w.sorts.map((s, i) => (
        <div className="sort-row" key={i}>
          <Select aria-label={`Sort ${i + 1} column`} value={s.name} onChange={(e) => update((st) => ({ ...st, sorts: st.sorts.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)) }))}>
            {!(built?.outputColumns ?? []).includes(s.name) && <option value={s.name}>{s.name} (no longer in the report)</option>}
            {(built?.outputColumns ?? []).map((c) => (
              <option key={c} value={c}>
                {c}
                {summarising ? ' (summarised)' : ''}
              </option>
            ))}
          </Select>
          <Select aria-label={`Sort ${i + 1} direction`} value={s.desc ? 'desc' : 'asc'} onChange={(e) => update((st) => ({ ...st, sorts: st.sorts.map((x, j) => (j === i ? { ...x, desc: e.target.value === 'desc' } : x)) }))}>
            <option value="asc">Ascending</option>
            <option value="desc">Descending</option>
          </Select>
          <IconBtn label={`Remove sort ${i + 1}`} className="remove" onClick={() => update((st) => ({ ...st, sorts: st.sorts.filter((_, j) => j !== i) }))}>
            <IconTrash />
          </IconBtn>
        </div>
      ))}
      <Button
        variant="ghost"
        size="sm"
        icon={<IconPlus />}
        disabled={!built}
        onClick={() => update((s) => ({ ...s, sorts: [...s.sorts, { name: built!.outputColumns.find((c) => !s.sorts.some((x) => x.name === c)) ?? built!.outputColumns[0], desc: false }] }))}
      >
        Add sort
      </Button>
    </div>
  );
}

// ------------------------------------------------------------------ step 4: review

function ReviewStep({
  w,
  built,
  preview,
  description,
  onDescription,
  saveError,
}: {
  w: WizardState;
  built: Built | null;
  preview: PreviewResults | undefined;
  description: string;
  onDescription: (v: string) => void;
  saveError: unknown;
}) {
  const [page, setPage] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  return (
    <>
      {saveError != null && <div className="mb-16"><ErrorAlert error={saveError} title="The report wasn't saved" /></div>}
      <div className="card card-pad" style={{ padding: '20px 22px', marginBottom: 16 }}>
        <h2 style={{ marginBottom: 12 }}>4 · Review</h2>
        <div className="grid grid-2" style={{ alignItems: 'start' }}>
          <ul className="muted" style={{ fontSize: 13, paddingLeft: 18, lineHeight: 1.8 }}>
            <li>
              From <strong>{w.table}</strong>
              {w.related.length > 0 && <> with {w.related.map((r) => r.table).join(', ')}</>}
            </li>
            <li>{pluralize(w.columns.length, 'column')}</li>
            {w.filters.length > 0 && <li>{pluralize(w.filters.length, 'filter condition')}</li>}
            {(w.groups.length > 0 || w.aggs.length > 0) && (
              <li>Summarised{w.groups.length ? ` by ${w.groups.map((g) => colLabel(w, g.col)).join(', ')}` : ''}</li>
            )}
            {w.sorts.length > 0 && <li>Sorted by {w.sorts.map((s) => `${s.name} ${s.desc ? '↓' : '↑'}`).join(', ')}</li>}
          </ul>
          <Field label="Description" hint="Shown to people who open the report.">
            {(id) => <Textarea id={id} rows={3} value={description} onChange={(e) => onDescription(e.target.value)} placeholder="Optional — what the report shows" />}
          </Field>
        </div>
      </div>
      {!built ? (
        <Alert tone="warning">Choose a table and at least one column to see the result.</Alert>
      ) : preview ? (
        <div className="card">
          <ResultsGrid
            data={preview}
            mode="client"
            page={page}
            pageSize={pageSize}
            onPage={setPage}
            onPageSize={(n) => {
              setPageSize(n);
              setPage(0);
            }}
            toolbarExtra={preview.rowCount > preview.rows.length && <span className="faint" style={{ fontSize: 12 }}>previewing the first {preview.rows.length} rows</span>}
          />
        </div>
      ) : (
        <div className="card card-pad">
          <Loading label="Building your report…" />
        </div>
      )}
    </>
  );
}

