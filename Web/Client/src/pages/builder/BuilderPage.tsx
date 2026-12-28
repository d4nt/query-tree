// Visual node builder (design: builder.html): palette | canvas | inspector, run bar,
// live preview and generated SQL. Edits the same Engine graph the legacy builder did.
import { lazy, Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { DragEvent } from 'react';
import { Link, Navigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import {
  ReactFlow,
  ReactFlowProvider,
  Background,
  BackgroundVariant,
  MarkerType,
  NodeChangeset,
  useReactFlow,
  useViewport,
} from '@xyflow/react';
import type { Connection as FlowConnection, Edge, EdgeChangeset } from '@xyflow/react';
import '@xyflow/react/dist/base.css';
import { endpoints, errorMessage } from '../../lib/api';
import type { NodeType, PreviewResults, Table } from '../../lib/types';
import { useApp } from '../../state/session';
import { useDebouncedValue } from '../../lib/hooks';
import { ReportEditorGate, useReportEditorData, useSaveReport } from '../reports/reportEditor';
import type { LoadedEditor } from '../reports/reportEditor';
import { Breadcrumbs, Topbar } from '../../layout/Shell';
import { Alert, Badge, Button, ErrorAlert, Field, IconBtn, Input, Loading, Modal, Select, Textarea, useToast } from '../../components/ui';
import { IconAlert, IconCode, IconFit, IconGraph, IconPlay, IconSave, IconTable, IconX, IconZoomIn, IconZoomOut } from '../../components/icons';
import { ResultsGrid } from '../../components/results/ResultsGrid';
import { SqlBox } from '../../components/SqlBox';
import { UnsavedChangesGuard } from '../../components/UnsavedChangesGuard';
import {
  NODE_META,
  PALETTE,
  chartSpec,
  computeColumns,
  connect,
  createNode,
  describeNode,
  disconnect as disconnectInput,
  fromEngineNodes,
  initialInputs,
  insertRelated,
  parseDefinition,
  removeNode as removeNodeFrom,
  moveColumns,
  outputMove,
  serializeDefinition,
  toEngineNodes,
  upstreamOf,
  validateNodes,
  wouldCycle,
} from '../../lib/graph';
import type { CanvasNode, ChartSpec, Relationship } from '../../lib/graph';
import { dbType, formatNumber, slugify } from '../../lib/util';
import { NodeCard } from './NodeCard';
import type { FlowNode } from './NodeCard';
import { Inspector } from './Inspector';

const ChartView = lazy(() => import('../../components/results/ChartView'));
const nodeTypes = { qt: NodeCard };
const PREVIEW_ROWS = 200;
const DRAG_MIME = 'application/x-querytree-node';

export default function BuilderPage() {
  return (
    <ReactFlowProvider>
      <Builder />
    </ReactFlowProvider>
  );
}

function Builder() {
  const { settings } = useApp();
  const data = useReportEditorData();

  // New reports go to the wizard when the site has the advanced builder switched off.
  if (data.reportId == null && !settings.allowAdvancedQuery) return <Navigate to={`/databases/${data.connectionId}/reports/new`} replace />;

  return (
    <ReportEditorGate data={data} editorName="builder" pageClassName="page">
      {(loaded) => <BuilderLoaded key={loaded.reportId ?? 'new'} {...loaded} />}
    </ReportEditorGate>
  );
}

type PreviewState =
  | { state: 'closed' }
  | { state: 'loading'; nodeId: string }
  | { state: 'ready'; nodeId: string; result: PreviewResults; chart: ChartSpec | null }
  | { state: 'error'; nodeId: string; error: unknown }
  | { state: 'invalid'; nodeId: string; issues: string[] };

function BuilderLoaded({
  reportId,
  report,
  connection,
  tables,
}: LoadedEditor) {
  const toast = useToast();
  const flow = useReactFlow();
  const wrapRef = useRef<HTMLDivElement>(null);

  // ---------------------------------------------------------------- graph state
  const initial = useMemo(() => {
    const def = parseDefinition(report?.queryDefinition);
    return def ? { nodes: fromEngineNodes(def.Nodes), output: def.SelectedNodeId } : { nodes: [] as CanvasNode[], output: '' };
  }, [report]);

  const [nodes, setNodes] = useState<CanvasNode[]>(initial.nodes);
  const [outputId, setOutputId] = useState<string>(initial.output);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [selectedEdge, setSelectedEdge] = useState<string | null>(null);
  const [dirty, setDirty] = useState(false);
  const [name, setName] = useState(report?.name ?? '');
  const [description, setDescription] = useState(report?.description ?? '');
  const [preview, setPreview] = useState<PreviewState>({ state: 'closed' });
  const [lastRun, setLastRun] = useState<{ rows: number; ms: number } | null>(null);
  const [showSave, setShowSave] = useState(false);
  const [showSql, setShowSql] = useState(false);

  const columns = useMemo(() => computeColumns(nodes, tables), [nodes, tables]);
  const issues = useMemo(() => validateNodes(nodes, tables, columns), [nodes, tables, columns]);
  const issuesByNode = useMemo(() => {
    const m = new Map<string, string[]>();
    for (const i of issues) m.set(i.nodeId, [...(m.get(i.nodeId) ?? []), i.message]);
    return m;
  }, [issues]);
  const selected = nodes.find((n) => n.Id === selectedId) ?? null;
  const effectiveOutput = nodes.some((n) => n.Id === outputId) ? outputId : nodes[nodes.length - 1]?.Id ?? '';

  const mutate = useCallback((fn: (ns: CanvasNode[]) => CanvasNode[]) => {
    setNodes(fn);
    setDirty(true);
  }, []);

  // When an edit moves a node's output columns (Select, Summarise), the position-based settings
  // of the nodes after it move with them, so they keep pointing at the same columns.
  const updateNode = useCallback(
    (id: string, patch: Partial<CanvasNode> | ((n: CanvasNode) => Partial<CanvasNode>)) =>
      mutate((ns) => {
        const before = ns.find((n) => n.Id === id);
        if (!before) return ns;
        const after = { ...before, ...(typeof patch === 'function' ? patch(before) : patch) };
        const next = ns.map((n) => (n.Id === id ? after : n));
        const move = outputMove(before, after);
        return move ? moveColumns(next, id, move, computeColumns(ns, tables)) : next;
      }),
    [mutate, tables]
  );

  const removeNode = useCallback(
    (id: string) => {
      mutate((ns) => removeNodeFrom(ns, id));
      setSelectedId((s) => (s === id ? null : s));
      setPreview((p) => (p.state !== 'closed' && p.nodeId === id ? { state: 'closed' } : p));
    },
    [mutate]
  );

  // ---------------------------------------------------------------- adding nodes
  const addNode = useCallback(
    (type: NodeType, position?: { x: number; y: number }, extra: Partial<CanvasNode> = {}) => {
      let pos = position;
      // Clicked in the palette: place it right of the selected node (and wire it), else centre.
      const anchor = !position ? nodes.find((n) => n.Id === selectedId) : undefined;
      if (!pos) {
        if (anchor) pos = { x: (anchor.Left ?? 0) + 260, y: anchor.Top ?? 0 };
        else {
          const rect = wrapRef.current?.getBoundingClientRect();
          pos = flow.screenToFlowPosition({ x: (rect?.left ?? 0) + (rect?.width ?? 600) / 2 - 95, y: (rect?.top ?? 0) + (rect?.height ?? 400) / 3 });
        }
      }
      const node = { ...createNode(type, pos, initialInputs(type, anchor?.Id), nodes.map((n) => n.Id)), ...extra };
      mutate((ns) => [...ns, node]);
      setSelectedId(node.Id);
      if (!outputId || (anchor && anchor.Id === effectiveOutput && type !== 'Data Table')) setOutputId(node.Id);
      return node;
    },
    [nodes, selectedId, flow, mutate, outputId, effectiveOutput]
  );

  function addRelated(fromId: string, rel: Relationship, direction: 'parent' | 'child') {
    const added = insertRelated(nodes, fromId, rel, direction);
    if (!added) return;
    const { table, join } = added;
    mutate(() => added.nodes);
    if (effectiveOutput === fromId) setOutputId(join.Id);
    setSelectedId(join.Id);
    toast(`Added ${table.Table} joined on ${join.Table1Column} = ${join.Table2Column}`);
  }

  // ---------------------------------------------------------------- React Flow wiring
  const [flowNodes, setFlowNodes] = useState<FlowNode[]>([]);

  // New nodes can land outside the visible area: refit whenever the graph grows.
  const nodeCount = useRef(nodes.length);
  useEffect(() => {
    if (nodes.length > nodeCount.current) {
      // Wait a frame so React Flow has measured the new node.
      requestAnimationFrame(() => flow.fitView({ padding: 0.25, maxZoom: 1, duration: 250 }));
    }
    nodeCount.current = nodes.length;
  }, [nodes.length, flow]);
  useEffect(() => {
    setFlowNodes((prev) =>
      nodes.map((n) => {
        const p = prev.find((x) => x.id === n.Id);
        const d = describeNode(n, columns, nodes);
        return {
          ...(p ?? {}),
          id: n.Id,
          type: 'qt' as const,
          position: p?.dragging ? p.position : { x: n.Left ?? 0, y: n.Top ?? 0 },
          selected: n.Id === selectedId,
          // Read out by screen readers on the focusable node wrapper.
          ariaLabel: `${NODE_META[n.Type].label}: ${d.title}${n.Id === effectiveOutput ? ' (report output)' : ''}${issuesByNode.get(n.Id)?.length ? ` — ${issuesByNode.get(n.Id)![0]}` : ''}`,
          data: { node: n, title: d.title, sub: d.sub, chips: d.chips, issues: issuesByNode.get(n.Id) ?? [], isOutput: n.Id === effectiveOutput },
        };
      })
    );
  }, [nodes, columns, selectedId, issuesByNode, effectiveOutput]);

  // Each edge is input `slot` of its target; React Flow only hands back edge ids, so keep the lookup.
  const { edges, edgeSlots } = useMemo(() => {
    const out: Edge[] = [];
    const slots = new Map<string, { target: string; slot: number }>();
    for (const n of nodes) {
      (n.Inputs ?? []).forEach((src, slot) => {
        if (!src) return;
        const id = `${src}->${n.Id}#${slot}`;
        slots.set(id, { target: n.Id, slot });
        out.push({
          id,
          source: src,
          target: n.Id,
          sourceHandle: 'out',
          targetHandle: NODE_META[n.Type].inputs === 2 ? `in-${slot}` : 'in',
          selected: selectedEdge === id,
          markerEnd: { type: MarkerType.ArrowClosed, color: selectedEdge === id ? '#4f46e5' : '#9aa3bd', width: 16, height: 16 },
        });
      });
    }
    return { edges: out, edgeSlots: slots };
  }, [nodes, selectedEdge]);

  const onNodesChange = useCallback(
    (changeset: NodeChangeset<FlowNode>) => {
      // Selection is driven by our own state (selectedId), so RF's select changes are dropped.
      const changes = changeset.toArray();
      const relevant = new NodeChangeset<FlowNode>(changes.filter((c) => c.type !== 'select'));
      setFlowNodes((ns) => relevant.applyTo(ns));
      for (const c of changes) {
        if (c.type === 'position' && c.dragging === false && c.position) {
          updateNode(c.id, { Left: Math.round(c.position.x), Top: Math.round(c.position.y) });
        }
        if (c.type === 'remove') removeNode(c.id);
      }
    },
    [updateNode, removeNode]
  );

  const disconnect = useCallback(
    (edgeId: string) => {
      const edge = edgeSlots.get(edgeId);
      if (edge) mutate((ns) => disconnectInput(ns, edge.target, edge.slot));
      setSelectedEdge(null);
    },
    [mutate, edgeSlots]
  );

  const onEdgesChange = useCallback(
    (changes: EdgeChangeset<Edge>) => {
      for (const c of changes.toArray()) if (c.type === 'remove') disconnect(c.id);
    },
    [disconnect]
  );

  const isValidConnection = useCallback(
    (c: FlowConnection | Edge) => !!c.source && !!c.target && c.source !== c.target && !wouldCycle(nodes, c.source, c.target),
    [nodes]
  );

  const onConnect = useCallback(
    (c: FlowConnection) => {
      if (!c.source || !c.target) return;
      mutate((ns) => connect(ns, c.source!, c.target!, c.targetHandle === 'in-1' ? 1 : 0, tables));
    },
    [mutate, tables]
  );

  function onDrop(e: DragEvent) {
    e.preventDefault();
    const raw = e.dataTransfer.getData(DRAG_MIME);
    if (!raw) return;
    const { type, table } = JSON.parse(raw) as { type: NodeType; table?: string };
    const pos = flow.screenToFlowPosition({ x: e.clientX - 95, y: e.clientY - 30 });
    const node = createNode(type, pos, initialInputs(type), nodes.map((n) => n.Id));
    if (table) {
      node.Table = table;
      node.Name = table;
    }
    mutate((ns) => [...ns, node]);
    setSelectedId(node.Id);
    if (!effectiveOutput) setOutputId(node.Id);
  }

  // ---------------------------------------------------------------- preview / run
  const runPreview = useCallback(
    async (nodeId: string) => {
      const upstream = upstreamOf(nodes, nodeId);
      const blocking = issues.filter((i) => upstream.has(i.nodeId));
      if (blocking.length > 0) {
        setPreview({
          state: 'invalid',
          nodeId,
          issues: blocking.map((i) => `${NODE_META[nodes.find((n) => n.Id === i.nodeId)!.Type].label}: ${i.message}`),
        });
        return;
      }
      setPreview({ state: 'loading', nodeId });
      try {
        const engineNodes = toEngineNodes(nodes.filter((n) => upstream.has(n.Id)));
        const result = await endpoints.preview(connection.id, engineNodes, nodeId, 0, PREVIEW_ROWS);
        // The chart settings belong to this run: later edits to the node don't fit these results.
        setPreview({ state: 'ready', nodeId, result, chart: chartSpec(nodes.find((n) => n.Id === nodeId)) });
        setLastRun({ rows: result.rowCount, ms: result.elapsedMs });
      } catch (error) {
        setPreview({ state: 'error', nodeId, error });
      }
    },
    [nodes, issues, connection.id]
  );

  // Generated SQL for the inspector's node (compiled, not executed), debounced.
  const sqlTarget = selected && !issues.some((i) => upstreamOf(nodes, selected.Id).has(i.nodeId)) ? selected.Id : null;
  const sqlNodes = useMemo(() => (sqlTarget ? toEngineNodes(nodes.filter((n) => upstreamOf(nodes, sqlTarget).has(n.Id))) : null), [nodes, sqlTarget]);
  const sqlKey = sqlNodes ? JSON.stringify(sqlNodes.map(({ Left: _l, Top: _t, Name: _n, ...rest }) => rest)) : null;
  const debouncedSqlKey = useDebouncedValue(sqlKey, 350);
  const sqlQuery = useQuery({
    queryKey: ['node-sql', connection.id, sqlTarget, debouncedSqlKey],
    enabled: !!sqlTarget && !!debouncedSqlKey && debouncedSqlKey === sqlKey,
    queryFn: ({ signal }) => endpoints.previewSql(connection.id, sqlNodes!, sqlTarget!, { signal }),
    retry: false,
    staleTime: Infinity,
  });
  const sqlState: Parameters<typeof Inspector>[0]['sql'] = !sqlTarget
    ? { state: 'idle' }
    : sqlQuery.isError
      ? { state: 'error', error: errorMessage(sqlQuery.error, 'Could not generate SQL.') }
      : sqlQuery.data != null
        ? { state: 'ready', text: sqlQuery.data }
        : { state: 'loading' };

  // ---------------------------------------------------------------- save
  const save = useSaveReport({
    reportId,
    connectionId: connection.id,
    editorPath: (id) => `/reports/${id}/builder`,
    onSaved: (saved) => {
      setDirty(false);
      setName(saved.name);
      setDescription(saved.description ?? '');
      setShowSave(false);
    },
  });
  const saveAs = (opts: { name: string; description: string; then?: 'view' }) =>
    save.mutate({ ...opts, queryDefinition: serializeDefinition(nodes, effectiveOutput, { Builder: 'visual' }) });

  const outputIssues = issues.filter((i) => upstreamOf(nodes, effectiveOutput).has(i.nodeId));
  const canSave = nodes.length > 0 && !!effectiveOutput && outputIssues.length === 0;

  function requestSave(then?: 'view') {
    if (!canSave) {
      toast(nodes.length === 0 ? 'Add a node before saving.' : 'Fix the highlighted nodes before saving.', 'danger');
      if (outputIssues[0]) setSelectedId(outputIssues[0].nodeId);
      return;
    }
    if (reportId == null || !name.trim()) setShowSave(true);
    else saveAs({ name, description, then });
  }

  // Ctrl/⌘+S saves, Ctrl/⌘+Enter runs.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (!(e.ctrlKey || e.metaKey)) return;
      if (e.key.toLowerCase() === 's') {
        e.preventDefault();
        requestSave();
      } else if (e.key === 'Enter' && effectiveOutput) {
        e.preventDefault();
        runPreview(selectedId ?? effectiveOutput);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  });

  const dialect = dbType(connection.type).dialect;
  const previewNode = preview.state !== 'closed' ? nodes.find((n) => n.Id === preview.nodeId) : undefined;
  const title = name || report?.name || 'New report';

  // ---------------------------------------------------------------- render
  return (
    <main className="builder-page">
      <UnsavedChangesGuard when={dirty && !save.isPending} />
      <Topbar>
        <Breadcrumbs
          items={[
            { label: 'My databases', to: '/' },
            { label: connection.name, to: `/databases/${connection.id}` },
            { label: title, to: reportId != null ? `/reports/${reportId}` : undefined },
          ]}
        />
        <Badge>
          <IconGraph /> Visual builder
        </Badge>
        {dirty && (
          <Badge tone="warning" dot>
            Unsaved changes
          </Badge>
        )}
        <span className="spacer" />
        <Button variant="ghost" size="sm" icon={<IconCode />} onClick={() => setShowSql(true)} disabled={!effectiveOutput || outputIssues.length > 0}>
          Preview SQL
        </Button>
        <Button size="sm" icon={<IconSave />} onClick={() => requestSave()} loading={save.isPending && !showSave}>
          Save report
        </Button>
        <Button variant="primary" size="sm" icon={<IconPlay />} onClick={() => effectiveOutput && runPreview(effectiveOutput)} disabled={!effectiveOutput}>
          Run
        </Button>
      </Topbar>

      <div className="builder">
        <Palette tables={tables} onAdd={(type, table) => addNode(type, undefined, table ? { Table: table, Name: table } : {})} />

        <div
          className="canvas-wrap"
          ref={wrapRef}
          onDragOver={(e) => {
            if (e.dataTransfer.types.includes(DRAG_MIME)) {
              e.preventDefault();
              e.dataTransfer.dropEffect = 'copy';
            }
          }}
          onDrop={onDrop}
        >
          <ReactFlow<FlowNode, Edge>
            nodes={flowNodes}
            edges={edges}
            nodeTypes={nodeTypes}
            onNodesChange={onNodesChange}
            onEdgesChange={onEdgesChange}
            onConnect={onConnect}
            isValidConnection={isValidConnection}
            onNodeClick={(_, n) => {
              setSelectedId(n.id);
              setSelectedEdge(null);
            }}
            onEdgeClick={(_, e) => {
              setSelectedEdge(e.id);
              setSelectedId(null);
            }}
            onPaneClick={() => {
              setSelectedId(null);
              setSelectedEdge(null);
            }}
            deleteKeyCode={['Delete', 'Backspace']}
            multiSelectionKeyCode={null}
            selectionOnDrag={false}
            fitView={nodes.length > 0}
            fitViewOptions={{ padding: 0.25, maxZoom: 1 }}
            minZoom={0.25}
            maxZoom={2}
            proOptions={{ hideAttribution: true }}
            aria-label="Report canvas"
          >
            <Background variant={BackgroundVariant.Dots} gap={22} size={1.6} color="#d3d8e4" />
          </ReactFlow>

          <CanvasToolbar />

          {nodes.length === 0 && (
            <div className="canvas-empty">
              <div className="card card-pad">
                <div className="empty-icon" style={{ margin: '0 auto 10px', width: 44, height: 44, borderRadius: 12, display: 'grid', placeItems: 'center' }}>
                  <IconTable />
                </div>
                <h3>Start with a table</h3>
                <p className="muted" style={{ fontSize: 13, margin: '6px 0 14px' }}>
                  Drag a <strong>Data table</strong> or a table from the palette onto the canvas, or pick one here.
                </p>
                <Select
                  aria-label="Start from table"
                  value=""
                  onChange={(e) => e.target.value && addNode('Data Table', { x: 80, y: 120 }, { Table: e.target.value, Name: e.target.value })}
                >
                  <option value="">Choose a table…</option>
                  {tables.map((t) => (
                    <option key={t.displayName} value={t.displayName}>
                      {t.displayName}
                    </option>
                  ))}
                </Select>
              </div>
            </div>
          )}

          {selectedEdge && (
            <div className="run-bar" style={{ bottom: preview.state === 'closed' ? 70 : 'calc(42% + 14px)' }}>
              <span className="stat">Connection selected</span>
              <Button size="sm" variant="danger-soft" onClick={() => disconnect(selectedEdge)}>
                Disconnect
              </Button>
            </div>
          )}

          {preview.state === 'closed' && nodes.length > 0 && (
            <div className="run-bar">
              <span className="stat">
                {lastRun ? (
                  <>
                    Last run: <b>{formatNumber(lastRun.rows)} rows</b> · {formatNumber(lastRun.ms)} ms · dialect {dialect}
                  </>
                ) : outputIssues.length > 0 ? (
                  <>
                    <b className="err">{outputIssues.length} problem{outputIssues.length > 1 ? 's' : ''}</b> to fix before running
                  </>
                ) : (
                  <>Ready to run · dialect {dialect}</>
                )}
              </span>
              <Button
                size="sm"
                disabled={reportId == null || dirty}
                title={reportId == null || dirty ? 'Save the report to export it' : undefined}
                onClick={() => {
                  toast(`Excel export started — ${slugify(title)}.xlsx`);
                  window.location.href = endpoints.exportUrl(reportId!);
                }}
              >
                Export Excel
              </Button>
              <Button variant="primary" size="sm" icon={<IconPlay />} onClick={() => effectiveOutput && runPreview(effectiveOutput)}>
                Run query
              </Button>
            </div>
          )}

          {preview.state !== 'closed' && (
            <section className="preview-drawer" aria-label="Preview results">
              <div className="preview-drawer-head">
                <strong style={{ fontSize: 13 }}>Preview</strong>
                {previewNode && <span className={`node-type ${NODE_META[previewNode.Type].chip}`}>{NODE_META[previewNode.Type].label}</span>}
                {previewNode && <span className="muted" style={{ fontSize: 12.5 }}>{describeNode(previewNode, columns, nodes).title}</span>}
                {preview.state === 'ready' && preview.result.rowCount > PREVIEW_ROWS && (
                  <span className="faint" style={{ fontSize: 12 }}>showing the first {PREVIEW_ROWS} of {formatNumber(preview.result.rowCount)} rows</span>
                )}
                <span className="spacer" />
                {preview.state === 'ready' && <span className="faint" style={{ fontSize: 12 }}>{formatNumber(preview.result.elapsedMs)} ms</span>}
                <Button size="sm" variant="ghost" onClick={() => runPreview(preview.nodeId)} loading={preview.state === 'loading'}>
                  Re-run
                </Button>
                <IconBtn label="Close preview" onClick={() => setPreview({ state: 'closed' })}>
                  <IconX />
                </IconBtn>
              </div>
              <div className="preview-drawer-body">
                {preview.state === 'loading' && <div style={{ padding: 16 }}><Loading label="Running on the database…" /></div>}
                {preview.state === 'invalid' && (
                  <div style={{ padding: 16 }}>
                    <Alert tone="danger" title="Finish these settings first">
                      <ul style={{ margin: '4px 0 0 18px' }}>
                        {preview.issues.map((i) => (
                          <li key={i}>{i}</li>
                        ))}
                      </ul>
                    </Alert>
                  </div>
                )}
                {preview.state === 'error' && (
                  <div style={{ padding: 16 }}>
                    <ErrorAlert error={preview.error} title="Preview failed" />
                  </div>
                )}
                {preview.state === 'ready' && <PreviewResultsView result={preview.result} chart={preview.chart} />}
              </div>
            </section>
          )}
        </div>

        {selected ? (
          <Inspector
            node={selected}
            columns={columns}
            tables={tables}
            issues={issuesByNode.get(selected.Id) ?? []}
            isOutput={selected.Id === effectiveOutput}
            dialect={dialect}
            sql={sqlState}
            onChange={(patch) => updateNode(selected.Id, patch)}
            onRemove={() => removeNode(selected.Id)}
            onSetOutput={() => {
              setOutputId(selected.Id);
              setDirty(true);
            }}
            onClose={() => setSelectedId(null)}
            onAddRelated={(rel, dir) => addRelated(selected.Id, rel, dir)}
            onPreview={() => runPreview(selected.Id)}
          />
        ) : (
          <ReportPanel
            name={name}
            description={description}
            onName={(v) => {
              setName(v);
              setDirty(true);
            }}
            onDescription={(v) => {
              setDescription(v);
              setDirty(true);
            }}
            nodes={nodes}
            outputId={effectiveOutput}
            issues={issues}
            onSelect={setSelectedId}
            reportId={reportId}
          />
        )}
      </div>

      {showSave && (
        <SaveDialog
          initialName={name}
          initialDescription={description}
          isNew={reportId == null}
          saving={save.isPending}
          error={save.error}
          onClose={() => setShowSave(false)}
          onSave={(n, d, then) => saveAs({ name: n, description: d, then })}
        />
      )}
      {showSql && effectiveOutput && (
        <SqlDialog connectionId={connection.id} nodes={nodes} outputId={effectiveOutput} dialect={dialect} onClose={() => setShowSql(false)} />
      )}
    </main>
  );
}

// ------------------------------------------------------------------ palette

function Palette({ tables, onAdd }: { tables: Table[]; onAdd: (type: NodeType, table?: string) => void }) {
  const [filter, setFilter] = useState('');
  const drag = (e: DragEvent, payload: { type: NodeType; table?: string }) => {
    e.dataTransfer.setData(DRAG_MIME, JSON.stringify(payload));
    e.dataTransfer.effectAllowed = 'copy';
  };
  const visibleTables = tables.filter((t) => t.displayName.toLowerCase().includes(filter.trim().toLowerCase()));
  return (
    <aside className="palette" aria-label="Node palette">
      <p className="pal-hint">Drag onto the canvas, or click to add after the selected node.</p>
      {PALETTE.map((g) => (
        <div className="pal-group" key={g.group}>
          <h4>{g.group}</h4>
          {g.types.map((t) => (
            <button
              key={t}
              type="button"
              className="pal-item"
              draggable
              onDragStart={(e) => drag(e, { type: t })}
              onClick={() => onAdd(t)}
              title={NODE_META[t].hint}
            >
              <span className="pal-dot" style={{ background: NODE_META[t].dot }} />
              {NODE_META[t].label}
              <span className="pal-grip" aria-hidden="true">⋮⋮</span>
            </button>
          ))}
        </div>
      ))}
      <div className="divider" style={{ margin: '16px 0' }} />
      <div className="pal-group">
        <h4>Tables</h4>
        {tables.length > 8 && (
          <input className="input" style={{ padding: '6px 9px', fontSize: 12.5, marginBottom: 8 }} placeholder="Filter tables…" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Filter tables" />
        )}
        {visibleTables.map((t) => (
          <button
            key={t.displayName}
            type="button"
            className="pal-item"
            draggable
            onDragStart={(e) => drag(e, { type: 'Data Table', table: t.displayName })}
            onClick={() => onAdd('Data Table', t.displayName)}
            title={`${t.columns.length} columns`}
          >
            <span className="pal-dot" style={{ background: NODE_META['Data Table'].dot }} />
            <span style={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>{t.displayName}</span>
          </button>
        ))}
      </div>
    </aside>
  );
}

// ------------------------------------------------------------------ canvas toolbar

function CanvasToolbar() {
  const { zoomIn, zoomOut, fitView } = useReactFlow();
  const { zoom } = useViewport();
  return (
    <div className="canvas-toolbar" role="toolbar" aria-label="Canvas zoom">
      <IconBtn label="Zoom out" onClick={() => zoomOut({ duration: 150 })}>
        <IconZoomOut />
      </IconBtn>
      <IconBtn label="Zoom in" onClick={() => zoomIn({ duration: 150 })}>
        <IconZoomIn />
      </IconBtn>
      <span className="zoom-lbl" aria-live="polite">{Math.round(zoom * 100)}%</span>
      <IconBtn label="Zoom to fit" onClick={() => fitView({ padding: 0.25, maxZoom: 1, duration: 200 })}>
        <IconFit />
      </IconBtn>
    </div>
  );
}

// ------------------------------------------------------------------ report panel (nothing selected)

function ReportPanel({
  name,
  description,
  onName,
  onDescription,
  nodes,
  outputId,
  issues,
  onSelect,
  reportId,
}: {
  name: string;
  description: string;
  onName: (v: string) => void;
  onDescription: (v: string) => void;
  nodes: CanvasNode[];
  outputId: string;
  issues: { nodeId: string; message: string }[];
  onSelect: (id: string) => void;
  reportId: number | null;
}) {
  const output = nodes.find((n) => n.Id === outputId);
  return (
    <aside className="inspector" aria-label="Report settings">
      <div className="insp-head">
        <h3>Report</h3>
        <p className="faint" style={{ fontSize: 12, marginTop: 3 }}>Click a node to configure it. Its settings and SQL appear here.</p>
      </div>
      <div className="insp-body">
        <Field label="Report name">{(id) => <Input id={id} value={name} onChange={(e) => onName(e.target.value)} placeholder="e.g. Monthly revenue by customer" />}</Field>
        <Field label="Description">{(id) => <Textarea id={id} rows={3} value={description} onChange={(e) => onDescription(e.target.value)} placeholder="Optional" />}</Field>
        <div className="divider" style={{ margin: '14px 0' }} />
        <h4 className="insp-subhead">Report output</h4>
        {output ? (
          <button type="button" className="pal-item" style={{ cursor: 'pointer' }} onClick={() => onSelect(output.Id)}>
            <span className={`node-type ${NODE_META[output.Type].chip}`}>{NODE_META[output.Type].label}</span>
            <span className="faint" style={{ fontWeight: 500 }}>results of this node</span>
          </button>
        ) : (
          <p className="faint" style={{ fontSize: 12 }}>Add nodes to the canvas to build the report.</p>
        )}
        <p className="faint" style={{ fontSize: 12, marginTop: 6 }}>Select a node and choose <em>Use as output</em> to change which rows the report shows.</p>
        {issues.length > 0 && (
          <>
            <div className="divider" style={{ margin: '14px 0' }} />
            <h4 className="insp-subhead">Needs attention</h4>
            <ul className="issue-list">
              {issues.map((i, k) => {
                const n = nodes.find((x) => x.Id === i.nodeId);
                return (
                  <li key={k}>
                    <IconAlert />
                    <button type="button" className="linklike" onClick={() => onSelect(i.nodeId)}>
                      {n ? NODE_META[n.Type].label : 'Node'}: {i.message}
                    </button>
                  </li>
                );
              })}
            </ul>
          </>
        )}
        <div className="divider" style={{ margin: '14px 0' }} />
        <h4 className="insp-subhead">Tips</h4>
        <ul className="faint" style={{ fontSize: 12, paddingLeft: 16, lineHeight: 1.7 }}>
          <li>Drag from a node's right port to another node's left port to connect them.</li>
          <li>Select a connection or node and press Delete to remove it.</li>
          <li>Ctrl/⌘ + Enter previews, Ctrl/⌘ + S saves.</li>
        </ul>
        {reportId != null && (
          <p style={{ marginTop: 12, fontSize: 12.5 }}>
            <Link to={`/reports/${reportId}`}>Open the saved report →</Link>
          </p>
        )}
      </div>
    </aside>
  );
}

// ------------------------------------------------------------------ dialogs

function SaveDialog({
  initialName,
  initialDescription,
  isNew,
  saving,
  error,
  onClose,
  onSave,
}: {
  initialName: string;
  initialDescription: string;
  isNew: boolean;
  saving: boolean;
  error: unknown;
  onClose: () => void;
  onSave: (name: string, description: string, then?: 'view') => void;
}) {
  const [name, setName] = useState(initialName);
  const [description, setDescription] = useState(initialDescription);
  const [touched, setTouched] = useState(false);
  const invalid = touched && !name.trim();
  const submit = (then?: 'view') => {
    setTouched(true);
    if (name.trim()) onSave(name, description, then);
  };
  return (
    <Modal
      title={isNew ? 'Save report' : 'Name this report'}
      icon={<IconSave />}
      onClose={onClose}
      footer={
        <>
          <Button variant="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button onClick={() => submit()} loading={saving}>
            Save
          </Button>
          <Button variant="primary" onClick={() => submit('view')} loading={saving}>
            Save &amp; view report
          </Button>
        </>
      }
    >
      {error != null && <div className="mb-16"><ErrorAlert error={error} title="The report wasn't saved" /></div>}
      <form
        onSubmit={(e) => {
          e.preventDefault();
          submit();
        }}
      >
        <Field label="Report name" required error={invalid ? 'Give the report a name.' : undefined}>
          {(id) => <Input id={id} value={name} onChange={(e) => setName(e.target.value)} invalid={invalid} placeholder="e.g. Monthly revenue by customer" />}
        </Field>
        <Field label="Description">{(id) => <Textarea id={id} rows={3} value={description} onChange={(e) => setDescription(e.target.value)} placeholder="Optional — what the report shows" />}</Field>
      </form>
    </Modal>
  );
}

function SqlDialog({ connectionId, nodes, outputId, dialect, onClose }: { connectionId: number; nodes: CanvasNode[]; outputId: string; dialect: string; onClose: () => void }) {
  const sql = useQuery({
    queryKey: ['report-sql', connectionId, JSON.stringify(toEngineNodes(nodes)), outputId],
    queryFn: () => endpoints.previewSql(connectionId, toEngineNodes(nodes.filter((n) => upstreamOf(nodes, outputId).has(n.Id))), outputId),
    retry: false,
  });
  return (
    <Modal title="Generated SQL" subtitle={`The query QueryTree runs for this report · ${dialect}`} icon={<IconCode />} onClose={onClose} width={760}>
      {sql.isPending && <Loading label="Generating…" />}
      {sql.isError && <ErrorAlert error={sql.error} />}
      {sql.data && <SqlBox sql={sql.data} />}
      <p className="faint" style={{ fontSize: 12, marginTop: 10 }}>Read-only: the SQL is generated from the nodes, so edit the nodes to change it.</p>
    </Modal>
  );
}

function PreviewResultsView({ result, chart }: { result: PreviewResults; chart: ChartSpec | null }) {
  const [page, setPage] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  return (
    <>
      {chart && (
        <div style={{ padding: '12px 16px 0' }}>
          <Suspense fallback={<Loading label="Loading chart…" />}>
            <ChartView {...chart} data={result} />
          </Suspense>
        </div>
      )}
      <ResultsGrid
        data={result}
        mode="client"
        page={page}
        pageSize={pageSize}
        onPage={setPage}
        onPageSize={(n) => {
          setPageSize(n);
          setPage(0);
        }}
        compact
      />
    </>
  );
}
