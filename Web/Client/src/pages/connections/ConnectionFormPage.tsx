// Create / edit a database connection (design: connection-new.html).
import { useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints } from '../../lib/api';
import type { Connection, ConnectionPayload, ConnectionTestResult } from '../../lib/types';
import { usePageTitle } from '../../state/session';
import { Topbar } from '../../layout/Shell';
import { Alert, Badge, Button, ErrorAlert, Field, Input, Loading, Segmented, Select, Toggle, useToast } from '../../components/ui';
import { IconArrowLeft, IconCheck, IconUpload } from '../../components/icons';
import { DB_TYPES, dbType } from '../../lib/util';
import type { DbTypeValue } from '../../lib/util';

interface FormState {
  type: DbTypeValue;
  name: string;
  description: string;
  server: string;
  port: string;
  databaseName: string;
  username: string;
  password: string;
  useSsh: boolean;
  sshServer: string;
  sshPort: string;
  sshUsername: string;
  sshAuth: 'password' | 'key';
  sshPassword: string;
  sshKeyId: number | null;
}

const EMPTY: FormState = {
  type: 'postgresql',
  name: '',
  description: '',
  server: '',
  port: '5432',
  databaseName: '',
  username: '',
  password: '',
  useSsh: false,
  sshServer: '',
  sshPort: '22',
  sshUsername: '',
  sshAuth: 'password',
  sshPassword: '',
  sshKeyId: null,
};

function fromConnection(c: Connection): FormState {
  return {
    type: (DB_TYPES.some((t) => t.value === c.type) ? c.type : 'postgresql') as DbTypeValue,
    name: c.name,
    description: c.description ?? '',
    server: c.server,
    port: String(c.port),
    databaseName: c.databaseName,
    username: c.username,
    password: '',
    useSsh: c.useSsh,
    sshServer: c.sshServer ?? '',
    sshPort: String(c.sshPort ?? 22),
    sshUsername: c.sshUsername ?? '',
    sshAuth: c.useSshKey ? 'key' : 'password',
    sshPassword: '',
    sshKeyId: c.sshKeyId,
  };
}

/** SSH tunnels are supported for PostgreSQL and MySQL connections only (server-side rule). */
const sshSupported = (type: string) => type !== 'sqlserver';

