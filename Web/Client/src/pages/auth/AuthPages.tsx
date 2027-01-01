// Sign-in flows (design: login.html). All anonymous; they call /api/v1/auth/*.
import { appUrl } from '../../lib/basePath';
import { useEffect, useState } from 'react';
import type { FormEvent, ReactNode } from 'react';
import { Link, useNavigate, useSearchParams } from 'react-router-dom';
import { ApiError, endpoints } from '../../lib/api';
import { useApp, usePageTitle } from '../../state/session';
import { Alert, Button, Field, Input, Loading } from '../../components/ui';
import { IconBrand, IconCheck, IconShield } from '../../components/icons';
import { EMAIL_RE, PASSWORD_HINT } from '../../lib/util';

interface AuthLayoutProps {
  children: ReactNode;
  foot?: ReactNode;
  wide?: boolean;
  /** Show the operator's privacy/terms link, if one is configured. */
  privacyLink?: boolean;
}

function AuthLayout({ children, foot, wide, privacyLink }: AuthLayoutProps) {
  const { settings } = useApp();
  return (
    <div className="auth-wrap">
      <main className={`auth-inner ${wide ? 'wide' : ''}`}>
        <div className="auth-brand">
          {settings.systemLogo ? (
            <span className="brand-mark brand-mark-logo"><img src={appUrl(settings.systemLogo)} alt="" /></span>
          ) : (
            <span className="brand-mark">
              <IconBrand />
            </span>
          )}
          <span className="name">{settings.systemName}</span>
        </div>
        <div className="card auth-card">{children}</div>
        {foot && <p className="auth-foot">{foot}</p>}
        {privacyLink && settings.privacyLinkUrl && (
          <p className="auth-foot">
            {/* A new tab, so a half-filled form isn't lost. */}
            <a href={appUrl(settings.privacyLinkUrl)} target="_blank" rel="noopener noreferrer">{settings.privacyLinkText}</a>
          </p>
        )}
      </main>
    </div>
  );
}

/** Only follow same-origin, path-only return URLs (no open redirects). */
function safeReturnUrl(raw: string | null): string {
  if (!raw || !raw.startsWith('/') || raw.startsWith('//') || raw.startsWith('/\\')) return '/';
  return raw;
}

// ------------------------------------------------------------------ login

export function LoginPage() {
  usePageTitle('Log in');
  const { sessionChanged } = useApp();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const [email, setEmail] = useState(params.get('email') ?? '');
  const [password, setPassword] = useState('');
  const [remember, setRemember] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    setError(null);
    if (!email.trim() || !password) {
      setError('Enter your email address and password.');
      return;
    }
    setBusy(true);
    try {
      await endpoints.login(email.trim(), password, remember);
      await sessionChanged();
      navigate(safeReturnUrl(params.get('returnUrl')), { replace: true });
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not sign in.');
      setBusy(false);
    }
  }

  return (
    <AuthLayout
      privacyLink
      foot={
        <>
          New to QueryTree? <Link to="/register">Create an account</Link> — or ask a teammate to invite you.
        </>
      }
    >
      <h1>Log in</h1>
      <p className="lead">Sign in to your organisation's reporting workspace.</p>
      {params.get('reset') === '1' && (
        <Alert tone="success" title="Password updated" className="mb-16">
          Sign in with your new password.
        </Alert>
      )}
      {error && <Alert tone="danger" title={error} className="mb-16" />}
      <form onSubmit={submit} noValidate>
        <Field label="Work email">
          {(id) => <Input id={id} type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} autoFocus />}
        </Field>
        <Field label="Password">
          {(id) => <Input id={id} type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} />}
        </Field>
        <div className="row" style={{ justifyContent: 'space-between', marginBottom: 18 }}>
          <label className="check-row">
            <input type="checkbox" checked={remember} onChange={(e) => setRemember(e.target.checked)} /> Remember me
          </label>
          <Link className="forgot-link" to={`/forgot-password${email ? `?email=${encodeURIComponent(email)}` : ''}`}>
            Forgot password?
          </Link>
        </div>
        <Button type="submit" variant="primary" size="lg" className="btn-block" loading={busy}>
          Log in
        </Button>
      </form>
      <div className="feature">
        <IconShield />
        Reports stay in your organisation — no SQL knowledge required.
      </div>
    </AuthLayout>
  );
}

// ------------------------------------------------------------------ register

