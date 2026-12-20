// The connection form: Snowflake fields, password vs key pair sign-in, and the request body.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  EMPTY_CONNECTION_FORM,
  chooseType,
  connectionPayload,
  connectionTarget,
  formFromConnection,
  isEncryptedPrivateKey,
  privateKeyFileProblem,
  validateConnectionForm,
} from '../../src/lib/connectionForm.ts';
import type { ConnectionFormState, EditingConnection } from '../../src/lib/connectionForm.ts';
import type { Connection } from '../../src/lib/types.ts';

const PEM = '-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASC\n-----END PRIVATE KEY-----\n';
const ENCRYPTED_PEM = '-----BEGIN ENCRYPTED PRIVATE KEY-----\nMIIFNjBgBgkqhkiG9w0BBQ0wUzAyBgkq\n-----END ENCRYPTED PRIVATE KEY-----\n';

function snowflakeForm(overrides: Partial<ConnectionFormState> = {}): ConnectionFormState {
  return {
    ...chooseType(EMPTY_CONNECTION_FORM, 'snowflake', false),
    name: 'Warehouse',
    account: ' myorg-myaccount ',
    warehouse: 'REPORTING_WH',
    databaseName: 'SALES',
    schema: 'PUBLIC',
    username: 'report_user',
    password: 's3cret',
    ...overrides,
  };
}

function savedConnection(overrides: Partial<Connection> = {}): Connection {
  return {
    id: 7,
    name: 'Warehouse',
    type: 'snowflake',
    server: 'myorg-myaccount.snowflakecomputing.com',
    port: 443,
    username: 'svc_user',
    databaseName: 'SALES',
    description: null,
    useSsh: false,
    organisationName: 'Acme',
    ownedByMyOrganisation: true,
    queryCount: 0,
    scheduledReportCount: 0,
    permissions: { canModifyQuery: true, canModifyDatabase: true, canManageAccess: true, canDeleteDatabase: true },
    account: 'myorg-myaccount',
    warehouse: 'REPORTING_WH',
    schema: 'PUBLIC',
    role: null,
    authMethod: 'keypair',
    useSshKey: false,
    sshServer: null,
    sshPort: null,
    sshUsername: null,
    sshKeyId: null,
    sshHostKeyFingerprint: null,
    createdOn: '2026-12-20T10:00:00Z',
    ...overrides,
  };
}

const editingKeyPair: EditingConnection = { type: 'snowflake', authMethod: 'keypair', useSsh: false, useSshKey: false };
const editingPassword: EditingConnection = { type: 'snowflake', authMethod: 'password', useSsh: false, useSshKey: false };

// ------------------------------------------------------------------ choosing the type

test('choosing Snowflake turns SSH off and keeps the port; leaving it drops key pair sign-in', () => {
  const pg = { ...EMPTY_CONNECTION_FORM, useSsh: true, port: '6543' };
  const sf = chooseType(pg, 'snowflake', false);
  assert.equal(sf.type, 'snowflake');
  assert.equal(sf.useSsh, false);
  assert.equal(sf.port, '6543');

  const back = chooseType({ ...sf, authMethod: 'keypair' }, 'mysql', false);
  assert.equal(back.authMethod, 'password');
  assert.equal(back.port, '3306');
  assert.equal(chooseType({ ...sf, authMethod: 'keypair' }, 'snowflake', false).authMethod, 'keypair');
  // SQL Server has no SSH tunnel either.
  assert.equal(chooseType({ ...pg, useSsh: true }, 'sqlserver', false).useSsh, false);
});

// ------------------------------------------------------------------ validation

test('a new Snowflake connection needs account, warehouse, database, schema, user and password; not server or port', () => {
  const errors = validateConnectionForm({ ...snowflakeForm(), account: '', warehouse: '', databaseName: '', schema: '', username: '', password: '', server: '', port: '' }, true, null);
  assert.deepEqual(Object.keys(errors).sort(), ['account', 'databaseName', 'password', 'schema', 'username', 'warehouse']);
  assert.deepEqual(validateConnectionForm(snowflakeForm(), true, null), {});
});

