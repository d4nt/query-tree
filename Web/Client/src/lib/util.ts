// Small shared helpers: formatting, DB type metadata, roles.
import type { AccessType, CellValue, ConnectionPermissions, DbType } from './types';

// ------------------------------------------------------------------ people

export function initials(name?: string | null, email?: string | null): string {
  const parts = (name ?? '').trim().split(/\s+/).filter(Boolean);
  if (parts.length >= 2) return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  const local = (email ?? '?').split('@')[0];
  const bits = local.split(/[._-]+/).filter(Boolean);
  if (bits.length >= 2) return (bits[0][0] + bits[1][0]).toUpperCase();
  return local.slice(0, 2).toUpperCase();
}

export function avatarClass(key: string): string {
  let h = 0;
  for (const ch of key.toLowerCase()) h = (h * 31 + ch.charCodeAt(0)) % 9973;
  return `av-${(h % 5) + 1}`;
}

export function fullName(first?: string | null, last?: string | null): string {
  return `${first ?? ''} ${last ?? ''}`.trim();
}

/** "priya@northwind-trading.com" → "priya@northwind…" for dense tables. */
export function shortEmail(email: string, max = 22): string {
  return email.length <= max ? email : email.slice(0, max - 1) + '…';
}

// ------------------------------------------------------------------ dates & numbers

export function formatDate(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return iso;
  return d.toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' });
}

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return iso;
  return d.toLocaleString(undefined, { year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' });
}

export function formatDateTimeUtc(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (isNaN(d.getTime())) return iso;
  return `${d.toLocaleString(undefined, { year: 'numeric', month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: 'UTC' })} UTC`;
}

export function formatTime(d: Date): string {
  return d.toLocaleTimeString(undefined, { hour: '2-digit', minute: '2-digit' });
}

/** "2 min ago", "3 days ago", falling back to a date for anything older than a month. */
export function timeAgo(iso: string | Date | null | undefined): string {
  if (!iso) return '—';
  const d = typeof iso === 'string' ? new Date(iso) : iso;
  const secs = Math.round((Date.now() - d.getTime()) / 1000);
  if (isNaN(secs)) return '—';
  if (secs < 45) return 'just now';
  const mins = Math.round(secs / 60);
  if (mins < 60) return `${mins} min ago`;
  const hours = Math.round(mins / 60);
  if (hours < 24) return `${hours} h ago`;
  const days = Math.round(hours / 24);
  if (days === 1) return 'yesterday';
  if (days < 30) return `${days} days ago`;
  return formatDate(d.toISOString());
}

const nf = new Intl.NumberFormat();
export function formatNumber(n: number): string {
  return nf.format(n);
}

export function pluralize(n: number, singular: string, plural?: string): string {
  return `${formatNumber(n)} ${n === 1 ? singular : plural ?? singular + 's'}`;
}

// ------------------------------------------------------------------ result cells

const NUMERIC_TYPE = /int|numeric|decimal|double|float|real|money|number|serial/i;
const DATE_TYPE = /date|time/i;
/** time, time(7), timetz, time(6) without time zone, …: not timestamp or datetime. */
const TIME_OF_DAY_TYPE = /^\s*time(tz)?\s*(\(\s*\d+\s*\))?(\s+with(out)?\s+time\s+zone)?\s*$/i;

export function isNumericType(type: string | undefined): boolean {
  return !!type && NUMERIC_TYPE.test(type);
}

export function isDateType(type: string | undefined): boolean {
  return !!type && DATE_TYPE.test(type) && !/interval/i.test(type);
}

/** A time with no date (`isDateType` matches these too): relative dates such as "last 7 days" mean nothing on it. */
export function isTimeOfDayType(type: string | undefined): boolean {
  return !!type && TIME_OF_DAY_TYPE.test(type);
}

export function formatCell(value: CellValue, type?: string): string {
  if (value === null || value === undefined) return '';
  if (typeof value === 'boolean') return value ? 'true' : 'false';
  if (typeof value === 'number') {
    // Fixed-point columns (amounts) keep their cents: 5475 → 5,475.00.
    if (type && /numeric|decimal|money/i.test(type)) return value.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 6 });
    return Number.isInteger(value) ? String(value) : value.toLocaleString(undefined, { maximumFractionDigits: 6 });
  }
  if (isDateType(type) && /^\d{4}-\d{2}-\d{2}T/.test(value)) {
    // Dates without a time component display as plain dates.
    return value.endsWith('T00:00:00') ? value.slice(0, 10) : value.replace('T', ' ');
  }
  return value;
}

