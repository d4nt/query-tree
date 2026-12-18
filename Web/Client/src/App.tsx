// Client routes. Keep in step with Web/Api/SpaLinks.cs (links in emails).
import { lazy, Suspense } from 'react';
import { createBrowserRouter, createRoutesFromElements, Navigate, Outlet, Route, useLocation } from 'react-router-dom';
import { useApp, useBranding } from './state/session';
import { BASE_PATH } from './lib/basePath';
import { Shell } from './layout/Shell';
import { Loading } from './components/ui';
import { LoginPage, RegisterPage, ForgotPasswordPage, ResetPasswordPage, ConfirmEmailPage } from './pages/auth/AuthPages';
import { HomePage } from './pages/HomePage';
import { ConnectionFormPage } from './pages/connections/ConnectionFormPage';
import { ConnectionHubPage } from './pages/connections/ConnectionHubPage';
import { ReportPage } from './pages/reports/ReportPage';
import { EditReportRedirect } from './pages/reports/EditReportRedirect';
import { LegacyReportRedirect } from './pages/reports/LegacyReportRedirect';
import { TeamPage } from './pages/team/TeamPage';
import { InvitationsPage } from './pages/team/InvitationsPage';
import { AccountPage } from './pages/account/AccountPage';
import { NotFoundPage } from './pages/NotFoundPage';

// The visual builder pulls in React Flow; load it only when needed.
const BuilderPage = lazy(() => import('./pages/builder/BuilderPage'));
const WizardPage = lazy(() => import('./pages/wizard/WizardPage'));

function RequireAuth({ children }: { children: React.ReactNode }) {
  const { auth } = useApp();
  const location = useLocation();
  if (auth.status === 'loading') return <FullPageLoading />;
  if (auth.status === 'error') {
    return (
      <div className="auth-wrap">
        <div className="card card-pad" style={{ maxWidth: 420 }}>
          <h2>Can't reach QueryTree</h2>
          <p className="muted" style={{ margin: '8px 0 16px' }}>{auth.message}</p>
          <button className="btn btn-primary" onClick={() => window.location.reload()}>
            Try again
          </button>
        </div>
      </div>
    );
  }
  if (auth.status === 'signedOut') {
    const returnUrl = location.pathname + location.search;
    return <Navigate to={returnUrl === '/' ? '/login' : `/login?returnUrl=${encodeURIComponent(returnUrl)}`} replace />;
  }
  return <>{children}</>;
}

function PublicOnly({ children }: { children: React.ReactNode }) {
  const { auth } = useApp();
  if (auth.status === 'loading') return <FullPageLoading />;
  if (auth.status === 'signedIn') return <Navigate to="/" replace />;
  return <>{children}</>;
}

function FullPageLoading() {
  return (
    <div className="auth-wrap">
      <Loading label="Loading…" />
    </div>
  );
}

function RootLayout() {
  useBranding();
  return (
    <Suspense fallback={<FullPageLoading />}>
      <Outlet />
    </Suspense>
  );
}

export const router = createBrowserRouter(
  createRoutesFromElements(
    <Route element={<RootLayout />}>
      <Route path="/login" element={<PublicOnly><LoginPage /></PublicOnly>} />
      <Route path="/register" element={<PublicOnly><RegisterPage /></PublicOnly>} />
      <Route path="/forgot-password" element={<PublicOnly><ForgotPasswordPage /></PublicOnly>} />
      <Route path="/reset-password" element={<ResetPasswordPage />} />
      <Route path="/confirm-email" element={<ConfirmEmailPage />} />
      <Route path="/legacy/Queries/Details/:id" element={<LegacyReportRedirect />} />
      <Route path="/Queries/Details/:id" element={<LegacyReportRedirect />} />

      <Route element={<RequireAuth><Shell /></RequireAuth>}>
        <Route index element={<HomePage />} />
        <Route path="databases/new" element={<ConnectionFormPage />} />
        <Route path="databases/:id" element={<ConnectionHubPage />} />
        <Route path="databases/:id/edit" element={<ConnectionFormPage />} />
        <Route path="databases/:id/reports/new" element={<WizardPage />} />
        <Route path="databases/:id/builder" element={<BuilderPage />} />
        <Route path="reports/:id" element={<ReportPage />} />
        <Route path="reports/:id/edit" element={<EditReportRedirect />} />
        <Route path="reports/:id/builder" element={<BuilderPage />} />
        <Route path="reports/:id/wizard" element={<WizardPage />} />
        <Route path="team" element={<TeamPage />} />
        <Route path="invitations" element={<InvitationsPage />} />
        <Route path="account" element={<AccountPage />} />
        <Route path="*" element={<NotFoundPage />} />
      </Route>
    </Route>
  ),
  { basename: BASE_PATH || undefined }
);