export function RegisterPage() {
  usePageTitle('Create an account');
  const { sessionChanged } = useApp();
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const invitedEmail = params.get('email') ?? '';
  const [form, setForm] = useState({ firstName: '', lastName: '', organisationName: '', email: invitedEmail, password: '', confirm: '' });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ApiError | null>(null);
  const [local, setLocal] = useState<Record<string, string>>({});

  const set = (k: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) => setForm((f) => ({ ...f, [k]: e.target.value }));
  const fieldError = (k: string) => local[k] ?? error?.field(k);

  async function submit(e: FormEvent) {
    e.preventDefault();
    const errs: Record<string, string> = {};
    if (!form.firstName.trim()) errs.firstName = 'First name is required.';
    if (!form.lastName.trim()) errs.lastName = 'Last name is required.';
    if (!form.organisationName.trim()) errs.organisationName = 'Organisation name is required.';
    if (!EMAIL_RE.test(form.email.trim())) errs.email = 'Enter a valid email address.';
    if (form.password.length < 8) errs.password = 'At least 8 characters.';
    else if (form.password !== form.confirm) errs.confirm = "Passwords don't match.";
    setLocal(errs);
    setError(null);
    if (Object.keys(errs).length) return;

    setBusy(true);
    try {
      await endpoints.register({
        firstName: form.firstName.trim(),
        lastName: form.lastName.trim(),
        organisationName: form.organisationName.trim(),
        email: form.email.trim(),
        password: form.password,
      });
      await sessionChanged();
      navigate('/', { replace: true });
    } catch (err) {
      setError(err instanceof ApiError ? err : new ApiError('internal', 0, 'Could not create your account.'));
      setBusy(false);
    }
  }

  return (
    <AuthLayout wide privacyLink foot={<>Already have an account? <Link to="/login">Log in</Link></>}>
      <h1>Create an account</h1>
      <p className="lead">
        {invitedEmail
          ? "You've been invited to QueryTree. Create your account to accept — your invitations will be waiting."
          : 'Set up a reporting workspace for your organisation.'}
      </p>
      {error && !error.details && <Alert tone="danger" title={error.message} className="mb-16" />}
      {error?.details?.general && <Alert tone="danger" title={error.details.general[0]} className="mb-16" />}
      <form onSubmit={submit} noValidate>
        <div className="select-row">
          <Field label="First name" required error={fieldError('firstName')}>
            {(id) => <Input id={id} autoComplete="given-name" value={form.firstName} onChange={set('firstName')} invalid={!!fieldError('firstName')} autoFocus />}
          </Field>
          <Field label="Last name" required error={fieldError('lastName')}>
            {(id) => <Input id={id} autoComplete="family-name" value={form.lastName} onChange={set('lastName')} invalid={!!fieldError('lastName')} />}
          </Field>
        </div>
        <Field label="Organisation" required error={fieldError('organisationName')} hint="Your team's workspace name — you can change it later.">
          {(id) => <Input id={id} autoComplete="organization" value={form.organisationName} onChange={set('organisationName')} invalid={!!fieldError('organisationName')} />}
        </Field>
        <Field label="Work email" required error={fieldError('email')}>
          {(id) => <Input id={id} type="email" autoComplete="email" value={form.email} onChange={set('email')} invalid={!!fieldError('email')} />}
        </Field>
        <div className="select-row">
          <Field label="Password" required error={fieldError('password')} hint={PASSWORD_HINT}>
            {(id) => <Input id={id} type="password" autoComplete="new-password" value={form.password} onChange={set('password')} invalid={!!fieldError('password')} />}
          </Field>
          <Field label="Confirm password" required error={fieldError('confirm')}>
            {(id) => <Input id={id} type="password" autoComplete="new-password" value={form.confirm} onChange={set('confirm')} invalid={!!fieldError('confirm')} />}
          </Field>
        </div>
        <Button type="submit" variant="primary" size="lg" className="btn-block" loading={busy}>
          Create account
        </Button>
      </form>
    </AuthLayout>
  );
}

// ------------------------------------------------------------------ forgot password

export function ForgotPasswordPage() {
  usePageTitle('Forgot password');
  const [params] = useSearchParams();
  const [email, setEmail] = useState(params.get('email') ?? '');
  const [busy, setBusy] = useState(false);
  const [sent, setSent] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!EMAIL_RE.test(email.trim())) {
      setError('Enter a valid email address.');
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await endpoints.forgotPassword(email.trim());
      setSent(true);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : 'Could not send the reset email.');
    } finally {
      setBusy(false);
    }
  }

  return (
    <AuthLayout foot={<Link to="/login">← Back to log in</Link>}>
      {sent ? (
        <>
          <div className="auth-success-icon">
            <IconCheck />
          </div>
          <h1>Check your email</h1>
          <p className="lead" style={{ marginBottom: 0 }}>
            If an account exists for <strong>{email.trim()}</strong>, we've sent a single-use link to reset its password.
          </p>
        </>
      ) : (
        <>
          <h1>Forgot password?</h1>
          <p className="lead">Enter your email and we'll send you a link to set a new password.</p>
          <form onSubmit={submit} noValidate>
            <Field label="Work email" error={error ?? undefined}>
              {(id) => <Input id={id} type="email" autoComplete="email" value={email} onChange={(e) => setEmail(e.target.value)} invalid={!!error} autoFocus />}
            </Field>
            <Button type="submit" variant="primary" size="lg" className="btn-block" loading={busy}>
              Send reset link
            </Button>
          </form>
        </>
      )}
    </AuthLayout>
  );
}