export function compareCells(a: CellValue, b: CellValue): number {
  if (a === b) return 0;
  if (a === null || a === undefined) return 1;
  if (b === null || b === undefined) return -1;
  if (typeof a === 'number' && typeof b === 'number') return a - b;
  return String(a).localeCompare(String(b), undefined, { numeric: true, sensitivity: 'base' });
}

// ------------------------------------------------------------------ email lists

export function parseEmails(text: string): string[] {
  return text
    .split(/[\s,;]+/)
    .map((s) => s.trim())
    .filter(Boolean);
}

export const EMAIL_RE = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

// ------------------------------------------------------------------ database types

export const DB_TYPES: { value: DbType; label: string; short: string; dialect: string; port: number; cls: string }[] = [
  { value: 'sqlserver', label: 'Microsoft SQL Server', short: 'MSSQL', dialect: 'MSSQL', port: 1433, cls: 'db-mssql' },
  { value: 'postgresql', label: 'PostgreSQL', short: 'PG', dialect: 'PostgreSQL', port: 5432, cls: 'db-pg' },
  { value: 'mysql', label: 'MySQL', short: 'MY', dialect: 'MySQL', port: 3306, cls: 'db-mysql' },
  // No host/port of its own: the account identifier names <account>.snowflakecomputing.com:443.
  { value: 'snowflake', label: 'Snowflake', short: 'SF', dialect: 'Snowflake', port: 443, cls: 'db-snowflake' },
];

export function dbType(value: string) {
  return DB_TYPES.find((t) => t.value === value) ?? DB_TYPES[1];
}

// ------------------------------------------------------------------ roles

export interface RoleMeta {
  label: string;
  /** `perm-*` class for the role tag. */
  className: string;
  description: string;
}

/** The per-database roles, as people see them. */
export const ROLES: Record<AccessType, RoleMeta> = {
  admin: { label: 'Admin', className: 'perm-admin', description: 'full control' },
  reportBuilder: { label: 'Builder', className: 'perm-builder', description: 'can create & edit reports' },
  reportViewer: { label: 'Viewer', className: 'perm-viewer', description: 'can run & view reports' },
};

/** Most privileged first. */
export const ROLE_ORDER: AccessType[] = ['admin', 'reportBuilder', 'reportViewer'];

/** Members of a database's own organisation: full access to all its databases. */
const ORG_ADMIN_ROLE: RoleMeta = { label: 'Org admin', className: 'perm-admin', description: 'full access to every database' };
export const NO_ACCESS_ROLE: RoleMeta = { label: 'no access', className: 'perm-none', description: 'invisible to that database' };

export type RoleKey = AccessType | 'organisationAdmin' | 'none';

export function roleMeta(role: RoleKey): RoleMeta {
  return role === 'organisationAdmin' ? ORG_ADMIN_ROLE : role === 'none' ? NO_ACCESS_ROLE : ROLES[role] ?? NO_ACCESS_ROLE;
}

/** The role a set of connection permissions amounts to. */
export function roleFromPermissions(p: ConnectionPermissions): AccessType {
  if (p.canDeleteDatabase || p.canManageAccess) return 'admin';
  return p.canModifyQuery ? 'reportBuilder' : 'reportViewer';
}

export function slugify(s: string): string {
  return s.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '') || 'report';
}

/** ASP.NET Identity's default password policy (Program.cs sets the 8-character minimum). */
export const PASSWORD_HINT = 'At least 8 characters, with upper- and lower-case letters, a number and a symbol.';
