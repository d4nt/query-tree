// The connection form's state, validation and request body (pure: unit tested in
// tests/unit/connectionForm.test.ts). The page (pages/connections/ConnectionFormPage.tsx) renders it.
import type { AuthMethod, Connection, ConnectionPayload, ConnectionTestResult, DbType } from './types';
import { DB_TYPES, dbType } from './util.ts';

export interface ConnectionFormState {
  type: DbType;
  name: string;
  description: string;
  server: string;
  port: string;
  databaseName: string;
  username: string;
  password: string;
  /** Snowflake: account identifier, warehouse, schema and optional role. */
  account: string;
  warehouse: string;
  schema: string;
  role: string;
  /** Snowflake only: password or key pair (the other types always use a password). */
  authMethod: AuthMethod;
  /** Key pair: the text of the chosen private key file ('' = none chosen; on edit, keep the stored key). */
  privateKey: string;
  privateKeyFilename: string;
  privateKeyPassphrase: string;
  useSsh: boolean;
  sshServer: string;
  sshPort: string;
  sshUsername: string;
  sshAuth: 'password' | 'key';
  sshPassword: string;
  sshKeyId: number | null;
  /**
   * The SSH host key fingerprint the user confirmed after a test ('' = none confirmed: a saved
   * connection keeps its trusted key, a new one trusts the key of its first tunnel). Saved with
   * the connection; forgotten when the SSH server, its port or the tunnel itself changes.
   */
  sshHostKeyFingerprint: string;
}

export type ConnectionFormErrors = Partial<Record<keyof ConnectionFormState, string>>;

export const EMPTY_CONNECTION_FORM: ConnectionFormState = {
  type: 'postgresql',
  name: '',
  description: '',
  server: '',
  port: '5432',
  databaseName: '',
  username: '',
  password: '',
  account: '',
  warehouse: '',
  schema: '',
  role: '',
  authMethod: 'password',
  privateKey: '',
  privateKeyFilename: '',
  privateKeyPassphrase: '',
  useSsh: false,
  sshServer: '',
  sshPort: '22',
  sshUsername: '',
  sshAuth: 'password',
  sshPassword: '',
  sshKeyId: null,
  sshHostKeyFingerprint: '',
};

export const isSnowflake = (type: string) => type === 'snowflake';

/** SSH tunnels are supported for PostgreSQL and MySQL connections only (server-side rule). */
export const sshSupported = (type: string) => type === 'postgresql' || type === 'mysql';

/** The form for editing a saved connection (secrets are never sent back, so they start blank). */
export function formFromConnection(c: Connection): ConnectionFormState {
  const snowflake = isSnowflake(c.type);
  return {
    ...EMPTY_CONNECTION_FORM,
    type: DB_TYPES.some((t) => t.value === c.type) ? c.type : 'postgresql',
    name: c.name,
    description: c.description ?? '',
    // A Snowflake connection's server/port are derived from its account; not edited.
    server: snowflake ? '' : c.server,
    port: snowflake ? String(dbType('postgresql').port) : String(c.port),
    databaseName: c.databaseName,
    username: c.username,
    account: c.account ?? '',
    warehouse: c.warehouse ?? '',
    schema: c.schema ?? '',
    role: c.role ?? '',
    authMethod: snowflake && c.authMethod === 'keypair' ? 'keypair' : 'password',
    useSsh: c.useSsh,
    sshServer: c.sshServer ?? '',
    sshPort: String(c.sshPort ?? 22),
    sshUsername: c.sshUsername ?? '',
    sshAuth: c.useSshKey ? 'key' : 'password',
    sshKeyId: c.sshKeyId,
  };
}

/** The fields that say which SSH server a confirmed host key belongs to. */
const SSH_SERVER_FIELDS: readonly (keyof ConnectionFormState)[] = ['useSsh', 'sshServer', 'sshPort'];

/**
 * Sets one field. A confirmed host key belongs to one SSH server: changing the server, its port
 * or turning the tunnel off forgets it (as the server forgets a trusted key).
 */
export function setField<K extends keyof ConnectionFormState>(form: ConnectionFormState, k: K, v: ConnectionFormState[K]): ConnectionFormState {
  const next = { ...form, [k]: v };
  if (SSH_SERVER_FIELDS.includes(k) && form[k] !== v) next.sshHostKeyFingerprint = '';
  return next;
}

