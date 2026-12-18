// /legacy/Queries/Details/:id and /Queries/Details/:id (links in emails sent by the old UI) → /reports/:id.
import { Navigate, useParams } from 'react-router-dom';
import { legacyReportRoute } from '../../lib/legacyLinks';
import { NotFoundPage } from '../NotFoundPage';

export function LegacyReportRedirect() {
  const to = legacyReportRoute(useParams().id);
  return to ? <Navigate to={to} replace /> : <NotFoundPage />;
}
