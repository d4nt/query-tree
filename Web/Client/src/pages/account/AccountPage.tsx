// Profile & security (design: account.html).
import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { Link, useNavigate } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints, errorMessage } from '../../lib/api';
import { qk } from '../../lib/queries';
import { useApp, usePageTitle, useSession } from '../../state/session';
import { Alert, Avatar, Badge, Button, ConfirmDialog, ErrorAlert, Field, Input, KV, Loading, RoleTag, useToast } from '../../components/ui';
import { IconKey, IconLogout } from '../../components/icons';
import { formatDate, fullName, PASSWORD_HINT } from '../../lib/util';

export function AccountPage() {
  usePageTitle('Profile & security');
  const { organisation } = useSession();
  const qc = useQueryClient();
  const toast = useToast();
  const account = useQuery({ queryKey: qk.account, queryFn: endpoints.account });

  const [first, setFirst] = useState('');
  const [last, setLast] = useState('');
  useEffect(() => {
    if (account.data) {
      setFirst(account.data.firstName);
      setLast(account.data.lastName);
    }
  }, [account.data]);

  const saveName = useMutation({
    mutationFn: () => endpoints.updateAccount({ firstName: first.trim(), lastName: last.trim() }),
    onSuccess: (a) => {
      qc.setQueryData(qk.account, a);
      qc.invalidateQueries({ queryKey: qk.session });
      toast('Profile updated');
    },
  });

  const confirm = useMutation({
    mutationFn: endpoints.sendConfirmationEmail,
    onSuccess: () => toast(`Confirmation email sent to ${account.data?.email}`),
    onError: (e) => toast(errorMessage(e, 'Could not send the email'), 'danger'),
  });

  if (account.isPending) return <main className="page page-narrow"><Loading /></main>;
  if (account.isError) return <main className="page page-narrow"><ErrorAlert error={account.error} /></main>;
  const a = account.data;
  const nameChanged = first.trim() !== a.firstName || last.trim() !== a.lastName;
  const nameError = saveName.error instanceof ApiError ? saveName.error : null;

  return (
    <main className="page page-narrow">
      <div className="page-head">
        <div className="grow">
          <h1>Profile &amp; security</h1>
          <p className="subtitle">
            Your account in <strong>{a.organisation.name || organisation.name || 'your organisation'}</strong> and your sign-in credentials.
          </p>
        </div>
      </div>

      <div className="grid grid-2" style={{ alignItems: 'start' }}>
        <div className="card card-pad">
          <div className="row" style={{ gap: 14, marginBottom: 16 }}>
            <Avatar name={fullName(a.firstName, a.lastName)} email={a.email} size={52} />
            <div style={{ minWidth: 0 }}>
              <h2>{fullName(a.firstName, a.lastName) || a.email}</h2>
              <div className="muted" style={{ fontSize: 13, wordBreak: 'break-all' }}>{a.email}</div>
              <div className="row wrap" style={{ gap: 6, marginTop: 6 }}>
                {a.emailConfirmed ? (
                  <Badge tone="success" dot>
                    Email confirmed
                  </Badge>
                ) : (
                  <>
                    <Badge tone="warning" dot>
                      Email not confirmed
                    </Badge>
                    <Button variant="ghost" size="sm" onClick={() => confirm.mutate()} loading={confirm.isPending}>
                      Send confirmation email
                    </Button>
                  </>
                )}
                <Badge tone="primary">Org admin</Badge>
              </div>
            </div>
          </div>
          <KV
            items={[
              ['Organisation', a.organisation.name || '—'],
              ['Member since', formatDate(a.createdOn)],
            ]}
          />
          <div className="divider" />
          <form
            onSubmit={(e) => {
              e.preventDefault();
              saveName.mutate();
            }}
          >
            <div className="select-row">
              <Field label="First name" error={nameError?.field('firstName')}>
                {(id) => <Input id={id} autoComplete="given-name" value={first} onChange={(e) => setFirst(e.target.value)} />}
              </Field>
              <Field label="Last name" error={nameError?.field('lastName')}>
                {(id) => <Input id={id} autoComplete="family-name" value={last} onChange={(e) => setLast(e.target.value)} />}
              </Field>
            </div>
            <Button type="submit" size="sm" disabled={!nameChanged} loading={saveName.isPending}>
              Save name
            </Button>
          </form>
        </div>

        <ChangePasswordCard />
      </div>

      {a.otherDatabases.length > 0 && (
        <div className="card" style={{ marginTop: 16 }}>
          <div className="card-head">
            <h2 className="card-title">Databases shared with you</h2>
            <span className="faint" style={{ fontSize: 12 }}>from other organisations</span>
          </div>
          <div className="card-body">
            {a.otherDatabases.map((d) => (
              <div className="db-perm-row" key={d.databaseId}>
                <Link to={`/databases/${d.databaseId}`}>{d.databaseName}</Link>
                <RoleTag role={d.accessType} />
              </div>
            ))}
          </div>
        </div>
      )}

      <div className="card" style={{ marginTop: 16 }}>
        <div className="card-body" style={{ display: 'flex', gap: 14, alignItems: 'flex-start' }}>
          <div className="empty-icon" style={{ width: 40, height: 40, margin: 0, borderRadius: 10, display: 'grid', placeItems: 'center', flexShrink: 0 }}>
            <IconKey />
          </div>
          <div className="grow">
            <h3>Forgot your password?</h3>
            <p className="muted" style={{ fontSize: 13, margin: '4px 0 10px' }}>
              We can email you a single-use link to set a new one. You'll stay signed in here until you sign out.
            </p>
            <Link className="btn btn-secondary btn-sm" to={`/forgot-password?email=${encodeURIComponent(a.email)}`}>
              Send me a reset link
            </Link>
          </div>
        </div>
      </div>

      <SignOutEverywhereCard />
    </main>
  );
}