/** Switches the database type: the port follows the type's default until the user set their own. */
export function chooseType(form: ConnectionFormState, type: DbType, portTouched: boolean): ConnectionFormState {
  const useSsh = sshSupported(type) ? form.useSsh : false;
  return {
    ...form,
    type,
    port: portTouched || isSnowflake(type) ? form.port : String(dbType(type).port),
    useSsh,
    sshHostKeyFingerprint: useSsh ? form.sshHostKeyFingerprint : '',
    // Key pair sign-in is Snowflake's.
    authMethod: isSnowflake(type) ? form.authMethod : 'password',
  };
}

/** Snowflake names may not hold quotes, ';' or control characters (server-side rule). */
const UNSAFE_SNOWFLAKE_NAME = /["';\u0000-\u001f\u007f]/;
/** An account identifier: letters, digits, '-', '_' and '.', starting with a letter or digit. */
const SNOWFLAKE_ACCOUNT = /^[A-Za-z0-9][A-Za-z0-9._-]*$/;

/** What the form knows about the connection being edited (null when creating one). */
export interface EditingConnection {
  authMethod: AuthMethod;
  type: DbType;
  useSsh: boolean;
  useSshKey: boolean;
}

/**
 * The form's problems, by field (empty: fine). `forSave` also checks what only saving needs
 * (the name, and for Snowflake the warehouse, database and schema), as the server does.
 */
export function validateConnectionForm(form: ConnectionFormState, forSave: boolean, editing: EditingConnection | null): ConnectionFormErrors {
  const e: ConnectionFormErrors = {};
  if (forSave && !form.name.trim()) e.name = 'Give the connection a name.';

  if (isSnowflake(form.type)) {
    const account = form.account.trim();
    if (!account) e.account = 'Enter the account identifier.';
    else if (account.toLowerCase().endsWith('.snowflakecomputing.com'))
      e.account = 'Enter the account identifier (e.g. myorg-myaccount), not the host name.';
    else if (!SNOWFLAKE_ACCOUNT.test(account)) e.account = "Use letters, digits, '-', '_' and '.' only.";

    const names: [keyof ConnectionFormState, string, boolean][] = [
      ['warehouse', 'Enter the warehouse.', forSave],
      ['databaseName', 'Enter the database name.', forSave],
      ['schema', 'Enter the schema.', forSave],
      ['role', '', false],
      ['username', 'Enter the username.', true],
    ];
    for (const [field, missing, required] of names) {
      const value = String(form[field]).trim();
      if (!value) {
        if (required) e[field] = missing;
      } else if (UNSAFE_SNOWFLAKE_NAME.test(value)) e[field] = "Quotes, ';' and control characters aren't allowed.";
    }

    const wasSnowflake = editing != null && isSnowflake(editing.type);
    if (form.authMethod === 'keypair') {
      const hasStoredKey = wasSnowflake && editing!.authMethod === 'keypair';
      if (!form.privateKey && !hasStoredKey) e.privateKey = 'Choose the private key file (.p8).';
    } else {
      const switchingFromKeyPair = wasSnowflake && editing!.authMethod === 'keypair';
      if (!form.password && (editing == null || switchingFromKeyPair)) e.password = 'Enter the password.';
    }
    return e;
  }

  if (!form.server.trim()) e.server = 'Enter the server host.';
  const port = Number(form.port);
  if (!Number.isInteger(port) || port < 1 || port > 65535) e.port = 'Enter a port between 1 and 65535.';
  if (!form.databaseName.trim()) e.databaseName = 'Enter the database name.';
  if (!form.username.trim()) e.username = 'Enter the username.';
  const hadKeyPair = editing != null && editing.authMethod === 'keypair';
  if (!form.password && (editing == null || hadKeyPair)) e.password = 'Enter the password.';
  if (form.useSsh && sshSupported(form.type)) {
    if (!form.sshServer.trim()) e.sshServer = 'Enter the SSH server.';
    const sp = Number(form.sshPort);
    if (!Number.isInteger(sp) || sp < 1 || sp > 65535) e.sshPort = 'Enter a valid port.';
    if (!form.sshUsername.trim()) e.sshUsername = 'Enter the SSH username.';
    if (form.sshAuth === 'key' && form.sshKeyId == null) e.sshKeyId = 'Choose or upload a private key.';
    const hadPassword = editing != null && editing.useSsh && !editing.useSshKey;
    if (form.sshAuth === 'password' && !form.sshPassword && !hadPassword) e.sshPassword = 'Enter the SSH password.';
  }
  return e;
}

/** The request body for create / update / test. On edit, blank secrets keep the stored ones. */
export function connectionPayload(form: ConnectionFormState, isEdit: boolean): ConnectionPayload {
  const blankKeeps = isEdit ? null : '';
  if (isSnowflake(form.type)) {
    const keyPair = form.authMethod === 'keypair';
    return {
      name: form.name.trim(),
      type: 'snowflake',
      // The server derives the endpoint from the account.
      server: '',
      port: 0,
      account: form.account.trim(),
      warehouse: form.warehouse.trim(),
      databaseName: form.databaseName.trim(),
      schema: form.schema.trim(),
      role: form.role.trim() || null,
      username: form.username.trim(),
      description: form.description.trim() || null,
      authMethod: form.authMethod,
      password: keyPair ? null : form.password || blankKeeps,
      privateKey: keyPair ? form.privateKey || null : null,
      // The passphrase belongs to the key it opens: sent with a new key only.
      privateKeyPassphrase: keyPair && form.privateKey ? form.privateKeyPassphrase || null : null,
      useSsh: false,
      sshServer: null,
      sshPort: null,
      sshUsername: null,
      sshPassword: null,
      sshKeyId: null,
      sshHostKeyFingerprint: null,
    };
  }

  const ssh = form.useSsh && sshSupported(form.type);
  return {
    name: form.name.trim(),
    type: form.type,
    server: form.server.trim(),
    port: Number(form.port),
    username: form.username.trim(),
    databaseName: form.databaseName.trim(),
    description: form.description.trim() || null,
    authMethod: 'password',
    password: form.password || blankKeeps,
    useSsh: ssh,
    sshServer: ssh ? form.sshServer.trim() : null,
    sshPort: ssh ? Number(form.sshPort) : null,
    sshUsername: ssh ? form.sshUsername.trim() : null,
    sshPassword: ssh && form.sshAuth === 'password' ? form.sshPassword || null : null,
    sshKeyId: ssh && form.sshAuth === 'key' ? form.sshKeyId : null,
    sshHostKeyFingerprint: ssh ? form.sshHostKeyFingerprint || null : null,
  };
}

/**
 * What the form shows about the SSH server's host key after a test (null: nothing to show):
 * - `confirm`: nothing trusted yet; the user should check the fingerprint and confirm it.
 * - `confirmed`: the user confirmed this key; it is saved with the connection.
 * - `trusted`: the key the saved connection already trusts.
 * - `changed`: a different key than the trusted one (the tunnel was refused); the user may trust
 *   the new key if they expected the change, which replaces the old one on save.
 */
export type HostKeyPrompt = { kind: 'confirm' | 'confirmed' | 'trusted' | 'changed'; fingerprint: string };

export function hostKeyPrompt(form: ConnectionFormState, result: ConnectionTestResult | null): HostKeyPrompt | null {
  const fingerprint = result?.sshHostKeyFingerprint;
  if (!fingerprint || !result?.sshHostKeyStatus || !form.useSsh || !sshSupported(form.type)) return null;
  if (form.sshHostKeyFingerprint === fingerprint) return { kind: 'confirmed', fingerprint };
  switch (result.sshHostKeyStatus) {
    case 'trusted':
      return { kind: 'trusted', fingerprint };
    case 'changed':
      return { kind: 'changed', fingerprint };
    default:
      return { kind: 'confirm', fingerprint };
  }
}

/** The user confirmed the host key a test reported: it is sent with the next test and saved. */
export function confirmHostKey(form: ConnectionFormState, fingerprint: string): ConnectionFormState {
  return { ...form, sshHostKeyFingerprint: fingerprint };
}

/** Where "Test connection" reached, for the success message. */
export function connectionTarget(form: ConnectionFormState): string {
  return isSnowflake(form.type) ? `${form.account.trim()}.snowflakecomputing.com` : `${form.server.trim()}:${form.port}`;
}

/** The longest private key file the form reads (the server's limit is 16 KiB of text). */
export const MAX_PRIVATE_KEY_BYTES = 16 * 1024;

/**
 * A quick look at a chosen key file before it is sent: the server checks it properly (RSA,
 * passphrase), this only catches the wrong file. Returns an error message, or null.
 */
export function privateKeyFileProblem(text: string): string | null {
  if (text.length > MAX_PRIVATE_KEY_BYTES) return 'That file is too large to be a private key.';
  if (/-----BEGIN [A-Z ]*PUBLIC KEY-----/.test(text) && !/-----BEGIN [A-Z ]*PRIVATE KEY-----/.test(text))
    return 'That is a public key: choose the private key (the public key goes on the Snowflake user).';
  if (!/-----BEGIN [A-Z ]*PRIVATE KEY-----/.test(text)) return 'That file is not a PEM private key (.p8).';
  return null;
}

/** The chosen key file is encrypted (needs its passphrase). */
export const isEncryptedPrivateKey = (text: string) => text.includes('-----BEGIN ENCRYPTED PRIVATE KEY-----');
