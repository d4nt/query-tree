// What the two report editors (visual builder, guided wizard) share: loading the report,
// its database and tables from the route; refusing people who may only view reports; and
// saving.
//
// Routes: /reports/:id/builder|wizard edit a saved report; /databases/:id/builder and
// /databases/:id/reports/new start a new one on that database.
import type { ReactNode } from 'react';
import { useLocation, useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { endpoints } from '../../lib/api';
import type { Connection, Query, Table } from '../../lib/types';
import { reportSaved, useConnection, useReport, useTables } from '../../lib/queries';
import { usePageTitle } from '../../state/session';
import { Alert, ErrorAlert, Loading, useToast } from '../../components/ui';

/** Loads what an editor needs for the current route. */
export function useReportEditorData() {
  const params = useParams();
  const { pathname } = useLocation();
  const reportId = params.id && pathname.startsWith('/reports/') ? Number(params.id) : null;

  const report = useReport(reportId);
  const connectionId = reportId != null ? report.data?.connectionId : Number(params.id);
  const connection = useConnection(connectionId);
  const tables = useTables(connectionId);
  usePageTitle(report.data ? `Edit ${report.data.name}` : 'New report');

  return { reportId, connectionId, report, connection, tables };
}

export interface LoadedEditor {
  /** Null for a new report. */
  reportId: number | null;
  report: Query | null;
  connection: Connection;
  tables: Table[];
}

/**
 * Renders the editor once everything has loaded, or the error / loading / "you can't build
 * reports here" state in its place.
 */
export function ReportEditorGate({
  data,
  editorName,
  pageClassName,
  children,
}: {
  data: ReturnType<typeof useReportEditorData>;
  /** "builder" / "wizard", for the error title. */
  editorName: string;
  pageClassName: string;
  children: (loaded: LoadedEditor) => ReactNode;
}) {
  const { reportId, report, connection, tables } = data;
  const page = (content: ReactNode) => <main className={pageClassName}>{content}</main>;

  const error = report.error ?? connection.error;
  if (error) return page(<ErrorAlert error={error} title={`Couldn't open the ${editorName}`} />);
  const conn = connection.data;
  if ((reportId != null && report.isPending) || !conn) return page(<Loading />);
  if (!conn.permissions.canModifyQuery) {
    return page(
      <Alert tone="warning" title="You can view reports on this database, but not build them">
        Ask an administrator of <strong>{conn.name}</strong> for the Report Builder role.
      </Alert>
    );
  }
  if (tables.isError) return page(<ErrorAlert error={tables.error} title="Couldn't load the database's tables" />);
  if (tables.isPending) return page(<Loading label="Connecting to your database…" />);

  return children({ reportId, report: report.data ?? null, connection: conn, tables: tables.data });
}

export interface SaveReportRequest {
  name: string;
  description: string;
  queryDefinition: string;
  /** 'view' opens the saved report afterwards; otherwise the editor stays open. */
  then?: 'view';
}

/**
 * Creates or updates the report, refreshes the cached lists, says so, and moves on: to
 * the report when asked, or (for a new report) to the editor route of the saved report.
 * `onSaved` runs first, so the editor can clear its unsaved-changes flag before leaving.
 */
export function useSaveReport({
  reportId,
  connectionId,
  editorPath,
  onSaved,
}: {
  reportId: number | null;
  connectionId: number;
  /** The editor's route for a saved report, e.g. id => `/reports/${id}/builder`. */
  editorPath: (id: number) => string;
  onSaved: (saved: Query) => void;
}) {
  const qc = useQueryClient();
  const toast = useToast();
  const navigate = useNavigate();

  return useMutation({
    mutationFn: async ({ name, description, queryDefinition, then }: SaveReportRequest) => {
      const payload = { name: name.trim(), description: description.trim() || null, queryDefinition };
      const saved = reportId != null ? await endpoints.updateQuery(reportId, payload) : await endpoints.createQuery({ connectionId, ...payload });
      return { saved, then };
    },
    onSuccess: ({ saved, then }) => {
      onSaved(saved);
      reportSaved(qc, saved);
      toast(`Saved “${saved.name}”`);
      // Let the unsaved-changes flag clear before navigating so the guard doesn't fire.
      setTimeout(() => {
        if (then === 'view') navigate(`/reports/${saved.id}`);
        else if (reportId == null) navigate(editorPath(saved.id), { replace: true });
      });
    },
  });
}
