// Create / edit a database connection (design: connection-new.html).
import { useEffect, useRef, useState } from 'react';
import type { FormEvent } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, endpoints, errorMessage } from '../../lib/api';
import { connectionChanged, qk, useConnection } from '../../lib/queries';
import type { ConnectionTestResult, DbType } from '../../lib/types';
import { usePageTitle } from '../../state/session';
import { Topbar } from '../../layout/Shell';
import { Alert, Badge, Button, ErrorAlert, Field, Input, Loading, Segmented, Select, Toggle, useToast } from '../../components/ui';
import { IconArrowLeft, IconCheck, IconUpload } from '../../components/icons';
import { DB_TYPES, dbType } from '../../lib/util';
import {
  EMPTY_CONNECTION_FORM,
  chooseType as withType,
  confirmHostKey,
  connectionPayload,
  connectionTarget,
  formFromConnection,
  hostKeyPrompt,
  isEncryptedPrivateKey,
  isSnowflake,
  privateKeyFileProblem,
  setField,
  sshSupported,
  validateConnectionForm,
} from '../../lib/connectionForm';
import type { ConnectionFormErrors, ConnectionFormState, EditingConnection, HostKeyPrompt } from '../../lib/connectionForm';

type FormState = ConnectionFormState;

export function ConnectionFormPage() {
  const params = useParams();
  const editingId = params.id ? Number(params.id) : null;
  const isEdit = editingId != null;
  usePageTitle(isEdit ? 'Edit connection' : 'New database connection');

  const navigate = useNavigate();
  const toast = useToast();
  const qc = useQueryClient();

  const existing = useConnection(isEdit ? editingId! : undefined);
  const keys = useQuery({ queryKey: qk.sshKeys, queryFn: endpoints.sshKeys });

  const [form, setForm] = useState<FormState>(EMPTY_CONNECTION_FORM);
  const [loaded, setLoaded] = useState(!isEdit);
  const [errors, setErrors] = useState<ConnectionFormErrors>({});
  const [test, setTest] = useState<(ConnectionTestResult & { ms: number; at: string }) | null>(null);
  const portTouched = useRef(isEdit);

  useEffect(() => {
    if (existing.data && !loaded) {
      setForm(formFromConnection(existing.data));
      // A Snowflake connection has no port of its own: the next type's default applies.
      portTouched.current = !isSnowflake(existing.data.type);
      setLoaded(true);
    }
  }, [existing.data, loaded]);

  // A server-side field error is about the values sent: editing the form clears it.
  const resetMutations = useRef<() => void>(() => {});
  useEffect(() => resetMutations.current(), [form]);

  const editing: EditingConnection | null = existing.data
    ? { type: existing.data.type, authMethod: existing.data.authMethod, useSsh: existing.data.useSsh, useSshKey: existing.data.useSshKey }
    : null;
  const hasStoredKey = editing != null && isSnowflake(editing.type) && editing.authMethod === 'keypair';

  const set = <K extends keyof FormState>(k: K, v: FormState[K]) => {
    setForm((f) => setField(f, k, v));
    setErrors((e) => ({ ...e, [k]: undefined }));
    setTest(null);
  };

  function chooseType(type: DbType) {
    // The port follows the type's default until the user picks their own.
    setForm((f) => withType(f, type, portTouched.current));
    setTest(null);
  }

  function validate(forSave: boolean): boolean {
    const e = validateConnectionForm(form, forSave, editing);
    setErrors(e);
    return Object.keys(e).length === 0;
  }

  const payload = () => connectionPayload(form, isEdit);

  /** Reads the chosen private key file into the form (its text is sent when testing or saving). */
  async function choosePrivateKey(file: File) {
    const text = file.size > 64 * 1024 ? 'x'.repeat(64 * 1024) : await file.text();
    const problem = privateKeyFileProblem(text);
    if (problem) {
      setForm((f) => ({ ...f, privateKey: '', privateKeyFilename: '' }));
      setErrors((e) => ({ ...e, privateKey: problem }));
    } else {
      setForm((f) => ({ ...f, privateKey: text, privateKeyFilename: file.name, privateKeyPassphrase: '' }));
      setErrors((e) => ({ ...e, privateKey: undefined, privateKeyPassphrase: undefined }));
    }
    setTest(null);
  }

  const testMutation = useMutation({
    mutationFn: async () => {
      const started = performance.now();
      const { name: _n, ...body } = payload();
      const result = await endpoints.testConnection({ ...body, connectionId: editingId ?? undefined });
      return { ...result, ms: Math.round(performance.now() - started), at: connectionTarget(form) };
    },
    onSuccess: (r) => setTest(r),
    onError: (e) => setTest({ ok: false, error: errorMessage(e, 'Test failed'), ms: 0, at: '' }),
  });

  const save = useMutation({
    mutationFn: () => (isEdit ? endpoints.updateConnection(editingId!, payload()) : endpoints.createConnection(payload())),
    onSuccess: (c) => {
      connectionChanged(qc, c.id);
      toast(isEdit ? `Saved changes to “${c.name}”` : `Connection saved as “${c.name}” — you're the administrator`);
      navigate(`/databases/${c.id}`);
    },
  });

  const upload = useMutation({
    mutationFn: (file: File) => endpoints.uploadSshKey(file),
    onSuccess: (k) => {
      qc.invalidateQueries({ queryKey: qk.sshKeys });
      set('sshKeyId', k.id);
      toast(`Uploaded key “${k.filename}”`);
    },
  });

  resetMutations.current = () => {
    if (save.isError) save.reset();
    if (testMutation.isError) testMutation.reset();
  };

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
  const snowflake = isSnowflake(form.type);
  // The server's field errors (error.details) show next to their fields as well.
  const serverError = saveError ?? (testMutation.error instanceof ApiError ? testMutation.error : null);
  const fieldError = (k: keyof FormState) => errors[k] ?? serverError?.field(k);
  const keyEncrypted = isEncryptedPrivateKey(form.privateKey);
  const hostKey = hostKeyPrompt(form, test);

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
          {form.useSsh && !snowflake && ' over SSH tunnel'} · database <span className="mono">{form.databaseName}</span>
          {snowflake && form.warehouse.trim() && (
            <>
              {' '}· warehouse <span className="mono">{form.warehouse.trim()}</span>
            </>
          )}
          . Credentials are encrypted when you save.
        </Alert>
      )}
      {test && !test.ok && (
        <Alert tone="danger" title="Couldn't connect" className="mb-18">
          <span className="mono">{test.error || 'The database rejected the connection.'}</span>
          <div style={{ marginTop: 4 }}>
            {snowflake
              ? `Check the account identifier, user, ${form.authMethod === 'keypair' ? 'private key (and its public key on the Snowflake user)' : 'password'}, warehouse and role.`
              : `Check the host, port, credentials${form.useSsh ? ' and SSH settings' : ''}.`}
          </div>
        </Alert>
      )}
      {hostKey && (
        <HostKeyPanel
          prompt={hostKey}
          trusted={form.sshHostKeyFingerprint || existing.data?.sshHostKeyFingerprint || null}
          onConfirm={() => setForm((f) => confirmHostKey(f, hostKey.fingerprint))}
          onUndo={() => setForm((f) => confirmHostKey(f, ''))}
        />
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
                <div className="d">{isSnowflake(dt.value) ? 'Account identifier' : `Default port ${dt.port}`}</div>
              </div>
            </button>
          ))}
        </div>

        <h2 className="form-section-title">2 · Connection details</h2>
        <div className="select-row">
          <Field label="Connection name" required error={fieldError('name')} hint="What people will see in the list. Change it anytime.">
            {(id) => <Input id={id} value={form.name} onChange={(e) => set('name', e.target.value)} invalid={!!fieldError('name')} placeholder="e.g. Sales & Orders" />}
          </Field>
          <Field label="Description">
            {(id) => <Input id={id} value={form.description} onChange={(e) => set('description', e.target.value)} placeholder="Optional — e.g. what it's used for" />}
          </Field>
        </div>
        {snowflake ? (
          <>
            <div className="select-row">
              <Field
                label="Account identifier"
                required
                error={fieldError('account')}
                hint={<>As in <span className="mono">https://&lt;account&gt;.snowflakecomputing.com</span>, e.g. <span className="mono">myorg-myaccount</span>.</>}
              >
                {(id) => <Input id={id} value={form.account} onChange={(e) => set('account', e.target.value)} invalid={!!fieldError('account')} placeholder="myorg-myaccount" autoComplete="off" spellCheck={false} />}
              </Field>
              <Field label="Warehouse" required error={fieldError('warehouse')} hint="The virtual warehouse reports run on.">
                {(id) => <Input id={id} value={form.warehouse} onChange={(e) => set('warehouse', e.target.value)} invalid={!!fieldError('warehouse')} placeholder="REPORTING_WH" autoComplete="off" spellCheck={false} />}
              </Field>
            </div>
            <div className="select-row">
              <Field label="Database" required error={fieldError('databaseName')}>
                {(id) => <Input id={id} value={form.databaseName} onChange={(e) => set('databaseName', e.target.value)} invalid={!!fieldError('databaseName')} placeholder="SALES" autoComplete="off" spellCheck={false} />}
              </Field>
              <Field label="Schema" required error={fieldError('schema')} hint="Its tables are listed without a schema prefix.">
                {(id) => <Input id={id} value={form.schema} onChange={(e) => set('schema', e.target.value)} invalid={!!fieldError('schema')} placeholder="PUBLIC" autoComplete="off" spellCheck={false} />}
              </Field>
            </div>
            <div className="select-row">
              <Field label="Username" required error={fieldError('username')}>
                {(id) => <Input id={id} value={form.username} onChange={(e) => set('username', e.target.value)} invalid={!!fieldError('username')} autoComplete="off" spellCheck={false} />}
              </Field>
              <Field label="Role" error={fieldError('role')} hint="Optional — blank uses the user's default role.">
                {(id) => <Input id={id} value={form.role} onChange={(e) => set('role', e.target.value)} invalid={!!fieldError('role')} placeholder="REPORTER" autoComplete="off" spellCheck={false} />}
              </Field>
            </div>
            <div className="select-row">
              <div className="field">
                <label>Authentication</label>
                <div>
                  <Segmented
                    label="Snowflake authentication"
                    value={form.authMethod}
                    onChange={(v) => set('authMethod', v)}
                    options={[
                      { value: 'password', label: 'Password' },
                      { value: 'keypair', label: 'Key pair' },
                    ]}
                  />
                </div>
                {fieldError('authMethod') ? (
                  <span className="error" role="alert">{fieldError('authMethod')}</span>
                ) : (
                  <span className="hint">Key pair is what Snowflake recommends for service users.</span>
                )}
              </div>
            </div>
            {form.authMethod === 'keypair' ? (
              <div className="select-row">
                <Field
                  label="Private key file"
                  required={!hasStoredKey}
                  error={fieldError('privateKey')}
                  hint={
                    form.privateKeyFilename
                      ? `${form.privateKeyFilename} · sent when you test or save, then stored encrypted.`
                      : hasStoredKey
                        ? 'A key is stored. Choose a file only to replace it.'
                        : <>The RSA private key (<span className="mono">.p8</span>) whose public key is set on the Snowflake user.</>
                  }
                >
                  {(id) => (
                    <div className="key-row">
                      <Input
                        id={`${id}-name`}
                        readOnly
                        value={form.privateKeyFilename || (hasStoredKey ? 'Stored key (unchanged)' : '')}
                        placeholder="No file chosen"
                        invalid={!!fieldError('privateKey')}
                        aria-label="Chosen file"
                      />
                      <label className="btn btn-secondary btn-sm" style={{ cursor: 'pointer' }}>
                        <IconUpload />
                        Choose file
                        <input
                          id={id}
                          type="file"
                          className="sr-only"
                          accept=".p8,.pem,.key,application/x-pem-file"
                          onChange={(e) => {
                            const f = e.target.files?.[0];
                            if (f) void choosePrivateKey(f);
                            e.target.value = '';
                          }}
                        />
                      </label>
                    </div>
                  )}
                </Field>
                <Field
                  label="Key passphrase"
                  required={keyEncrypted}
                  error={fieldError('privateKeyPassphrase')}
                  hint={
                    form.privateKey
                      ? keyEncrypted
                        ? 'The key is encrypted: enter its passphrase.'
                        : 'The key is not encrypted: no passphrase needed.'
                      : hasStoredKey
                        ? 'Kept with the stored key. Choose the key again to change it.'
                        : 'Only for an encrypted key.'
                  }
                >
                  {(id) => (
                    <Input
                      id={id}
                      type="password"
                      autoComplete="new-password"
                      value={form.privateKeyPassphrase}
                      onChange={(e) => set('privateKeyPassphrase', e.target.value)}
                      invalid={!!fieldError('privateKeyPassphrase')}
                      disabled={!form.privateKey || !keyEncrypted}
                    />
                  )}
                </Field>
              </div>
            ) : (
              <PasswordField
                value={form.password}
                onChange={(v) => set('password', v)}
                error={fieldError('password')}
                keeps={isEdit && editing?.authMethod !== 'keypair'}
              />
            )}
          </>
        ) : (
          <>
            <div className="select-row">
              <Field label="Server host" required error={fieldError('server')}>
                {(id) => <Input id={id} value={form.server} onChange={(e) => set('server', e.target.value)} invalid={!!fieldError('server')} placeholder="db.example.internal" autoComplete="off" />}
              </Field>
              <Field label="Port" required error={fieldError('port')}>
                {(id) => (
                  <Input
                    id={id}
                    inputMode="numeric"
                    value={form.port}
                    onChange={(e) => {
                      portTouched.current = true;
                      set('port', e.target.value.replace(/[^\d]/g, ''));
                    }}
                    invalid={!!fieldError('port')}
                  />
                )}
              </Field>
            </div>
            <div className="select-row">
              <Field label="Database name" required error={fieldError('databaseName')}>
                {(id) => <Input id={id} value={form.databaseName} onChange={(e) => set('databaseName', e.target.value)} invalid={!!fieldError('databaseName')} autoComplete="off" />}
              </Field>
              <Field label="Username" required error={fieldError('username')}>
                {(id) => <Input id={id} value={form.username} onChange={(e) => set('username', e.target.value)} invalid={!!fieldError('username')} autoComplete="off" />}
              </Field>
            </div>
            <PasswordField
              value={form.password}
              onChange={(v) => set('password', v)}
              error={fieldError('password')}
              keeps={isEdit && editing?.authMethod !== 'keypair'}
            />
          </>
        )}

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
                    <Field label="Private key file" error={errors.sshKeyId ?? (upload.error ? errorMessage(upload.error) : undefined)} hint="Keys are stored encrypted and can be reused for other connections.">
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
            SSH tunnelling is available for PostgreSQL and MySQL connections{snowflake ? ' (Snowflake is reached over HTTPS)' : ''}.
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

/**
 * The SSH server's host key after a test: confirm a new one, see that it matches the trusted
 * one, or (when it changed) trust the new key instead. A confirmed key is saved with the
 * connection and is then the only key QueryTree accepts.
 */
function HostKeyPanel({ prompt, trusted, onConfirm, onUndo }: { prompt: HostKeyPrompt; trusted: string | null; onConfirm: () => void; onUndo: () => void }) {
  const fp = <span className="mono" style={{ wordBreak: 'break-all' }}>{prompt.fingerprint}</span>;
  const check = (
    <div className="faint" style={{ marginTop: 4 }}>
      Compare it with the server&apos;s own key, e.g. <span className="mono">ssh-keygen -lf /etc/ssh/ssh_host_ed25519_key.pub</span> on the SSH server.
    </div>
  );
  switch (prompt.kind) {
    case 'confirm':
      return (
        <Alert
          tone="warning"
          title="Confirm the SSH server's host key"
          className="mb-18"
          action={<Button size="sm" onClick={onConfirm}>Trust this key</Button>}
        >
          The SSH server presented {fp}.{check}
          <div style={{ marginTop: 4 }}>Once confirmed it is saved with the connection, and QueryTree refuses any other key.</div>
        </Alert>
      );
    case 'confirmed':
      return (
        <Alert tone="success" title="SSH host key confirmed" className="mb-18" action={<Button size="sm" variant="ghost" onClick={onUndo}>Undo</Button>}>
          {fp} is saved as the trusted host key when you save the connection.
        </Alert>
      );
    case 'trusted':
      return (
        <Alert tone="info" title="SSH host key matches" className="mb-18">
          The SSH server presented {fp}, the key this connection trusts.
        </Alert>
      );
    case 'changed':
      return (
        <Alert
          tone="danger"
          title="The SSH server's host key has changed"
          className="mb-18"
          action={<Button size="sm" onClick={onConfirm}>Trust the new key</Button>}
        >
          It presented {fp}
          {trusted ? <> but this connection trusts <span className="mono" style={{ wordBreak: 'break-all' }}>{trusted}</span></> : null}. Someone may be
          intercepting the connection. Trust the new key only if you know the server&apos;s key was replaced: it replaces the trusted key when you save.
          {check}
        </Alert>
      );
  }
}

/** The database password: on edit, blank keeps the stored one (when there is one). */
function PasswordField({ value, onChange, error, keeps }: { value: string; onChange: (v: string) => void; error?: string; keeps: boolean }) {
  return (
    <Field
      label="Password"
      required={!keeps}
      error={error}
      hint={keeps ? 'Leave blank to keep the current password.' : 'Encrypted (AES-GCM) before it is stored. Never shown again.'}
      style={{ maxWidth: 320 }}
    >
      {(id) => (
        <Input
          id={id}
          type="password"
          autoComplete="new-password"
          value={value}
          onChange={(e) => onChange(e.target.value)}
          invalid={!!error}
          placeholder={keeps ? '••••••••  (unchanged)' : ''}
        />
      )}
    </Field>
  );
}