function SignOutEverywhereCard() {
  const { sessionChanged } = useApp();
  const navigate = useNavigate();
  const [confirming, setConfirming] = useState(false);

  const signOut = useMutation({
    mutationFn: endpoints.signOutEverywhere,
    onSuccess: async () => {
      await sessionChanged();
      navigate('/login', { replace: true });
    },
  });

  return (
    <div className="card" style={{ marginTop: 16 }}>
      <div className="card-body" style={{ display: 'flex', gap: 14, alignItems: 'flex-start' }}>
        <div className="empty-icon" style={{ width: 40, height: 40, margin: 0, borderRadius: 10, display: 'grid', placeItems: 'center', flexShrink: 0 }}>
          <IconLogout />
        </div>
        <div className="grow">
          <h3>Sign out everywhere</h3>
          <p className="muted" style={{ fontSize: 13, margin: '4px 0 10px' }}>
            Lost a device, or left yourself signed in somewhere? End every session on your account, including this one.
          </p>
          <Button size="sm" onClick={() => setConfirming(true)}>
            Sign out everywhere
          </Button>
        </div>
      </div>
      {confirming && (
        <ConfirmDialog
          title="Sign out everywhere?"
          message="You'll be signed out here now, and on your other devices within 5 minutes. Any unused password-reset or email-confirmation links stop working. Your password stays the same."
          confirmLabel="Sign out everywhere"
          loading={signOut.isPending}
          error={signOut.error}
          onConfirm={() => signOut.mutate()}
          onClose={() => {
            setConfirming(false);
            signOut.reset();
          }}
        />
      )}
    </div>
  );
}

function ChangePasswordCard() {
  const toast = useToast();
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [local, setLocal] = useState<Record<string, string>>({});
  const [done, setDone] = useState(false);

  const change = useMutation({
    mutationFn: () => endpoints.changePassword(current, next),
    onSuccess: () => {
      setCurrent('');
      setNext('');
      setConfirm('');
      setDone(true);
      toast('Password updated');
    },
  });
  const err = change.error instanceof ApiError ? change.error : null;

  function submit(e: FormEvent) {
    e.preventDefault();
    setDone(false);
    const errs: Record<string, string> = {};
    if (!current) errs.current = 'Enter your current password.';
    if (next.length < 8) errs.next = 'At least 8 characters.';
    else if (next !== confirm) errs.confirm = "Passwords don't match.";
    setLocal(errs);
    if (Object.keys(errs).length === 0) change.mutate();
  }

  return (
    <form className="card card-pad" onSubmit={submit} noValidate>
      <h3 style={{ marginBottom: 4 }}>Change password</h3>
      <p className="faint" style={{ fontSize: 12.5, marginBottom: 16 }}>Your session stays signed in on this device.</p>
      {done && <Alert tone="success" title="Password updated" className="mb-16" />}
      {err && !err.details && <Alert tone="danger" title={err.message} className="mb-16" />}
      <Field label="Current password" error={local.current ?? err?.field('currentPassword')}>
        {(id) => <Input id={id} type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} invalid={!!(local.current ?? err?.field('currentPassword'))} />}
      </Field>
      <Field label="New password" hint={PASSWORD_HINT} error={local.next ?? err?.field('newPassword')}>
        {(id) => <Input id={id} type="password" autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} invalid={!!(local.next ?? err?.field('newPassword'))} />}
      </Field>
      <Field label="Confirm new password" error={local.confirm}>
        {(id) => <Input id={id} type="password" autoComplete="new-password" value={confirm} onChange={(e) => setConfirm(e.target.value)} invalid={!!local.confirm} />}
      </Field>
      <Button type="submit" variant="primary" className="btn-block" loading={change.isPending}>
        Update password
      </Button>
    </form>
  );
}
