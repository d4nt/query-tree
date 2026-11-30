// /reports/:id/edit â†’ opens the report in the builder it was made with.
// Wizard reports reopen in the wizard; any other graph needs the visual builder (even
// when the site turns the advanced builder off for *new* reports, an existing graph
// can't be represented in the wizard).
import { Navigate, useParams } from 'react-router-dom';
import { useReport } from '../../lib/queries';
import { parseDefinition } from '../../lib/graph';
import { useApp } from '../../state/session';
import { ErrorAlert, Loading } from '../../components/ui';

export function EditReportRedirect() {
  const id = Number(useParams().id);
  const { settings } = useApp();
  const query = useReport(id);

  if (query.isPending) return <main className="page"><Loading /></main>;
  if (query.isError) return <main className="page"><ErrorAlert error={query.error} /></main>;

  const def = parseDefinition(query.data.queryDefinition);
  const useWizard = def ? def.Builder === 'wizard' : !settings.allowAdvancedQuery;
  return <Navigate to={useWizard ? `/reports/${id}/wizard` : `/reports/${id}/builder`} replace />;
}
