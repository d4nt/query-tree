// "My databases" — the home dashboard (design: home.html).
import { Link } from 'react-router-dom';
import { useQueries, useQuery, useQueryClient } from '@tanstack/react-query';
import { endpoints } from '../lib/api';
import { usePageTitle, useSession } from '../state/session';
import type { ConnectionSummary } from '../lib/types';
import { Badge, Button, ButtonLink, EmptyState, ErrorAlert, Skeleton } from '../components/ui';
import { IconAlert, IconClock, IconDatabase, IconLock, IconMail, IconPlus, IconTeam } from '../components/icons';
import { dbType, formatNumber, pluralize, timeAgo } from '../lib/util';

type Health = { state: 'checking' } | { state: 'ok'; at: number } | { state: 'error'; at: number };

export function HomePage() {
  usePageTitle('My databases');
  const { organisation } = useSession();
  const qc = useQueryClient();

  const conns = useQuery({ queryKey: ['connections'], queryFn: endpoints.listConnections });
  const members = useQuery({ queryKey: ['members'], queryFn: endpoints.members, staleTime: 60_000 });
  const org = useQuery({ queryKey: ['organisation'], queryFn: endpoints.organisation, staleTime: 60_000 });

  // Live "is it reachable?" check per connection (pings the database server-side).
  const statuses = useQueries({
    queries: (conns.data ?? []).map((c) => ({
      queryKey: ['connection-status', c.id],
      queryFn: () => endpoints.connectionStatus(c.id),
      staleTime: 5 * 60_000,
      retry: false,
    })),
  });
  const health = (i: number): Health => {
    const s = statuses[i];
    if (!s || s.isFetching) return { state: 'checking' };
    if (s.data?.status === 'ok') return { state: 'ok', at: s.dataUpdatedAt };
    return { state: 'error', at: s.dataUpdatedAt || s.errorUpdatedAt };
  };

  const list = conns.data ?? [];
  const reports = list.reduce((n, c) => n + c.queryCount, 0);
  const scheduled = list.reduce((n, c) => n + c.scheduledReportCount, 0);
  const healthy = list.filter((_, i) => health(i).state === 'ok').length;
  const failing = list.filter((_, i) => health(i).state === 'error').length;
  const pending = (members.data ?? []).filter((m) => m.status === 'pending').length;
  const canAdd = true; // every signed-in user can register a database for their organisation

  return (
    <main className="page">
      <div className="page-head">
        <div className="grow">
          <h1>My databases</h1>
          <p className="subtitle">
            Databases {organisation.name ? <strong>{organisation.name}</strong> : 'your organisation'} can build reports on. Open one to
            see its reports, people with access and table model.
          </p>
        </div>
        {canAdd && list.length > 0 && (
          <ButtonLink to="/databases/new" variant="primary" size="lg" icon={<IconPlus />}>
            Connect a database
          </ButtonLink>
        )}
      </div>

      {conns.isError && <ErrorAlert error={conns.error} title="Couldn't load your databases" />}

      {conns.isPending && (
        <div className="grid grid-3">
          {[0, 1, 2].map((i) => (
            <div key={i} className="card conn-card" aria-hidden="true">
              <Skeleton width="60%" height={18} />
              <Skeleton width="90%" />
              <Skeleton width="40%" />
            </div>
          ))}
        </div>
      )}

      {conns.isSuccess && list.length === 0 && <FirstRun />}

      {conns.isSuccess && list.length > 0 && (
        <>
          <div className="grid grid-4 home-stats">
            <div className="card stat">
              <div className="n">{formatNumber(list.length)}</div>
              <div className="l">Databases</div>
              <div className="sub">
                {statuses.some((s) => s.isFetching)
                  ? 'checking connections…'
                  : `${healthy} healthy${failing ? ` · ${failing} unreachable` : ''}`}
              </div>
            </div>
            <div className="card stat">
              <div className="n">{formatNumber(reports)}</div>
              <div className="l">Reports</div>
              <div className="sub">across {pluralize(list.length, 'database')}</div>
            </div>
            <div className="card stat">
              <div className="n">{formatNumber(scheduled)}</div>
              <div className="l">Scheduled emails</div>
              <div className="sub">{scheduled ? 'sent automatically' : 'none scheduled yet'}</div>
            </div>
            <div className="card stat">
              <div className="n">{org.data ? formatNumber(org.data.userCount) : '–'}</div>
              <div className="l">Team members</div>
              <div className="sub">{pending ? pluralize(pending, 'pending invitation') : 'no pending invitations'}</div>
            </div>
          </div>

          <div className="grid grid-3">
            {list.map((c, i) => (
              <ConnectionCard
                key={c.id}
                c={c}
                health={health(i)}
                onRetest={() => qc.invalidateQueries({ queryKey: ['connection-status', c.id] })}
              />
            ))}
          </div>

          <div className="divider" />
          <div className="callout-dashed">
            <div className="empty-icon">
              <IconMail />
            </div>
            <div className="grow">
              <strong style={{ fontSize: 13.5 }}>No database of your own to connect?</strong>
              <div className="muted" style={{ fontSize: 12.5, marginTop: 2 }}>
                Invite a technical colleague to set one up for you — they'll receive a link to create the connection for this organisation.
              </div>
            </div>
            <ButtonLink to="/team?invite=1" variant="secondary">
              Invite a colleague
            </ButtonLink>
          </div>
        </>
      )}
    </main>
  );
}