// ------------------------------------------------------------------ reset password

export function ResetPasswordPage() {
  usePageTitle('Reset password');
  const navigate = useNavigate();
  const [params] = useSearchParams();
  const code = params.get('code') ?? '';
  const [email, setEmail] = useState(params.get('email') ?? '');
  const [password, setPassword] = useState('');
  const [confirm, setConfirm] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<ApiError | null>(null);
  const [local, setLocal] = useState<Record<string, string>>({});

  if (!code) {
    return (
      <AuthLayout foot={<Link to="/login">← Back to log in</Link>}>
        <h1>Reset link incomplete</h1>
        <p className="lead">This password reset link is missing its code. Request a new one and use the link from the email.</p>
        <Link className="btn btn-primary btn-block" to="/forgot-password">
          Request a new link
        </Link>
      </AuthLayout>
    );
  }

  async function submit(e: FormEvent) {
    e.preventDefault();
    const errs: Record<string, string> = {};
    if (!EMAIL_RE.test(email.trim())) errs.email = 'Enter a valid email address.';
    if (password.length < 8) errs.password = 'At least 8 characters.';
    else if (password !== confirm) errs.confirm = "Passwords don't match.";
    setLocal(errs);
    setError(null);
    if (Object.keys(errs).length) return;
    setBusy(true);
    try {
      await endpoints.resetPassword({ email: email.trim(), code, password });
      navigate(`/login?reset=1&email=${encodeURIComponent(email.trim())}`, { replace: true });
    } catch (err) {
      setError(err instanceof ApiError ? err : new ApiError('internal', 0, 'Could not reset the password.'));
      setBusy(false);
    }
  }

  return (
    <AuthLayout foot={<Link to="/login">← Back to log in</Link>}>
      <h1>Set a new password</h1>
      <p className="lead">Choose a new password for your account.</p>
      {error && (
        <Alert tone="danger" title={error.message} className="mb-16">
          {error.message.includes('expired') && (
            <>
              <Link to="/forgot-password">Request a new link</Link>.
            </>
          )}
        </Alert>
      )}
      <form onSubmit={submit} noValidate>
        <Field label="Work email" error={local.email}>
          {(id) => <Input id={id} type="email" autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} invalid={!!local.email} />}
        </Field>
        <Field label="New password" hint={PASSWORD_HINT} error={local.password ?? error?.field('password')}>
          {(id) => <Input id={id} type="password" autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} invalid={!!(local.password ?? error?.field('password'))} autoFocus />}
        </Field>
        <Field label="Confirm new password" error={local.confirm}>
          {(id) => <Input id={id} type="password" autoComplete="new-password" value={confirm} onChange={(e) => setConfirm(e.target.value)} invalid={!!local.confirm} />}
        </Field>
        <Button type="submit" variant="primary" size="lg" className="btn-block" loading={busy}>
          Update password
        </Button>
      </form>
    </AuthLayout>
  );
}

// ------------------------------------------------------------------ confirm email

export function ConfirmEmailPage() {
  usePageTitle('Confirm email');
  const { auth } = useApp();
  const [params] = useSearchParams();
  const [state, setState] = useState<'working' | 'done' | 'failed'>('working');
  const [message, setMessage] = useState('');

  useEffect(() => {
    const userId = params.get('userId');
    const code = params.get('code');
    if (!userId || !code) {
      setState('failed');
      setMessage('This confirmation link is incomplete.');
      return;
    }
    endpoints
      .confirmEmail(userId, code)
      .then(() => setState('done'))
      .catch((e) => {
        setState('failed');
        setMessage(e instanceof ApiError ? e.message : 'Could not confirm your email.');
      });
  }, [params]);

  const next = auth.status === 'signedIn' ? { to: '/', label: 'Go to my databases' } : { to: '/login', label: 'Log in' };

  return (
    <AuthLayout>
      {state === 'working' && <Loading label="Confirming your email…" />}
      {state === 'done' && (
        <>
          <div className="auth-success-icon">
            <IconCheck />
          </div>
          <h1>Email confirmed</h1>
          <p className="lead">Thanks — your email address is confirmed.</p>
          <Link className="btn btn-primary btn-block" to={next.to}>
            {next.label}
          </Link>
        </>
      )}
      {state === 'failed' && (
        <>
          <h1>Couldn't confirm your email</h1>
          <p className="lead">{message}</p>
          <Link className="btn btn-secondary btn-block" to={next.to}>
            {next.label}
          </Link>
        </>
      )}
    </AuthLayout>
  );
}