test('testing a Snowflake connection needs only the account and user (as the server)', () => {
  const errors = validateConnectionForm({ ...snowflakeForm(), name: '', warehouse: '', databaseName: '', schema: '' }, false, null);
  assert.deepEqual(errors, {});
});

test('Snowflake names: the account is an identifier, not a host; no quotes or ";" anywhere', () => {
  assert.match(validateConnectionForm(snowflakeForm({ account: 'myorg-myaccount.snowflakecomputing.com' }), true, null).account!, /not the host name/);
  assert.ok(validateConnectionForm(snowflakeForm({ account: 'https://x' }), true, null).account);
  assert.equal(validateConnectionForm(snowflakeForm({ account: 'xy12345.us-east-2.aws' }), true, null).account, undefined);
  for (const field of ['warehouse', 'databaseName', 'schema', 'role', 'username'] as const) {
    assert.ok(validateConnectionForm(snowflakeForm({ [field]: 'A;B' }), true, null)[field], field);
    assert.ok(validateConnectionForm(snowflakeForm({ [field]: 'A"B' }), true, null)[field], field);
  }
  assert.equal(validateConnectionForm(snowflakeForm({ role: '' }), true, null).role, undefined);
});

test('key pair: a key file is needed unless the saved connection has one; no password then', () => {
  const keyPair = snowflakeForm({ authMethod: 'keypair', password: '' });
  assert.ok(validateConnectionForm(keyPair, true, null).privateKey);
  assert.ok(validateConnectionForm(keyPair, true, editingPassword).privateKey);
  assert.deepEqual(validateConnectionForm(keyPair, true, editingKeyPair), {});
  assert.deepEqual(validateConnectionForm({ ...keyPair, privateKey: PEM }, true, null), {});
});

test('back to a password from a key pair needs the password; an unchanged password connection does not', () => {
  const password = snowflakeForm({ password: '' });
  assert.ok(validateConnectionForm(password, true, editingKeyPair).password);
  assert.deepEqual(validateConnectionForm(password, true, editingPassword), {});
});

test('the other types still need server, port and (for a new connection) the password', () => {
  const pg = { ...EMPTY_CONNECTION_FORM, name: 'PG', server: '', port: '70000', databaseName: 'd', username: 'u' };
  assert.deepEqual(Object.keys(validateConnectionForm(pg, true, null)).sort(), ['password', 'port', 'server']);
  // Moving a key pair Snowflake connection to PostgreSQL: it has no stored password.
  const moved = { ...pg, server: 'db', port: '5432' };
  assert.ok(validateConnectionForm(moved, true, editingKeyPair).password);
  assert.deepEqual(validateConnectionForm(moved, true, { ...editingPassword, type: 'postgresql' }), {});
});

// ------------------------------------------------------------------ request body

test('Snowflake with a password: trimmed fields, no server/port/SSH, role null when blank', () => {
  const body = connectionPayload(snowflakeForm({ role: '  ', useSsh: true, sshServer: 'bastion' }), false);
  assert.equal(body.type, 'snowflake');
  assert.equal(body.account, 'myorg-myaccount');
  assert.equal(body.warehouse, 'REPORTING_WH');
  assert.equal(body.schema, 'PUBLIC');
  assert.equal(body.role, null);
  assert.equal(body.authMethod, 'password');
  assert.equal(body.password, 's3cret');
  assert.equal(body.privateKey, null);
  assert.equal(body.privateKeyPassphrase, null);
  assert.equal(body.useSsh, false);
  assert.equal(body.sshServer, null);
});

test('Snowflake with a key pair: the key text and its passphrase, never the password', () => {
  const body = connectionPayload(snowflakeForm({ authMethod: 'keypair', privateKey: ENCRYPTED_PEM, privateKeyPassphrase: 'pp' }), false);
  assert.equal(body.authMethod, 'keypair');
  assert.equal(body.privateKey, ENCRYPTED_PEM);
  assert.equal(body.privateKeyPassphrase, 'pp');
  assert.equal(body.password, null);
});

