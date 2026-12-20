// Per-database hub (design: connection.html): Reports / Details / Users / Database model.
import { useMemo, useState } from 'react';
import type { FormEvent } from 'react';
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints, errorMessage } from '../../lib/api';
import { accessChanged, connectionChanged, qk, reportDeleted, useConnection, useConnectionStatus, useReports, useTables } from '../../lib/queries';
import type { AccessType, Connection, ConnectionUser, Query, Table } from '../../lib/types';
import { useApp, usePageTitle, useSession } from '../../state/session';
import { Breadcrumbs, Topbar } from '../../layout/Shell';
import { Alert, Avatar, Badge, Button, ButtonLink, ConfirmDialog, EmptyState, ErrorAlert, Field, Input, KV, Loading, Menu, RoleTag, Segmented, Select, Tabs, useToast } from '../../components/ui';
import {
  IconDatabase,
  IconEdit,
  IconGraph,
  IconInfo,
  IconPlus,
  IconReport,
  IconSearch,
  IconTable,
  IconTeam,
  IconTrash,
  IconWand,
} from '../../components/icons';
import { dbType, formatDate, formatDateTime, pluralize, roleFromPermissions, ROLE_ORDER, ROLES, shortEmail, timeAgo } from '../../lib/util';
import { parseDefinition, relationshipsOf } from '../../lib/graph';

type TabId = 'reports' | 'details' | 'users' | 'model';

export function ConnectionHubPage() {
  const id = Number(useParams().id);
  const [params, setParams] = useSearchParams();
  const navigate = useNavigate();
  const qc = useQueryClient();
  const toast = useToast();

  const conn = useConnection(id);
  // The detail DTO has no report count; the list (shared with the Reports tab) does.
  const reportList = useReports(id);
  const reportCount = reportList.data?.length ?? 0;
  const status = useConnectionStatus(id);
  usePageTitle(conn.data?.name);

  const tab = (params.get('tab') as TabId) || 'reports';
  const setTab = (t: TabId) => setParams(t === 'reports' ? {} : { tab: t }, { replace: true });

  const [confirmDelete, setConfirmDelete] = useState(false);
  const del = useMutation({
    mutationFn: () => endpoints.deleteConnection(id),
    onSuccess: () => {
      qc.invalidateQueries({ queryKey: qk.connections });
      qc.removeQueries({ queryKey: qk.connection(id) });
      toast(`Deleted “${conn.data?.name}”`);
      navigate('/');
    },
  });

  if (conn.isPending) return <main className="page"><Loading /></main>;
  if (conn.isError) {
    return (
      <main className="page">
        <ErrorAlert error={conn.error} title="Couldn't open this database" />
        <p style={{ marginTop: 14 }}>
          <Link to="/">← Back to my databases</Link>
        </p>
      </main>
    );
  }

  const c = conn.data;
  const t = dbType(c.type);
  const perms = c.permissions;

  return (
    <main className="page">
      <Topbar>
        <Breadcrumbs items={[{ label: 'My databases', to: '/' }, { label: c.name }]} />
        <span className="spacer" />
        {status.isFetching ? (
          <Badge>Checking connection…</Badge>
        ) : status.data?.status === 'ok' ? (
          <Badge tone="success" dot>
            Connected · checked {timeAgo(new Date(status.dataUpdatedAt))}
          </Badge>
        ) : (
          <Badge tone="danger" dot>
            Unreachable
          </Badge>
        )}
      </Topbar>

      <div className="page-head">
        <div className="conn-hero grow">
          <div className={`db-icon ${t.cls}`}>{t.short}</div>
          <div className="grow">
            <h1>{c.name}</h1>
            <p className="subtitle">
              {c.description ? `${c.description} · ` : ''}
              <span className="mono">{c.server}</span> · {c.databaseName}
              {c.useSsh ? ' · via SSH tunnel' : ''}
            </p>
          </div>
        </div>
        {perms.canModifyDatabase && (
          <ButtonLink to={`/databases/${id}/edit`} icon={<IconEdit />}>
            Edit connection
          </ButtonLink>
        )}
        {perms.canDeleteDatabase && (
          <Button variant="danger-soft" icon={<IconTrash />} onClick={() => setConfirmDelete(true)}>
            Delete
          </Button>
        )}
      </div>

      {status.data?.status === 'error' && !status.isFetching && (
        <Alert
          tone="warning"
          title="QueryTree can't reach this database right now"
          className="mb-16"
          action={
            <Button size="sm" onClick={() => status.refetch()}>
              Test again
            </Button>
          }
        >
          Reports on it will fail until it is reachable.{perms.canModifyDatabase && ' Check the connection details or SSH tunnel.'}
        </Alert>
      )}

      <Tabs<TabId>
        label="Database sections"
        active={tab}
        onChange={setTab}
        tabs={[
          { id: 'reports', label: <><IconReport /> Reports {reportList.data && <Badge>{reportCount}</Badge>}</> },
          { id: 'details', label: <><IconInfo /> Details</> },
          { id: 'users', label: <><IconTeam /> Users</>, hidden: !perms.canManageAccess },
          { id: 'model', label: <><IconDatabase /> Database model</> },
        ]}
      />

      {tab === 'reports' && <ReportsTab connection={c} />}
      {tab === 'details' && <DetailsTab connection={c} />}
      {tab === 'users' && perms.canManageAccess && <UsersTab connection={c} />}
      {tab === 'model' && <ModelTab connectionId={id} />}

      {confirmDelete && (
        <ConfirmDialog
          title={`Delete ${c.name}?`}
          message={
            <>
              This removes the connection <strong>and all {pluralize(reportCount, 'report')}</strong> built on it, including their
              schedules. People with access lose it immediately. This can't be undone.
            </>
          }
          confirmLabel="Delete connection"
          loading={del.isPending}
          error={del.error}
          onConfirm={() => del.mutate()}
          onClose={() => setConfirmDelete(false)}
        />
      )}
    </main>
  );
}

