// App shell from the design mockups: fixed dark sidebar (brand, primary nav with badges,
// organisation card) + light topbar. Pages may take over the topbar with <Topbar>
// (breadcrumbs, status badges, actions); otherwise it shows the global search.
import { appUrl } from '../lib/basePath';
import { createContext, useContext, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { createPortal } from 'react-dom';
import { Link, NavLink, Outlet, useNavigate } from 'react-router-dom';
import { useQuery } from '@tanstack/react-query';
import { useApp, useSession } from '../state/session';
import { endpoints } from '../lib/api';
import { Avatar } from '../components/ui';
import { IconBrand, IconDatabase, IconLogout, IconMail, IconReport, IconSearch, IconTeam, IconUser } from '../components/icons';
import { dbType, fullName, shortEmail } from '../lib/util';

// ------------------------------------------------------------------ topbar slot

interface TopbarSlot {
  el: HTMLElement | null;
  claim: () => () => void;
}
const TopbarContext = createContext<TopbarSlot>({ el: null, claim: () => () => {} });

/** Renders its children into the shell's topbar instead of the default search. */
export function Topbar({ children }: { children: ReactNode }) {
  const { el, claim } = useContext(TopbarContext);
  useEffect(() => claim(), [claim]);
  return el ? createPortal(children, el) : null;
}

/** Breadcrumb trail for the topbar: My databases / Sales & Orders / Report. */
export function Breadcrumbs({ items }: { items: { label: string; to?: string }[] }) {
  return (
    <nav className="breadcrumb topbar-crumbs" aria-label="Breadcrumb">
      {items.map((item, i) => (
        <span key={i}>
          {i > 0 && <span className="sep">/</span>}
          {item.to ? <Link to={item.to}>{item.label}</Link> : <span aria-current="page" className="crumb-current">{item.label}</span>}
        </span>
      ))}
    </nav>
  );
}

// ------------------------------------------------------------------ shell

export function Shell() {
  const { settings, sessionChanged } = useApp();
  const { user, organisation } = useSession();
  const navigate = useNavigate();

  const [topbarEl, setTopbarEl] = useState<HTMLElement | null>(null);
  const [claims, setClaims] = useState(0);
  const slot = useMemo<TopbarSlot>(
    () => ({
      el: topbarEl,
      claim: () => {
        setClaims((c) => c + 1);
        return () => setClaims((c) => c - 1);
      },
    }),
    [topbarEl]
  );

  const invitations = useQuery({ queryKey: ['invitations'], queryFn: endpoints.invitations, retry: false, staleTime: 60_000 });
  const inviteCount = (invitations.data?.organisations.length ?? 0) + (invitations.data?.databases.length ?? 0);

  const displayName = fullName(user.firstName, user.lastName) || user.email;

  async function signOut() {
    await endpoints.logout().catch(() => {});
    await sessionChanged();
    navigate('/login', { replace: true });
  }

  const navClass = ({ isActive }: { isActive: boolean }) => `nav-item ${isActive ? 'active' : ''}`;

  return (
    <TopbarContext.Provider value={slot}>
      <a className="skip-link" href="#main">
        Skip to content
      </a>
      <div className="app">
        <aside className="sidebar" aria-label="Primary">
          <Link to="/" className="brand">
            {settings.systemLogo ? (
              <span className="brand-mark brand-mark-logo"><img src={appUrl(settings.systemLogo)} alt="" /></span>
            ) : (
              <span className="brand-mark">
                <IconBrand />
              </span>
            )}
            {settings.systemName}
          </Link>

          <nav>
            <NavLink to="/" end className={navClass}>
              <IconDatabase />
              My databases
            </NavLink>
            <NavLink to="/team" className={navClass}>
              <IconTeam />
              My team
            </NavLink>
            <NavLink to="/invitations" className={navClass}>
              <IconMail />
              Invitations
              {inviteCount > 0 && (
                <span className="nav-badge" aria-label={`${inviteCount} pending`}>
                  {inviteCount}
                </span>
              )}
            </NavLink>

            <div className="nav-section">Account</div>
            <NavLink to="/account" className={navClass}>
              <IconUser />
              Profile &amp; security
            </NavLink>
            <button type="button" className="nav-item nav-button" onClick={signOut}>
              <IconLogout />
              Log out
            </button>
          </nav>

          <div className="org">
            <div className="row">
              <Avatar name={displayName} email={user.email} />
              <div className="grow">
                <div className="org-name">{organisation.name || 'My organisation'}</div>
                <div className="org-sub" title={user.email}>
                  {shortEmail(user.email, 18)} · Admin
                </div>
              </div>
            </div>
          </div>
        </aside>

        <div className="main">
          <header className="topbar">
            <div className="topbar-slot" ref={setTopbarEl} />
            {claims === 0 && <GlobalSearch />}
            {claims === 0 && <span className="spacer" />}
            <Link to="/account" className="topbar-avatar" title={displayName}>
              <Avatar name={displayName} email={user.email} />
              <span className="sr-only">Profile &amp; security</span>
            </Link>
          </header>
          <div id="main" className="main-content" tabIndex={-1}>
            <Outlet />
          </div>
        </div>
      </div>
    </TopbarContext.Provider>
  );
}

// ------------------------------------------------------------------ global search (⌘K)

function GlobalSearch() {
  const navigate = useNavigate();
  const [q, setQ] = useState('');
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(0);
  const boxRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLInputElement>(null);

  const conns = useQuery({ queryKey: ['connections'], queryFn: endpoints.listConnections, staleTime: 60_000 });
  const reports = useQuery({
    queryKey: ['search-reports', conns.data?.map((c) => c.id).join(',')],
    enabled: open && !!conns.data,
    staleTime: 60_000,
    queryFn: async () => {
      const lists = await Promise.all(
        (conns.data ?? []).map((c) =>
          endpoints
            .listQueries(c.id)
            .then((qs) => qs.map((x) => ({ id: x.id, name: x.name, connection: c.name })))
            .catch(() => [])
        )
      );
      return lists.flat();
    },
  });

  const term = q.trim().toLowerCase();
  const results = useMemo(() => {
    if (!term) return [] as { key: string; label: string; sub: string; to: string; kind: 'db' | 'report'; dbType?: string }[];
    const dbs = (conns.data ?? [])
      .filter((c) => [c.name, c.databaseName, c.description ?? ''].some((s) => s.toLowerCase().includes(term)))
      .slice(0, 5)
      .map((c) => ({ key: `d${c.id}`, label: c.name, sub: dbType(c.type).label, to: `/databases/${c.id}`, kind: 'db' as const, dbType: c.type }));
    const reps = (reports.data ?? [])
      .filter((r) => r.name.toLowerCase().includes(term))
      .slice(0, 8)
      .map((r) => ({ key: `r${r.id}`, label: r.name, sub: r.connection, to: `/reports/${r.id}`, kind: 'report' as const }));
    return [...dbs, ...reps];
  }, [term, conns.data, reports.data]);

  useEffect(() => setActive(0), [term]);

  useEffect(() => {
    const onDoc = (e: MouseEvent) => boxRef.current && !boxRef.current.contains(e.target as Node) && setOpen(false);
    const onKey = (e: KeyboardEvent) => {
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        inputRef.current?.focus();
        setOpen(true);
      }
    };
    document.addEventListener('mousedown', onDoc);
    window.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('mousedown', onDoc);
      window.removeEventListener('keydown', onKey);
    };
  }, []);

  const go = (to: string) => {
    setOpen(false);
    setQ('');
    navigate(to);
  };

  const isMac = typeof navigator !== 'undefined' && /mac/i.test(navigator.platform);

  return (
    <div className="search search-box" ref={boxRef}>
      <IconSearch />
      <input
        ref={inputRef}
        role="combobox"
        aria-expanded={open && !!term}
        aria-controls="global-search-results"
        aria-label="Search reports and databases"
        placeholder="Search reports, databases…"
        value={q}
        onChange={(e) => {
          setQ(e.target.value);
          setOpen(true);
        }}
        onFocus={() => setOpen(true)}
        onKeyDown={(e) => {
          if (e.key === 'ArrowDown') {
            e.preventDefault();
            setActive((a) => Math.min(a + 1, results.length - 1));
          } else if (e.key === 'ArrowUp') {
            e.preventDefault();
            setActive((a) => Math.max(a - 1, 0));
          } else if (e.key === 'Enter' && results[active]) {
            go(results[active].to);
          } else if (e.key === 'Escape') {
            setOpen(false);
            inputRef.current?.blur();
          }
        }}
      />
      <kbd>{isMac ? '⌘K' : 'Ctrl K'}</kbd>
      {open && term && (
        <div className="search-pop" id="global-search-results" role="listbox">
          {results.length === 0 && (
            <div className="search-empty">{reports.isFetching ? 'Searching…' : `No reports or databases match “${q.trim()}”.`}</div>
          )}
          {results.map((r, i) => (
            <button
              key={r.key}
              type="button"
              role="option"
              aria-selected={i === active}
              className={`search-item ${i === active ? 'active' : ''}`}
              onMouseEnter={() => setActive(i)}
              onClick={() => go(r.to)}
            >
              {r.kind === 'db' ? (
                <span className={`db-icon db-icon-xs ${dbType(r.dbType ?? '').cls}`}>{dbType(r.dbType ?? '').short[0]}</span>
              ) : (
                <span className="search-report-icon">
                  <IconReport />
                </span>
              )}
              <span className="grow">{r.label}</span>
              <span className="faint">{r.sub}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  );
}