test('editing a key pair connection without choosing a key keeps the stored key and passphrase', () => {
  const body = connectionPayload(snowflakeForm({ authMethod: 'keypair', privateKey: '', privateKeyPassphrase: 'typed anyway' }), true);
  assert.equal(body.privateKey, null);
  assert.equal(body.privateKeyPassphrase, null);
});

test('a blank password keeps the stored one on edit, and is sent empty for a new connection', () => {
  assert.equal(connectionPayload(snowflakeForm({ password: '' }), true).password, null);
  assert.equal(connectionPayload(snowflakeForm({ password: '' }), false).password, '');
});

test('the other types send their server, port and SSH settings as before', () => {
  const form: ConnectionFormState = {
    ...EMPTY_CONNECTION_FORM,
    name: ' PG ',
    server: ' db.example.com ',
    port: '5432',
    databaseName: 'sales',
    username: 'u',
    password: 'p',
    useSsh: true,
    sshServer: 'bastion',
    sshPort: '22',
    sshUsername: 'tunnel',
    sshAuth: 'key',
    sshKeyId: 3,
    // Leftovers from trying Snowflake are not sent as key pair sign-in.
    privateKey: PEM,
  };
  const body = connectionPayload(form, false);
  assert.equal(body.name, 'PG');
  assert.equal(body.server, 'db.example.com');
  assert.equal(body.port, 5432);
  assert.equal(body.authMethod, 'password');
  assert.equal(body.privateKey, undefined);
  assert.equal(body.sshKeyId, 3);
  assert.equal(body.sshPassword, null);
});

// ------------------------------------------------------------------ editing a saved connection

test('a saved Snowflake connection loads its fields, with blank secrets and its sign-in method', () => {
  const form = formFromConnection(savedConnection({ role: 'REPORTER' }));
  assert.equal(form.type, 'snowflake');
  assert.equal(form.account, 'myorg-myaccount');
  assert.equal(form.warehouse, 'REPORTING_WH');
  assert.equal(form.schema, 'PUBLIC');
  assert.equal(form.role, 'REPORTER');
  assert.equal(form.authMethod, 'keypair');
  assert.equal(form.server, '');
  assert.equal(form.password, '');
  assert.equal(form.privateKey, '');
  assert.equal(formFromConnection(savedConnection({ authMethod: 'password' })).authMethod, 'password');
  // Another type is never key pair.
  assert.equal(formFromConnection(savedConnection({ type: 'mysql', authMethod: 'keypair' })).authMethod, 'password');
});

test('the test result names the Snowflake endpoint, or host:port', () => {
  assert.equal(connectionTarget(snowflakeForm()), 'myorg-myaccount.snowflakecomputing.com');
  assert.equal(connectionTarget({ ...EMPTY_CONNECTION_FORM, server: 'db', port: '5432' }), 'db:5432');
});

// ------------------------------------------------------------------ key files

test('a chosen key file is checked for the obvious mistakes only', () => {
  assert.equal(privateKeyFileProblem(PEM), null);
  assert.equal(privateKeyFileProblem(ENCRYPTED_PEM), null);
  assert.equal(privateKeyFileProblem('-----BEGIN RSA PRIVATE KEY-----\nAAAA\n-----END RSA PRIVATE KEY-----'), null);
  assert.match(privateKeyFileProblem('-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----')!, /public key/);
  assert.match(privateKeyFileProblem('ssh-rsa AAAAB3Nza...')!, /not a PEM private key/);
  assert.match(privateKeyFileProblem(PEM + 'x'.repeat(17 * 1024))!, /too large/);
  assert.equal(isEncryptedPrivateKey(ENCRYPTED_PEM), true);
  assert.equal(isEncryptedPrivateKey(PEM), false);
});
