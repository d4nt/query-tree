// Report results page (design: report.html): live results, Excel export, schedule &
// email, metadata / audit trail, chart display, and the two error patterns.
import { lazy, Suspense, useCallback, useState } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints } from '../../lib/api';
import type { NodeType, QueryResults } from '../../lib/types';
import { usePageTitle, useSession } from '../../state/session';
import { Breadcrumbs, Topbar } from '../../layout/Shell';
import { Badge, Button, ButtonLink, ConfirmDialog, ErrorAlert, Loading, Menu, UpstreamError, useToast } from '../../components/ui';
import { IconCalendar, IconChart, IconDownload, IconEdit, IconRefresh, IconReport } from '../../components/icons';
import { ResultsGrid } from '../../components/results/ResultsGrid';
import { isChart, parseDefinition } from '../../lib/graph';
import { formatDate, formatNumber, formatTime, shortEmail, slugify, timeAgo } from '../../lib/util';
import { describeSchedule, ScheduleModal } from './ScheduleModal';

const ChartView = lazy(() => import('../../components/results/ChartView'));

/** Results up to this size load in one request and are searched/sorted client-side. */
const CLIENT_LIMIT = 2000;

export function ReportPage() {
  const id = Number(useParams().id);
  const [params, setParams] = useSearchParams();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();
  const { user } = useSession();

  const query = useQuery({ queryKey: ['query', id], queryFn: () => endpoints.getQuery(id) });
  const conn = useQuery({
    queryKey: ['connection', query.data?.connectionId],
    queryFn: () => endpoints.getConnection(query.data!.connectionId),
    enabled: !!query.data,
  });
  const schedule = useQuery({
    queryKey: ['schedule', id],
    enabled: !!query.data?.hasSchedule,
    queryFn: () => endpoints.getSchedule(id).catch((e) => (e instanceof ApiError && e.status === 404 ? null : Promise.reject(e))),
  });
  usePageTitle(query.data?.name);

  const [page, setPage] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  const [lastRun, setLastRun] = useState<{ at: Date; ms: number } | null>(null);

  // First request: up to CLIENT_LIMIT rows. If that's everything, we're in client mode.
  const head = useQuery({
    queryKey: ['results', id, 'head'],
    enabled: !!query.data,
    retry: false,
    queryFn: async () => {
      const started = performance.now();
      const r = await endpoints.queryResults(id, 0, CLIENT_LIMIT);
      setLastRun({ at: new Date(), ms: Math.round(performance.now() - started) });
      return r;
    },
  });
  const serverMode = !!head.data && head.data.rowCount > head.data.rows.length;
  const pageQuery = useQuery({
    queryKey: ['results', id, 'page', page, pageSize],
    enabled: serverMode && page * pageSize + pageSize > CLIENT_LIMIT,
    placeholderData: keepPreviousData,
    retry: false,
    queryFn: () => endpoints.queryResults(id, page * pageSize, pageSize),
  });

  // In server mode, pages inside the first CLIENT_LIMIT rows are served from `head`.
  let gridData: QueryResults | undefined = head.data;
  if (serverMode && head.data) {
    const start = page * pageSize;
    gridData =
      start + pageSize <= head.data.rows.length
        ? { ...head.data, rows: head.data.rows.slice(start, start + pageSize) }
        : pageQuery.data ?? { ...head.data, rows: [] };
  }

  const runNow = useCallback(() => {
    qc.removeQueries({ queryKey: ['results', id, 'page'] });
    head.refetch();
  }, [qc, id, head]);

  const [confirmDelete, setConfirmDelete] = useState(false);
  const del = useMutation({
    mutationFn: () => endpoints.deleteQuery(id),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: ['queries'] });
      qc.invalidateQueries({ queryKey: ['connections'] });
      toast(`Deleted “${query.data?.name}”`);
      navigate(`/databases/${query.data?.connectionId}`);
    },
  });

  const showSchedule = params.get('schedule') === '1';
  const setShowSchedule = (v: boolean) => setParams(v ? { schedule: '1' } : {}, { replace: true });

  if (query.isPending) return <main className="page"><Loading /></main>;
  if (query.isError) {
    return (
      <main className="page">
        <ErrorAlert error={query.error} title="Couldn't open this report" />
        <p style={{ marginTop: 14 }}>
          <Link to="/">← Back to my databases</Link>
        </p>
      </main>
    );
  }

  const q = query.data;
  const def = parseDefinition(q.queryDefinition);
  const builtWith = def?.Builder === 'wizard' ? 'guided wizard' : 'visual builder';
  const outputNode = def?.Nodes.find((n) => n.Id === def.SelectedNodeId);
  const chartType: NodeType | null = outputNode && isChart(outputNode.Type) ? outputNode.Type : null;
  const canEdit = !!conn.data?.permissions.canModifyQuery;
  const runError = head.error ?? pageQuery.error;
  const isMe = (email: string | null) => !!email && email.toLowerCase() === user.email.toLowerCase();
  const who = (email: string | null) => (email ? (isMe(email) ? 'you' : shortEmail(email, 24)) : 'unknown');

  function exportExcel() {
    toast(`Excel export started — ${slugify(q.name)}.xlsx${head.data ? ` (${formatNumber(head.data.rowCount)} rows)` : ''}`);
    window.location.href = endpoints.exportUrl(id);
  }

  return (
    <main className="page">
      <Topbar>
        <Breadcrumbs
          items={[
            { label: 'My databases', to: '/' },
            { label: conn.data?.name ?? '…', to: `/databases/${q.connectionId}` },
            { label: q.name },
          ]}
        />
        <span className="spacer" />
        {head.isFetching ? (
          <Badge>Running…</Badge>
        ) : head.data ? (
          <Badge tone="success" dot>
            Last run successful · {formatNumber(head.data.rowCount)} rows
          </Badge>
        ) : runError ? (
          <Badge tone="danger" dot>
            Last run failed
          </Badge>
        ) : null}
      </Topbar>

      <div className="page-head">
        <div className="report-hero grow">
          <div className="icon">{chartType ? <IconChart /> : <IconReport />}</div>
          <div className="grow" style={{ minWidth: 0 }}>
            <div className="row wrap">
              <h1>{q.name}</h1>
              {q.hasSchedule && (
                <Badge tone="primary" dot title={schedule.data ? describeSchedule(schedule.data) : undefined}>
                  Scheduled{schedule.data ? ` · ${describeSchedule(schedule.data)}` : ''}
                </Badge>
              )}
            </div>
            <p className="subtitle">
              {q.description ? `${q.description} · ` : ''}
              <Link to={`/databases/${q.connectionId}`}>{conn.data?.name ?? 'database'}</Link> · built with the{' '}
              {canEdit ? <Link to={`/reports/${id}/edit`}>{builtWith}</Link> : builtWith}
            </p>
            <div className="audit">
              <span>
                Created by <b>{who(q.createdByEmail)}</b> · {formatDate(q.createdOn)}
              </span>
              {q.lastEditedOn && (
                <span>
                  Last updated by <b>{who(q.lastEditedByEmail)}</b> · {timeAgo(q.lastEditedOn)}
                </span>
              )}
              {lastRun && (
                <span>
                  Run by <b>you</b> · today {formatTime(lastRun.at)}
                </span>
              )}
            </div>
          </div>
        </div>
        <div className="row wrap" style={{ gap: 8 }}>
          {canEdit && (
            <ButtonLink to={`/reports/${id}/edit`} icon={<IconEdit />}>
              Edit report
            </ButtonLink>
          )}
          <Button icon={<IconCalendar />} onClick={() => setShowSchedule(true)}>
            {q.hasSchedule ? 'Schedule' : 'Schedule & email'}
          </Button>
          <Button icon={<IconDownload />} onClick={exportExcel} disabled={!!runError}>
            Export Excel
          </Button>
          <Button variant="primary" icon={<IconRefresh />} onClick={runNow} loading={head.isFetching}>
            Run now
          </Button>
          {canEdit && <Menu label="More report actions" items={[{ label: 'Delete report', danger: true, onSelect: () => setConfirmDelete(true) }]} />}
        </div>
      </div>

      {runError ? (
        runError instanceof ApiError && runError.code === 'upstream_error' ? (
          <UpstreamError
            message={runError.message}
            actions={
              <>
                <ButtonLink to={`/databases/${q.connectionId}?tab=model`} size="sm">
                  Open database model
                </ButtonLink>
                {canEdit && (
                  <ButtonLink to={`/reports/${id}/edit`} variant="ghost" size="sm">
                    Edit report
                  </ButtonLink>
                )}
                <Button variant="ghost" size="sm" onClick={runNow}>
                  Try again
                </Button>
              </>
            }
          />
        ) : (
          <ErrorAlert error={runError} title="The report couldn't be run" />
        )
      ) : head.isPending ? (
        <div className="card card-pad">
          <Loading label="Running the report on the database…" />
        </div>
      ) : (
        gridData && (
          <>
            {chartType && head.data && (
              <div className="card chart-card mb-16">
                <Suspense fallback={<Loading label="Loading chart…" />}>
                  <ChartView type={chartType} data={head.data} />
                </Suspense>
                {serverMode && (
                  <p className="faint" style={{ fontSize: 12, marginTop: 6 }}>
                    Chart shows the first {formatNumber(head.data.rows.length)} of {formatNumber(head.data.rowCount)} rows.
                  </p>
                )}
              </div>
            )}
            <div className="card">
              <ResultsGrid
                data={gridData}
                mode={serverMode ? 'server' : 'client'}
                page={page}
                pageSize={pageSize}
                onPage={setPage}
                onPageSize={(n) => {
                  setPageSize(n);
                  setPage(0);
                }}
                loading={pageQuery.isFetching}
                toolbarExtra={
                  lastRun && (
                    <span className="faint" style={{ fontSize: 12 }}>
                      Refreshed {formatTime(lastRun.at)} · {formatNumber(lastRun.ms)} ms
                    </span>
                  )
                }
              />
            </div>
          </>
        )
      )}

      {showSchedule && (
        <ScheduleModal queryId={id} reportName={q.name} connectionName={conn.data?.name ?? ''} onClose={() => setShowSchedule(false)} />
      )}
      {confirmDelete && (
        <ConfirmDialog
          title={`Delete “${q.name}”?`}
          message={<>The report{q.hasSchedule ? ' and its email schedule' : ''} will be removed for everyone. This can't be undone.</>}
          confirmLabel="Delete report"
          loading={del.isPending}
          error={del.error}
          onConfirm={() => del.mutate()}
          onClose={() => setConfirmDelete(false)}
        />
      )}
    </main>
  );
}