function ConnectionCard({ c, health, onRetest }: { c: ConnectionSummary; health: Health; onRetest: () => void }) {
  const t = dbType(c.type);
  return (
    <article className="card conn-card" aria-labelledby={`conn-${c.id}`}>
      <div className="conn-top">
        <div className={`db-icon ${t.cls}`} title={t.label}>
          {t.short}
        </div>
        <div className="grow">
          <div className="conn-name" id={`conn-${c.id}`}>
            <Link to={`/databases/${c.id}`}>{c.name}</Link>
            {health.state === 'checking' && <Badge>Checking…</Badge>}
            {health.state === 'ok' && (
              <Badge tone="success" dot>
                Connected
              </Badge>
            )}
            {health.state === 'error' && (
              <Badge tone="danger" dot>
                Unreachable
              </Badge>
            )}
          </div>
          <div className="conn-desc">{c.description || `${t.label} · ${c.databaseName} on ${c.server}`}</div>
        </div>
      </div>
      <div className="row wrap" style={{ gap: 8 }}>
        {c.organisationName && (
          <Badge>
            <IconTeam /> {c.organisationName}
          </Badge>
        )}
        <Badge>{pluralize(c.queryCount, 'report')}</Badge>
        <Badge>{formatNumber(c.scheduledReportCount)} scheduled</Badge>
        {c.useSsh && (
          <Badge>
            <IconLock /> SSH
          </Badge>
        )}
      </div>
      <div className="conn-meta">
        {health.state === 'error' ? (
          <span className="text-danger">
            <IconAlert /> Couldn't reach the database
          </span>
        ) : (
          <span>
            <IconClock /> {health.state === 'ok' ? `Last checked ${timeAgo(new Date(health.at))}` : 'Checking connection…'}
          </span>
        )}
        <span style={{ marginLeft: 'auto', display: 'flex', gap: 4 }}>
          {health.state === 'error' ? (
            <>
              <Button size="sm" onClick={onRetest}>
                Test connection
              </Button>
              {c.permissions.canModifyDatabase && (
                <ButtonLink to={`/databases/${c.id}/edit`} variant="ghost" size="sm">
                  Fix
                </ButtonLink>
              )}
            </>
          ) : (
            <>
              <ButtonLink to={`/databases/${c.id}`} variant="ghost" size="sm" aria-label={`Open ${c.name}`}>
                Open
              </ButtonLink>
              {c.permissions.canModifyDatabase && (
                <ButtonLink to={`/databases/${c.id}/edit`} variant="ghost" size="sm" aria-label={`Edit ${c.name}`}>
                  Edit
                </ButtonLink>
              )}
            </>
          )}
        </span>
      </div>
    </article>
  );
}

function FirstRun() {
  return (
    <div className="card card-pad" style={{ padding: '36px 28px' }}>
      <EmptyState icon={<IconDatabase />} title="Connect your first database">
        QueryTree builds reports on Microsoft SQL Server, PostgreSQL and MySQL databases. Choose how you'd like to get started.
      </EmptyState>
      <div className="onboard-choice">
        <div className="card onboard-card">
          <div className="empty-icon">
            <IconDatabase />
          </div>
          <h3>I have the connection details</h3>
          <p className="muted" style={{ fontSize: 13 }}>
            Server, database name and a read-only login. Optionally through an SSH tunnel.
          </p>
          <ButtonLink to="/databases/new" variant="primary" icon={<IconPlus />} style={{ alignSelf: 'flex-start' }}>
            Connect a database
          </ButtonLink>
        </div>
        <div className="card onboard-card">
          <div className="empty-icon">
            <IconMail />
          </div>
          <h3>Someone else looks after the database</h3>
          <p className="muted" style={{ fontSize: 13 }}>
            Invite a technical colleague — they'll get a link to set up the connection for your organisation.
          </p>
          <ButtonLink to="/team?invite=1" variant="secondary" style={{ alignSelf: 'flex-start' }}>
            Invite a colleague
          </ButtonLink>
        </div>
      </div>
    </div>
  );
}