export function ConnectionFormPage() {
  const params = useParams();
  const editingId = params.id ? Number(params.id) : null;
  const isEdit = editingId != null;
  usePageTitle(isEdit ? 'Edit connection' : 'New database connection');

  const navigate = useNavigate();
  const toast = useToast();
  const qc = useQueryClient();

  const existing = useQuery({ queryKey: ['connection', editingId], queryFn: () => endpoints.getConnection(editingId!), enabled: isEdit });
  const keys = useQuery({ queryKey: ['ssh-keys'], queryFn: endpoints.sshKeys });

  const [form, setForm] = useState<FormState>(EMPTY);
  const [loaded, setLoaded] = useState(!isEdit);
  const [errors, setErrors] = useState<Partial<Record<keyof FormState, string>>>({});
  const [test, setTest] = useState<(ConnectionTestResult & { ms: number; at: string }) | null>(null);
  const portTouched = useRef(isEdit);

  useEffect(() => {
    if (existing.data && !loaded) {
      setForm(fromConnection(existing.data));
      setLoaded(true);
    }
  }, [existing.data, loaded]);

  const set = <K extends keyof FormState>(k: K, v: FormState[K]) => {
    setForm((f) => ({ ...f, [k]: v }));
    setErrors((e) => ({ ...e, [k]: undefined }));
    setTest(null);
  };

  function chooseType(type: DbTypeValue) {
    setForm((f) => ({
      ...f,
      type,
      // Follow the default port until the user picks their own.
      port: portTouched.current ? f.port : String(dbType(type).port),
      useSsh: sshSupported(type) ? f.useSsh : false,
    }));
    setTest(null);
  }

  function validate(forSave: boolean): boolean {
    const e: Partial<Record<keyof FormState, string>> = {};
    if (forSave && !form.name.trim()) e.name = 'Give the connection a name.';
    if (!form.server.trim()) e.server = 'Enter the server host.';
    const port = Number(form.port);
    if (!Number.isInteger(port) || port < 1 || port > 65535) e.port = 'Enter a port between 1 and 65535.';
    if (!form.databaseName.trim()) e.databaseName = 'Enter the database name.';
    if (!form.username.trim()) e.username = 'Enter the username.';
    if (!isEdit && !form.password) e.password = 'Enter the password.';
    if (form.useSsh) {
      if (!form.sshServer.trim()) e.sshServer = 'Enter the SSH server.';
      const sp = Number(form.sshPort);
      if (!Number.isInteger(sp) || sp < 1 || sp > 65535) e.sshPort = 'Enter a valid port.';
      if (!form.sshUsername.trim()) e.sshUsername = 'Enter the SSH username.';
      if (form.sshAuth === 'key' && form.sshKeyId == null) e.sshKeyId = 'Choose or upload a private key.';
      const hadPassword = isEdit && existing.data?.useSsh && !existing.data.useSshKey;
      if (form.sshAuth === 'password' && !form.sshPassword && !hadPassword) e.sshPassword = 'Enter the SSH password.';
    }
    setErrors(e);
    return Object.keys(e).length === 0;
  }

  function payload(): ConnectionPayload {
    const ssh = form.useSsh && sshSupported(form.type);
    return {
      name: form.name.trim(),
      type: form.type,
      server: form.server.trim(),
      port: Number(form.port),
      username: form.username.trim(),
      databaseName: form.databaseName.trim(),
      description: form.description.trim() || null,
      // On edit, a blank password keeps the stored one.
      password: form.password || (isEdit ? null : ''),
      useSsh: ssh,
      sshServer: ssh ? form.sshServer.trim() : null,
      sshPort: ssh ? Number(form.sshPort) : null,
      sshUsername: ssh ? form.sshUsername.trim() : null,
      sshPassword: ssh && form.sshAuth === 'password' ? form.sshPassword || null : null,
      sshKeyId: ssh && form.sshAuth === 'key' ? form.sshKeyId : null,
    };
  }

  const testMutation = useMutation({
    mutationFn: async () => {
      const started = performance.now();
      const { name: _n, ...body } = payload();
      const result = await endpoints.testConnection({ ...body, connectionId: editingId ?? undefined });
      return { ...result, ms: Math.round(performance.now() - started), at: `${body.server}:${body.port}` };
    },
    onSuccess: (r) => setTest(r),
    onError: (e) => setTest({ ok: false, error: e instanceof Error ? e.message : 'Test failed', ms: 0, at: '' }),
  });

  const save = useMutation({
    mutationFn: () => (isEdit ? endpoints.updateConnection(editingId!, payload()) : endpoints.createConnection(payload())),
    onSuccess: (c) => {
      qc.invalidateQueries({ queryKey: ['connections'] });
      qc.invalidateQueries({ queryKey: ['connection', c.id] });
      qc.invalidateQueries({ queryKey: ['connection-status', c.id] });
      qc.removeQueries({ queryKey: ['tables', c.id] });
      toast(isEdit ? `Saved changes to “${c.name}”` : `Connection saved as “${c.name}” — you're the administrator`);
      navigate(`/databases/${c.id}`);
    },
  });

  const upload = useMutation({
    mutationFn: (file: File) => endpoints.uploadSshKey(file),
    onSuccess: (k) => {
      qc.invalidateQueries({ queryKey: ['ssh-keys'] });
      set('sshKeyId', k.id);
      toast(`Uploaded key “${k.filename}”`);
    },
  });

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (validate(true)) save.mutate();
  }

  if (isEdit && existing.isPending) return <main className="page page-form"><Loading /></main>;
  if (isEdit && existing.isError) return <main className="page page-form"><ErrorAlert error={existing.error} /></main>;
  if (isEdit && existing.data && !existing.data.permissions.canModifyDatabase) {
    return (
      <main className="page page-form">
        <Alert tone="warning" title="You can't edit this connection">
          Only administrators of <strong>{existing.data.name}</strong> can change its settings.
        </Alert>
      </main>
    );
  }

  const t = dbType(form.type);
  const saveError = save.error instanceof ApiError ? save.error : null;

  return (
    <main className="page page-form">
      <Topbar>
        <Link to={isEdit ? `/databases/${editingId}` : '/'} className="topbar-back">
          <IconArrowLeft /> {isEdit ? existing.data?.name ?? 'Back' : 'My databases'}
        </Link>
        <span className="spacer" />
        <Badge tone="primary" dot>
          {isEdit ? 'Editing — changes not saved yet' : 'Draft — not saved yet'}
        </Badge>
      </Topbar>

      <div className="page-head" style={{ marginBottom: 16 }}>
        <div className="grow">
          <h1>{isEdit ? `Edit ${existing.data?.name ?? 'connection'}` : 'New database connection'}</h1>
          <p className="subtitle">
            {isEdit
              ? 'Update how QueryTree reaches this database. Leave password fields blank to keep the stored ones.'
              : 'Register a database the team can build reports on. Test the connection before saving.'}
          </p>
        </div>
      </div>

      {test?.ok && (
        <Alert tone="success" title="Connection successful" className="mb-18" action={test.ms ? <Badge tone="success">{test.ms} ms</Badge> : undefined}>
          Reached <span className="mono">{test.at}</span>
          {form.useSsh && ' over SSH tunnel'} · database <span className="mono">{form.databaseName}</span>. Credentials are encrypted when you save.
        </Alert>
      )}
      {test && !test.ok && (
        <Alert tone="danger" title="Couldn't connect" className="mb-18">
          <span className="mono">{test.error || 'The database rejected the connection.'}</span>
          <div style={{ marginTop: 4 }}>Check the host, port, credentials{form.useSsh ? ' and SSH settings' : ''}.</div>
        </Alert>
      )}
      {saveError && <div className="mb-18"><ErrorAlert error={saveError} title="The connection wasn't saved" /></div>}

      <form className="card card-pad" onSubmit={onSubmit} noValidate>
        <h2 className="form-section-title">1 · Database type</h2>
        <div className="db-types" role="radiogroup" aria-label="Database type" style={{ marginBottom: 24 }}>
          {DB_TYPES.map((dt) => (
            <button
              type="button"
              key={dt.value}
              role="radio"
              aria-checked={form.type === dt.value}
              className={`option-card db-type ${form.type === dt.value ? 'selected' : ''}`}
              onClick={() => chooseType(dt.value)}
            >
              <span className="radio" />
              <div>
                <div className={`db-icon ${dt.cls}`}>{dt.short}</div>
                <div className="t">{dt.label}</div>
                <div className="d">Default port {dt.port}</div>
              </div>
            </button>
          ))}
        </div>

        <h2 className="form-section-title">2 · Connection details</h2>
        <div className="select-row">
          <Field label="Connection name" required error={errors.name} hint="What people will see in the list. Change it anytime.">
            {(id) => <Input id={id} value={form.name} onChange={(e) => set('name', e.target.value)} invalid={!!errors.name} placeholder="e.g. Sales & Orders" />}
          </Field>
          <Field label="Description">
            {(id) => <Input id={id} value={form.description} onChange={(e) => set('description', e.target.value)} placeholder="Optional — e.g. what it's used for" />}
          </Field>
        </div>
        <div className="select-row">
          <Field label="Server host" required error={errors.server}>
            {(id) => <Input id={id} value={form.server} onChange={(e) => set('server', e.target.value)} invalid={!!errors.server} placeholder="db.example.internal" autoComplete="off" />}
          </Field>
          <Field label="Port" required error={errors.port}>
            {(id) => (
              <Input
                id={id}
                inputMode="numeric"
                value={form.port}
                onChange={(e) => {
                  portTouched.current = true;
                  set('port', e.target.value.replace(/[^\d]/g, ''));
                }}
                invalid={!!errors.port}
              />
            )}
          </Field>
        </div>
        <div className="select-row">
          <Field label="Database name" required error={errors.databaseName}>
            {(id) => <Input id={id} value={form.databaseName} onChange={(e) => set('databaseName', e.target.value)} invalid={!!errors.databaseName} autoComplete="off" />}
          </Field>
          <Field label="Username" required error={errors.username}>
            {(id) => <Input id={id} value={form.username} onChange={(e) => set('username', e.target.value)} invalid={!!errors.username} autoComplete="off" />}
          </Field>
        </div>
        <Field
          label="Password"
          required={!isEdit}
          error={errors.password}
          hint={isEdit ? 'Leave blank to keep the current password.' : 'Encrypted (AES-GCM) before it is stored. Never shown again.'}
          style={{ maxWidth: 320 }}
        >
          {(id) => (
            <Input
              id={id}
              type="password"
              autoComplete="new-password"
              value={form.password}
              onChange={(e) => set('password', e.target.value)}
              invalid={!!errors.password}
              placeholder={isEdit ? '••••••••  (unchanged)' : ''}
            />
          )}
        </Field>

        <h2 className="form-section-title">
          3 · SSH tunnel <Badge>Optional</Badge>
        </h2>
        {sshSupported(form.type) ? (
          <>
            <div className="row" style={{ marginBottom: 12 }}>
              <Toggle checked={form.useSsh} onChange={(v) => set('useSsh', v)} label="Use SSH tunnel" />
              <div>
                <strong style={{ fontSize: 13.5 }}>Route the connection through an SSH server</strong>
                <div className="faint" style={{ fontSize: 12.5 }}>Use this when the database is only reachable from a VPN or bastion host.</div>
              </div>
            </div>
            {form.useSsh && (
              <div className="ssh-panel">
                <div className="select-row">
                  <Field label="SSH server" required error={errors.sshServer}>
                    {(id) => <Input id={id} value={form.sshServer} onChange={(e) => set('sshServer', e.target.value)} invalid={!!errors.sshServer} />}
                  </Field>
                  <Field label="SSH port" required error={errors.sshPort}>
                    {(id) => <Input id={id} inputMode="numeric" value={form.sshPort} onChange={(e) => set('sshPort', e.target.value.replace(/[^\d]/g, ''))} invalid={!!errors.sshPort} />}
                  </Field>
                </div>
                <Field label="SSH username" required error={errors.sshUsername}>
                  {(id) => <Input id={id} value={form.sshUsername} onChange={(e) => set('sshUsername', e.target.value)} invalid={!!errors.sshUsername} autoComplete="off" />}
                </Field>
                <div className="select-row" style={{ marginBottom: 0 }}>
                  <div className="field">
                    <label>Authentication</label>
                    <Segmented
                      label="SSH authentication"
                      value={form.sshAuth}
                      onChange={(v) => set('sshAuth', v)}
                      options={[
                        { value: 'password', label: 'Password' },
                        { value: 'key', label: 'Private key' },
                      ]}
                    />
                  </div>
                  {form.sshAuth === 'password' ? (
                    <Field
                      label="SSH password"
                      error={errors.sshPassword}
                      hint={isEdit && existing.data?.useSsh && !existing.data.useSshKey ? 'Leave blank to keep the current password.' : undefined}
                    >
                      {(id) => <Input id={id} type="password" autoComplete="new-password" value={form.sshPassword} onChange={(e) => set('sshPassword', e.target.value)} invalid={!!errors.sshPassword} />}
                    </Field>
                  ) : (
                    <Field label="Private key file" error={errors.sshKeyId ?? (upload.error instanceof Error ? upload.error.message : undefined)} hint="Keys are stored encrypted and can be reused for other connections.">
                      {(id) => (
                        <div className="key-row">
                          <Select id={id} value={form.sshKeyId ?? ''} onChange={(e) => set('sshKeyId', e.target.value ? Number(e.target.value) : null)} invalid={!!errors.sshKeyId}>
                            <option value="">Choose a key…</option>
                            {(keys.data ?? []).map((k) => (
                              <option key={k.id} value={k.id}>
                                {k.filename}
                              </option>
                            ))}
                            {form.sshKeyId != null && !(keys.data ?? []).some((k) => k.id === form.sshKeyId) && (
                              <option value={form.sshKeyId}>Current key (uploaded by another admin)</option>
                            )}
                          </Select>
                          <label className="btn btn-secondary btn-sm" style={{ cursor: 'pointer' }}>
                            {upload.isPending ? <span className="spinner spinner-sm" /> : <IconUpload />}
                            Upload
                            <input
                              type="file"
                              className="sr-only"
                              onChange={(e) => {
                                const f = e.target.files?.[0];
                                if (f) upload.mutate(f);
                                e.target.value = '';
                              }}
                            />
                          </label>
                        </div>
                      )}
                    </Field>
                  )}
                </div>
              </div>
            )}
          </>
        ) : (
          <p className="faint" style={{ fontSize: 12.5, marginBottom: 16 }}>
            SSH tunnelling is available for PostgreSQL and MySQL connections.
          </p>
        )}

        <div className="form-foot">
          <Button
            onClick={() => validate(false) && testMutation.mutate()}
            loading={testMutation.isPending}
            icon={test?.ok ? <IconCheck /> : undefined}
          >
            Test connection
          </Button>
          <span className="faint" style={{ fontSize: 12 }}>
            Checks credentials and live connectivity{t ? ` to ${t.label}` : ''}.
          </span>
          <span className="spacer" />
          <Link className="btn btn-ghost" to={isEdit ? `/databases/${editingId}` : '/'}>
            Cancel
          </Link>
          <Button type="submit" variant="primary" loading={save.isPending}>
            {isEdit ? 'Save changes' : 'Save connection'}
          </Button>
        </div>
      </form>
    </main>
  );
}
