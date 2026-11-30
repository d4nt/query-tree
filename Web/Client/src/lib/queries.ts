// TanStack Query keys, shared queries and cache updates in one place, so every page asks
// for (and refreshes) the same data the same way.
import { useQuery } from '@tanstack/react-query';
import type { QueryClient } from '@tanstack/react-query';
import { endpoints } from './api';
import type { Query } from './types';

/** Table lists change rarely and are slow to load (they introspect the database). */
const TABLES_STALE_MS = 5 * 60_000;
/** A status check opens a connection to the database. */
const STATUS_STALE_MS = 5 * 60_000;

/** Query keys. Keys share a prefix so a whole family can be invalidated at once. */
export const qk = {
  session: ['session'] as const,
  settings: ['settings'] as const,
  account: ['account'] as const,
  organisation: ['organisation'] as const,
  members: ['members'] as const,
  invitations: ['invitations'] as const,
  sshKeys: ['ssh-keys'] as const,
  connections: ['connections'] as const,
  connection: (id: number | undefined) => ['connection', id] as const,
  connectionStatus: (id: number) => ['connection-status', id] as const,
  connectionUsers: (id?: number) => (id == null ? (['connection-users'] as const) : (['connection-users', id] as const)),
  tables: (connectionId: number | undefined) => ['tables', connectionId] as const,
  /** The report list of one database (or, without an id, of every database). */
  reports: (connectionId?: number) => (connectionId == null ? (['queries'] as const) : (['queries', connectionId] as const)),
  /** Report lists for the global search, keyed by the databases searched. */
  reportSearch: (connectionIds?: string) => (connectionIds == null ? (['search-reports'] as const) : (['search-reports', connectionIds] as const)),
  report: (id: number | null | undefined) => ['query', id] as const,
  results: (id: number) => ['results', id] as const,
  schedule: (id: number) => ['schedule', id] as const,
};

// ------------------------------------------------------------------ shared queries

export const useConnections = (opts: { staleTime?: number } = {}) =>
  useQuery({ queryKey: qk.connections, queryFn: endpoints.listConnections, ...opts });

export const useConnection = (id: number | undefined) =>
  useQuery({ queryKey: qk.connection(id), queryFn: () => endpoints.getConnection(id!), enabled: id != null && !Number.isNaN(id) });

export const useConnectionStatus = (id: number) =>
  useQuery({ queryKey: qk.connectionStatus(id), queryFn: () => endpoints.connectionStatus(id), retry: false, staleTime: STATUS_STALE_MS });

export const useTables = (connectionId: number | undefined) =>
  useQuery({
    queryKey: qk.tables(connectionId),
    queryFn: () => endpoints.connectionTables(connectionId!),
    enabled: connectionId != null && !Number.isNaN(connectionId),
    staleTime: TABLES_STALE_MS,
  });

export const useReport = (id: number | null | undefined) =>
  useQuery({ queryKey: qk.report(id), queryFn: () => endpoints.getQuery(id!), enabled: id != null });

export const useReports = (connectionId: number) =>
  useQuery({ queryKey: qk.reports(connectionId), queryFn: () => endpoints.listQueries(connectionId) });

export const useMembers = (opts: { staleTime?: number } = {}) => useQuery({ queryKey: qk.members, queryFn: endpoints.members, ...opts });

export const useOrganisation = (opts: { staleTime?: number } = {}) =>
  useQuery({ queryKey: qk.organisation, queryFn: endpoints.organisation, ...opts });

// ------------------------------------------------------------------ cache updates after changes

/** A report was created, edited or deleted: lists, counts and search show it differently. */
export function reportsChanged(qc: QueryClient, connectionId: number) {
  qc.invalidateQueries({ queryKey: qk.reports(connectionId) });
  qc.invalidateQueries({ queryKey: qk.reportSearch() });
  qc.invalidateQueries({ queryKey: qk.connections });
  qc.invalidateQueries({ queryKey: qk.connection(connectionId) });
}

/** A report was saved: cache the saved copy, drop its old results, refresh the lists. */
export function reportSaved(qc: QueryClient, saved: Query) {
  qc.setQueryData(qk.report(saved.id), saved);
  qc.removeQueries({ queryKey: qk.results(saved.id) });
  reportsChanged(qc, saved.connectionId);
}

/** A report was deleted. */
export function reportDeleted(qc: QueryClient, report: Pick<Query, 'id' | 'connectionId'>) {
  qc.removeQueries({ queryKey: qk.report(report.id) });
  qc.removeQueries({ queryKey: qk.results(report.id) });
  qc.removeQueries({ queryKey: qk.schedule(report.id) });
  reportsChanged(qc, report.connectionId);
}

/** A report's schedule was set or removed (the report and the report lists show whether it has one). */
export function scheduleChanged(qc: QueryClient, reportId: number) {
  qc.invalidateQueries({ queryKey: qk.schedule(reportId) });
  qc.invalidateQueries({ queryKey: qk.report(reportId) });
  qc.invalidateQueries({ queryKey: qk.reports() });
  qc.invalidateQueries({ queryKey: qk.connections });
}

/** A connection's settings changed: its details, status and tables may all be different now. */
export function connectionChanged(qc: QueryClient, id: number) {
  qc.invalidateQueries({ queryKey: qk.connections });
  qc.invalidateQueries({ queryKey: qk.connection(id) });
  qc.invalidateQueries({ queryKey: qk.connectionStatus(id) });
  qc.removeQueries({ queryKey: qk.tables(id) });
}

/** Who can see which database changed (Team page, a connection's Users tab, accepting invitations). */
export function accessChanged(qc: QueryClient) {
  qc.invalidateQueries({ queryKey: qk.members });
  qc.invalidateQueries({ queryKey: qk.connectionUsers() });
  qc.invalidateQueries({ queryKey: qk.organisation });
  qc.invalidateQueries({ queryKey: qk.connections });
}