// ------------------------------------------------------------------ Reports tab

function ReportsTab({ connection }: { connection: Connection }) {
  const { settings } = useApp();
  const { user } = useSession();
  const qc = useQueryClient();
  const toast = useToast();
  const navigate = useNavigate();
  const queries = useReports(connection.id);
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<'all' | 'mine' | 'scheduled'>('all');
  const [deleting, setDeleting] = useState<Query | null>(null);
  const canBuild = connection.permissions.canModifyQuery;

  const del = useMutation({
    mutationFn: (q: Query) => endpoints.deleteQuery(q.id),
    onSuccess: (_r, q) => {
      reportDeleted(qc, q);
      toast(`Deleted “${q.name}”`);
      setDeleting(null);
    },
  });

  const rows = useMemo(() => {
    const term = search.trim().toLowerCase();
    return (queries.data ?? [])
      .filter((q) => !term || q.name.toLowerCase().includes(term) || (q.description ?? '').toLowerCase().includes(term))
      .filter((q) => filter !== 'mine' || q.createdByEmail?.toLowerCase() === user.email.toLowerCase())
      .filter((q) => filter !== 'scheduled' || q.hasSchedule)
      .sort((a, b) => (b.lastEditedOn ?? b.createdOn ?? '').localeCompare(a.lastEditedOn ?? a.createdOn ?? ''));
  }, [queries.data, search, filter, user.email]);

  return (
    <div className="card">
      <div className="card-head">
        <h2 className="card-title">Reports on this database</h2>
        <span className="faint" style={{ fontSize: 12 }}>{queries.data?.length ?? ''}</span>
        <span className="spacer" />
        {canBuild && (
          <ButtonLink to={`/databases/${connection.id}/reports/new`} variant="primary" size="sm" icon={<IconPlus />}>
            New report
          </ButtonLink>
        )}
      </div>
      {canBuild && (
        <div className="builder-choice" style={{ padding: '14px 16px', borderBottom: '1px solid var(--border)' }}>
          <Link className="builder-opt" to={`/databases/${connection.id}/reports/new`}>
            <div className="t">
              <IconWand /> Guided wizard <Badge tone="primary">Recommended</Badge>
            </div>
            <div className="d">Step-by-step: pick a table, columns, filters — see live row counts.</div>
          </Link>
          {settings.allowAdvancedQuery ? (
            <Link className="builder-opt" to={`/databases/${connection.id}/builder`}>
              <div className="t">
                <IconGraph /> Visual node builder
              </div>
              <div className="d">Drag nodes (join, filter, summarise…) and wire them together.</div>
            </Link>
          ) : (
            <div className="builder-opt" aria-disabled="true" style={{ opacity: 0.6, cursor: 'default' }}>
              <div className="t">
                <IconGraph /> Visual node builder
              </div>
              <div className="d">Turned off on this site — your administrator can enable the advanced builder.</div>
            </div>
          )}
        </div>
      )}
      <div className="row wrap" style={{ padding: '12px 16px', gap: 8, borderBottom: '1px solid var(--border)' }}>
        <label className="search search-box" style={{ maxWidth: 260, flex: 'none' }}>
          <IconSearch />
          <input placeholder="Search reports…" value={search} onChange={(e) => setSearch(e.target.value)} aria-label="Search reports" />
        </label>
        <span className="spacer" />
        <Segmented
          label="Filter reports"
          value={filter}
          onChange={setFilter}
          options={[
            { value: 'all', label: 'All' },
            { value: 'mine', label: 'Mine' },
            { value: 'scheduled', label: 'Scheduled' },
          ]}
        />
      </div>

      {queries.isPending && <div style={{ padding: 16 }}><Loading /></div>}
      {queries.isError && <div style={{ padding: 16 }}><ErrorAlert error={queries.error} /></div>}
      {queries.isSuccess && queries.data.length === 0 && (
        <EmptyState
          icon={<IconReport />}
          title="No reports on this database yet"
          action={
            canBuild && (
              <ButtonLink to={`/databases/${connection.id}/reports/new`} variant="primary" icon={<IconPlus />}>
                Build the first report
              </ButtonLink>
            )
          }
        >
          {canBuild ? 'Start with the guided wizard — no SQL needed.' : 'Reports built by your colleagues will appear here.'}
        </EmptyState>
      )}
      {queries.isSuccess && queries.data.length > 0 && rows.length === 0 && (
        <div className="muted" style={{ padding: 18, fontSize: 13 }}>No reports match.</div>
      )}
      {rows.length > 0 && (
        <div className="table-wrap">
          <table className="tbl">
            <thead>
              <tr>
                <th>Report</th>
                <th>Author</th>
                <th>Last updated</th>
                <th>Schedule</th>
                <th aria-label="Actions" />
              </tr>
            </thead>
            <tbody>
              {rows.map((q) => {
                const def = parseDefinition(q.queryDefinition);
                const wizard = def?.Builder === 'wizard';
                return (
                  <tr key={q.id} className="clickable" onClick={() => navigate(`/reports/${q.id}`)}>
                    <td>
                      <Link to={`/reports/${q.id}`} onClick={(e) => e.stopPropagation()} style={{ color: 'var(--text)' }}>
                        <strong>{q.name}</strong>
                      </Link>
                      <div className="faint" style={{ fontSize: 12 }}>
                        {q.description || (wizard ? 'Guided wizard' : 'Visual builder')}
                      </div>
                    </td>
                    <td>
                      {q.createdByEmail ? (
                        <span className="member-cell">
                          <Avatar email={q.createdByEmail} size={24} />
                          <span title={q.createdByEmail}>{q.createdByEmail.toLowerCase() === user.email.toLowerCase() ? 'you' : shortEmail(q.createdByEmail, 18)}</span>
                        </span>
                      ) : (
                        '—'
                      )}
                    </td>
                    <td className="nowrap" title={formatDateTime(q.lastEditedOn ?? q.createdOn)}>
                      {timeAgo(q.lastEditedOn ?? q.createdOn)}
                    </td>
                    <td>
                      {q.hasSchedule ? (
                        <Badge tone="primary" dot>
                          Scheduled
                        </Badge>
                      ) : (
                        <span className="faint">—</span>
                      )}
                    </td>
                    <td className="nowrap" style={{ textAlign: 'right' }} onClick={(e) => e.stopPropagation()}>
                      <ButtonLink to={`/reports/${q.id}`} variant="ghost" size="sm" aria-label={`Run ${q.name}`}>
                        Run
                      </ButtonLink>
                      <Menu
                        label={`More actions for ${q.name}`}
                        items={[
                          canBuild && { label: 'Edit report', onSelect: () => navigate(`/reports/${q.id}/edit`) },
                          { label: 'Schedule & email…', onSelect: () => navigate(`/reports/${q.id}?schedule=1`) },
                          { label: 'Export Excel', onSelect: () => (window.location.href = endpoints.exportUrl(q.id)) },
                          canBuild && { label: 'Delete report', danger: true, onSelect: () => setDeleting(q) },
                        ]}
                      />
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {deleting && (
        <ConfirmDialog
          title={`Delete “${deleting.name}”?`}
          message={
            <>
              The report{deleting.hasSchedule ? ' and its email schedule' : ''} will be removed for everyone. The database itself is not
              changed. This can't be undone.
            </>
          }
          confirmLabel="Delete report"
          loading={del.isPending}
          error={del.error}
          onConfirm={() => del.mutate(deleting)}
          onClose={() => setDeleting(null)}
        />
      )}
    </div>
  );
}

// ------------------------------------------------------------------ Details tab

function DetailsTab({ connection: c }: { connection: Connection }) {
  const t = dbType(c.type);
  const qc = useQueryClient();
  const toast = useToast();
  const [confirmReset, setConfirmReset] = useState(false);
  const reset = useMutation({
    mutationFn: () => endpoints.resetSshHostKey(c.id),
    onSuccess: () => {
      connectionChanged(qc, c.id);
      toast('Trusted SSH host key reset');
      setConfirmReset(false);
    },
  });
  return (
    <div className="grid grid-2" style={{ alignItems: 'start' }}>
      <div className="card card-pad">
        <h3 style={{ marginBottom: 14 }}>Connection</h3>
        <KV
          items={
            c.type === 'snowflake'
              ? [
                  ['Type', t.label],
                  ['Account', <span className="mono">{c.account}</span>],
                  ['Warehouse', <span className="mono">{c.warehouse}</span>],
                  ['Database', <span className="mono">{c.databaseName}</span>],
                  ['Schema', <span className="mono">{c.schema}</span>],
                  ['Role', c.role ? <span className="mono">{c.role}</span> : <span className="faint">User's default role</span>],
                  ['Username', <span className="mono">{c.username}</span>],
                  [
                    'Authentication',
                    c.authMethod === 'keypair' ? (
                      <span>Key pair <span className="faint">· private key stored encrypted · never shown</span></span>
                    ) : (
                      <span>Password <span className="faint">· stored encrypted · never shown</span></span>
                    ),
                  ],
                  ['Description', c.description || <span className="faint">—</span>],
                ]
              : [
                  ['Type', t.label],
                  ['Server', <span className="mono">{c.server}</span>],
                  ['Port', c.port],
                  ['Database', <span className="mono">{c.databaseName}</span>],
                  ['Username', <span className="mono">{c.username}</span>],
                  ['Password', <span className="faint">Stored encrypted · never shown</span>],
                  ['Description', c.description || <span className="faint">—</span>],
                ]
          }
        />
      </div>
      <div className="card card-pad">
        <h3 style={{ marginBottom: 14 }}>SSH tunnel &amp; ownership</h3>
        <KV
          items={[
            ['SSH tunnel', c.useSsh ? <Badge tone="info">Enabled</Badge> : 'Not used'],
            ...(c.useSsh
              ? ([
                  ['SSH server', <span className="mono">{`${c.sshServer}:${c.sshPort}`}</span>],
                  ['SSH username', <span className="mono">{c.sshUsername}</span>],
                  ['Authentication', c.useSshKey ? 'Private key file' : 'Password (stored encrypted)'],
                  [
                    'Host key',
                    <div>
                      {c.sshHostKeyFingerprint ? (
                        <span className="mono" style={{ wordBreak: 'break-all' }}>{c.sshHostKeyFingerprint}</span>
                      ) : (
                        <span className="faint">Not trusted yet · recorded on the next connection</span>
                      )}
                      {c.sshHostKeyFingerprint && c.permissions.canModifyDatabase && (
                        <div style={{ marginTop: 6 }}>
                          <Button size="sm" onClick={() => setConfirmReset(true)}>
                            Reset trusted key
                          </Button>
                        </div>
                      )}
                    </div>,
                  ],
                ] as [string, React.ReactNode][])
              : []),
            ['Organisation', c.organisationName ?? '—'],
            ['Created', formatDate(c.createdOn)],
            ['Your access', yourRole(c)],
          ]}
        />
      </div>
      {confirmReset && (
        <ConfirmDialog
          title="Reset the trusted SSH host key?"
          message={
            <>
              QueryTree refuses an SSH server whose host key differs from the trusted one. Reset only if you know the server&apos;s key
              changed: the next connection will trust whatever key the server presents.
            </>
          }
          confirmLabel="Reset trusted key"
          loading={reset.isPending}
          error={reset.error}
          onConfirm={() => reset.mutate()}
          onClose={() => setConfirmReset(false)}
        />
      )}
    </div>
  );
}

function yourRole(c: Connection) {
  return <RoleTag role={roleFromPermissions(c.permissions)} />;
}

// ------------------------------------------------------------------ Users tab

/** Least privileged first, as the role picker reads left to right. */
const ROLE_OPTIONS = [...ROLE_ORDER].reverse().map((value) => ({ value, label: ROLES[value].label }));

function UsersTab({ connection }: { connection: Connection }) {
  const qc = useQueryClient();
  const toast = useToast();
  const { user } = useSession();
  const users = useQuery({ queryKey: qk.connectionUsers(connection.id), queryFn: () => endpoints.connectionUsers(connection.id) });
  const [email, setEmail] = useState('');
  const [role, setRole] = useState<AccessType>('reportViewer');
  const [removing, setRemoving] = useState<ConnectionUser | null>(null);

  const setAccess = useMutation({
    mutationFn: ({ email, accessType }: { email: string; accessType: AccessType; isNew?: boolean }) =>
      endpoints.setConnectionUser(connection.id, email, accessType),
    onSuccess: (r, v) => {
      accessChanged(qc);
      if (v.isNew) {
        const role = ROLE_OPTIONS.find((o) => o.value === v.accessType)?.label;
        if (r?.emailSent === false) toast(`${v.email} now has ${role} access, but the invitation email couldn't be sent (check the mail settings). They can still sign up with this address.`, 'danger');
        else toast(`Invited ${v.email} as ${role}`);
        setEmail('');
      }
    },
    onError: (e) => toast(errorMessage(e, 'Could not update access'), 'danger'),
  });

  const remove = useMutation({
    mutationFn: (u: ConnectionUser) => endpoints.removeConnectionUser(connection.id, u.email),
    onSuccess: (_r, u) => {
      accessChanged(qc);
      toast(`Removed ${u.email}'s access`);
      setRemoving(null);
    },
  });

  function invite(e: FormEvent) {
    e.preventDefault();
    setAccess.mutate({ email: email.trim(), accessType: role, isNew: true });
  }

  const inviteError = setAccess.error instanceof ApiError && setAccess.variables?.isNew ? setAccess.error.message : undefined;

  return (
    <div className="grid team-layout">
      <div className="card">
        <div className="card-head">
          <h2 className="card-title">
            Users <span className="faint" style={{ fontSize: 12.5, fontWeight: 500 }}>— access to <em>this</em> database</span>
          </h2>
        </div>
        {users.isPending && <div style={{ padding: 16 }}><Loading /></div>}
        {users.isError && <div style={{ padding: 16 }}><ErrorAlert error={users.error} /></div>}
        {users.data && (
          <div className="table-wrap">
            <table className="tbl">
              <thead>
                <tr>
                  <th>Member</th>
                  <th>Role on this database</th>
                  <th style={{ width: 150 }} aria-label="Actions" />
                </tr>
              </thead>
              <tbody>
                {users.data.map((u) => (
                  <tr key={u.email}>
                    <td>
                      <span className="member-cell">
                        <Avatar name={u.name} email={u.email} pending={u.status === 'pending'} />
                        <span className="who">
                          <strong>{u.email.toLowerCase() === user.email.toLowerCase() ? 'you' : u.name ?? u.email}</strong>
                          <div className="faint" style={{ fontSize: 11.5 }}>
                            {u.name && u.email}
                            {u.status === 'pending' && ' · invitation pending'}
                          </div>
                        </span>
                      </span>
                    </td>
                    <td>
                      {u.role === 'organisationAdmin' ? (
                        <RoleTag role="organisationAdmin" title="Members of the owning organisation have full access">
                          Org admin · full access
                        </RoleTag>
                      ) : (
                        <Segmented
                          size="sm"
                          label={`Role for ${u.email}`}
                          value={u.role}
                          onChange={(v) => setAccess.mutate({ email: u.email, accessType: v })}
                          options={ROLE_OPTIONS}
                        />
                      )}
                    </td>
                    <td style={{ textAlign: 'right' }}>
                      {u.role !== 'organisationAdmin' && (
                        <Button variant="ghost" size="sm" onClick={() => setRemoving(u)}>
                          Remove access
                        </Button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
        <div className="faint" style={{ fontSize: 12, padding: '12px 16px', borderTop: '1px solid var(--border)' }}>
          No entry = no access to this database at all. Removing access hides the database and all its reports for that person.
        </div>
      </div>

      <div className="card">
        <div className="card-head">
          <h2 className="card-title">Give someone access</h2>
        </div>
        <form className="card-body" onSubmit={invite} noValidate>
          <Field label="Email address" error={inviteError}>
            {(id) => <Input id={id} type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="colleague@company.com" invalid={!!inviteError} />}
          </Field>
          <Field label="Role">
            {(id) => (
              <Select id={id} value={role} onChange={(e) => setRole(e.target.value as AccessType)}>
                {ROLE_OPTIONS.map((r) => (
                  <option key={r.value} value={r.value}>
                    {r.label} — {ROLES[r.value].description}
                  </option>
                ))}
              </Select>
            )}
          </Field>
          <Button type="submit" variant="primary" className="btn-block" loading={setAccess.isPending && setAccess.variables?.isNew} disabled={!email.trim()}>
            Send invite
          </Button>
          <p className="hint faint" style={{ fontSize: 12, marginTop: 10 }}>
            People without an account get an email with a sign-up link; their access starts when they register.
          </p>
        </form>
      </div>

      {removing && (
        <ConfirmDialog
          title={`Remove ${removing.email}?`}
          message={<>They will immediately lose access to <strong>{connection.name}</strong> and its reports. Reports they created remain.</>}
          confirmLabel="Remove access"
          loading={remove.isPending}
          error={remove.error}
          onConfirm={() => remove.mutate(removing)}
          onClose={() => setRemoving(null)}
        />
      )}
    </div>
  );
}

// ------------------------------------------------------------------ Model tab

function ModelTab({ connectionId }: { connectionId: number }) {
  const tables = useTables(connectionId);
  const [selected, setSelected] = useState<string | null>(null);
  const [filter, setFilter] = useState('');

  if (tables.isPending) return <div className="card card-pad"><Loading label="Connecting to your database…" /></div>;
  if (tables.isError) return <ErrorAlert error={tables.error} title="Couldn't load the database model" />;

  const list = tables.data;
  if (list.length === 0) {
    return (
      <div className="card card-pad">
        <EmptyState icon={<IconTable />} title="No tables found">
          The connected login can't see any tables in this database. Check the user's permissions.
        </EmptyState>
      </div>
    );
  }
  const current = list.find((t) => t.displayName === selected) ?? list[0];
  const visible = list.filter((t) => t.displayName.toLowerCase().includes(filter.trim().toLowerCase()));

  return (
    <div className="card">
      <div className="card-head">
        <h2 className="card-title">Database model</h2>
        <span className="spacer" />
        <Badge tone="info" dot>
          {pluralize(list.length, 'table')}
        </Badge>
      </div>
      <div className="card-body model-layout">
        <div>
          <Input placeholder="Filter tables…" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="Filter tables" style={{ marginBottom: 8 }} />
          <div className="model-tree" role="listbox" aria-label="Tables">
            {visible.map((t) => (
              <button
                key={t.displayName}
                type="button"
                role="option"
                aria-selected={t === current}
                className={`tbl-row ${t === current ? 'active' : ''}`}
                onClick={() => setSelected(t.displayName)}
              >
                <IconTable /> <span>{t.displayName}</span>
              </button>
            ))}
          </div>
        </div>
        <TableDetail table={current} tables={list} onSelect={setSelected} />
      </div>
    </div>
  );
}

function TableDetail({ table, tables, onSelect }: { table: Table; tables: Table[]; onSelect: (t: string) => void }) {
  const rel = relationshipsOf(table.displayName, tables);
  return (
    <div>
      <div className="row" style={{ justifyContent: 'space-between', marginBottom: 8 }}>
        <strong style={{ fontSize: 13.5 }}>{table.displayName}</strong>
        <span className="faint" style={{ fontSize: 11.5 }}>{pluralize(table.columns.length, 'column')}</span>
      </div>
      <div className="col-list">
        {table.columns.map((c) => (
          <div className="col-row" key={c.name}>
            <span className="col-type">
              {c.dataType}
              {c.isPrimaryKey ? ' · PK' : ''}
              {c.referencesTable ? ' · FK' : ''}
            </span>
            <span className="grow">{c.name}</span>
            {c.referencesTable && (
              <span className="faint" style={{ fontSize: 11.5 }}>
                → {c.referencesTable}.{c.referencesColumn}
              </span>
            )}
          </div>
        ))}
      </div>
      <div className="section-label" style={{ marginBottom: 8 }}>
        Related tables
      </div>
      {rel.parents.length + rel.children.length === 0 ? (
        <p className="faint" style={{ fontSize: 12.5 }}>No foreign-key relationships found for this table.</p>
      ) : (
        <div className="row wrap" style={{ gap: 8 }}>
          {rel.parents.map((r) => (
            <button key={`p${r.childColumn}`} type="button" className="rel-chip" onClick={() => onSelect(r.parentTable)} title={`${table.displayName}.${r.childColumn} → ${r.parentTable}.${r.parentColumn}`}>
              {r.parentTable} · many : 1
            </button>
          ))}
          {rel.children.map((r) => (
            <button key={`c${r.childTable}${r.childColumn}`} type="button" className="rel-chip" onClick={() => onSelect(r.childTable)} title={`${r.childTable}.${r.childColumn} → ${table.displayName}.${r.parentColumn}`}>
              {r.childTable} · 1 : many
            </button>
          ))}
        </div>
      )}
      <div className="faint" style={{ fontSize: 11.5, marginTop: 10 }}>
        Used by the wizard and node builder to suggest related tables when joining.
      </div>
    </div>
  );
}

