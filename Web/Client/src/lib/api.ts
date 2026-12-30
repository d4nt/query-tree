// Typed client for the /api/v1 JSON API (see docs/api.md).
//
// Auth model: same-origin cookie session (ASP.NET Identity). Every mutating request
// carries the anti-forgery token in the X-XSRF-TOKEN header. Tokens are bound to the
// signed-in identity, so the cached token is dropped whenever that identity changes
// (login, logout, sign out everywhere, register).
import { appUrl } from './basePath';
import { SCHEMA_VERSION } from './graph';
import type {
  Account,
  AppSettings,
  Connection,
  ConnectionPayload,
  ConnectionSummary,
  ConnectionTestResult,
  ConnectionUser,
  InviteRequest,
  Member,
  MyInvitations,
  NodeDef,
  OrganisationDetail,
  PreviewResults,
  Query,
  QueryResults,
  Schedule,
  SchedulePayload,
  Session,
  SshKey,
  Table,
} from './types';

export class ApiError extends Error {
  code: string;
  status: number;
  details?: Record<string, string[]>;

  constructor(code: string, status: number, message: string, details?: Record<string, string[]>) {
    super(message);
    this.code = code;
    this.status = status;
    this.details = details;
  }

  /** All messages for a field, joined (keys are matched case-insensitively). */
  field(name: string): string | undefined {
    if (!this.details) return undefined;
    const key = Object.keys(this.details).find((k) => k.toLowerCase() === name.toLowerCase());
    return key && this.details[key]?.length ? this.details[key].join(' ') : undefined;
  }
}

interface ErrorEnvelope {
  error?: { code?: string; message?: string; details?: Record<string, string[]> };
}

let csrfToken: Promise<string> | null = null;

/** Fetches (once per identity) the anti-forgery token; the server also sets its cookie. */
function getCsrfToken(): Promise<string> {
  if (!csrfToken) {
    csrfToken = fetch(appUrl('/api/v1/antiforgery'), { credentials: 'include' })
      .then(async (res) => {
        if (!res.ok) throw new ApiError('internal', res.status, 'Could not fetch an anti-forgery token.');
        return ((await res.json()) as { token: string }).token;
      })
      .catch((e) => {
        csrfToken = null;
        throw e;
      });
  }
  return csrfToken;
}

/** Call after the signed-in identity changes. */
function resetCsrfToken() {
  csrfToken = null;
}

const MUTATING = ['POST', 'PUT', 'DELETE', 'PATCH'];

export async function api<T>(path: string, init?: RequestInit): Promise<T> {
  const headers = new Headers(init?.headers);
  if (typeof init?.body === 'string' && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }
  if (MUTATING.includes((init?.method ?? 'GET').toUpperCase())) {
    headers.set('X-XSRF-TOKEN', await getCsrfToken());
  }

  let res: Response;
  try {
    res = await fetch(appUrl(path), { ...init, headers, credentials: 'include' });
  } catch {
    throw new ApiError('network', 0, 'Could not reach the server. Check your connection and try again.');
  }

  if (res.status === 204) return undefined as T;

  const text = await res.text();
  let body: unknown = null;
  if (text) {
    try {
      body = JSON.parse(text);
    } catch {
      body = text;
    }
  }

  if (!res.ok) {
    const env = (body && typeof body === 'object' ? body : {}) as ErrorEnvelope;
    const code = env.error?.code ?? (res.status === 401 ? 'unauthorized' : res.status === 404 ? 'not_found' : 'internal');
    const message = env.error?.message ?? `Request failed (${res.status}).`;
    // A stale token (e.g. the identity changed in another tab): the next attempt fetches a new one.
    if (code === 'antiforgery') resetCsrfToken();
    throw new ApiError(code, res.status, message, env.error?.details);
  }

  return body as T;
}

const json = (method: string, body?: unknown): RequestInit => ({
  method,
  body: body === undefined ? undefined : JSON.stringify(body),
});

// ------------------------------------------------------------------ endpoints

export const endpoints = {
  // session & settings
  session: () => api<Session>('/api/v1/session'),
  settings: () => api<AppSettings>('/api/v1/settings'),

  // auth (anonymous flows) — each identity change drops the cached CSRF token
  login: async (email: string, password: string, rememberMe: boolean) => {
    await api<void>('/api/v1/auth/login', json('POST', { email, password, rememberMe }));
    resetCsrfToken();
  },
  logout: async () => {
    try {
      await api<void>('/api/v1/auth/logout', json('POST'));
    } finally {
      resetCsrfToken();
    }
  },
  register: async (payload: { firstName: string; lastName: string; organisationName: string; email: string; password: string }) => {
    await api<void>('/api/v1/auth/register', json('POST', payload));
    resetCsrfToken();
  },
  forgotPassword: (email: string) => api<void>('/api/v1/auth/forgot-password', json('POST', { email })),
  resetPassword: (payload: { email: string; code: string; password: string }) =>
    api<void>('/api/v1/auth/reset-password', json('POST', payload)),
  confirmEmail: (userId: string, code: string) =>
    api<void>('/api/v1/auth/confirm-email', json('POST', { userId, code })),

  // account
  account: () => api<Account>('/api/v1/account'),
  updateAccount: (payload: { firstName: string; lastName: string }) => api<Account>('/api/v1/account', json('PUT', payload)),
  sendConfirmationEmail: () => api<void>('/api/v1/account/confirmation-email', json('POST')),
  changePassword: (currentPassword: string, newPassword: string) =>
    api<void>('/api/v1/account/password', json('POST', { currentPassword, newPassword })),
  /** Ends every session of this account, this browser's included (an identity change, like logout). */
  signOutEverywhere: async () => {
    await api<void>('/api/v1/account/sign-out-everywhere', json('POST'));
    resetCsrfToken();
  },

  // connections
  listConnections: () => api<ConnectionSummary[]>('/api/v1/connections'),
  getConnection: (id: number) => api<Connection>(`/api/v1/connections/${id}`),
  createConnection: (payload: ConnectionPayload) => api<Connection>('/api/v1/connections', json('POST', payload)),
  updateConnection: (id: number, payload: ConnectionPayload) => api<Connection>(`/api/v1/connections/${id}`, json('PUT', payload)),
  deleteConnection: (id: number) => api<void>(`/api/v1/connections/${id}`, json('DELETE')),
  testConnection: (payload: Omit<ConnectionPayload, 'name'> & { connectionId?: number }) =>
    api<ConnectionTestResult>('/api/v1/connections/test', json('POST', payload)),
  /** Forget the trusted SSH host key: the next tunnel trusts the key the server presents. */
  resetSshHostKey: (id: number) => api<Connection>(`/api/v1/connections/${id}/ssh-host-key`, json('DELETE')),
  connectionStatus: (id: number) => api<{ status: string }>(`/api/v1/connections/${id}/status`),
  connectionTables: (id: number) => api<Table[]>(`/api/v1/connections/${id}/tables`),

  // per-connection access (Users tab)
  connectionUsers: (id: number) => api<ConnectionUser[]>(`/api/v1/connections/${id}/users`),
  /** New grants return { emailSent }; changing an existing role returns nothing. */
  setConnectionUser: (id: number, email: string, accessType: string) =>
    api<{ emailSent: boolean } | undefined>(`/api/v1/connections/${id}/users`, json('PUT', { email, accessType })),
  removeConnectionUser: (id: number, email: string) =>
    api<void>(`/api/v1/connections/${id}/users/${encodeURIComponent(email)}`, json('DELETE')),

  // builder live preview (unsaved graph)
  preview: (connectionId: number, nodes: NodeDef[], nodeId: string, start = 0, length = 100) =>
    api<PreviewResults>(`/api/v1/connections/${connectionId}/preview`, json('POST', { nodes, nodeId, start, length, schemaVersion: SCHEMA_VERSION })),
  previewSql: (connectionId: number, nodes: NodeDef[], nodeId: string, init?: { signal?: AbortSignal }) =>
    api<PreviewResults>(`/api/v1/connections/${connectionId}/preview`, {
      ...json('POST', { nodes, nodeId, sqlOnly: true, schemaVersion: SCHEMA_VERSION }),
      signal: init?.signal,
    }).then((r) => r.sql ?? ''),

  // queries (reports)
  listQueries: (connectionId: number) => api<Query[]>(`/api/v1/connections/${connectionId}/queries`),
  getQuery: (id: number) => api<Query>(`/api/v1/queries/${id}`),
  createQuery: (payload: { connectionId: number; name: string; description?: string | null; queryDefinition?: string | null }) =>
    api<Query>('/api/v1/queries', json('POST', payload)),
  updateQuery: (id: number, payload: { name: string; description?: string | null; queryDefinition?: string | null }) =>
    api<Query>(`/api/v1/queries/${id}`, json('PUT', payload)),
  deleteQuery: (id: number) => api<void>(`/api/v1/queries/${id}`, json('DELETE')),
  queryResults: (id: number, start: number, length: number) =>
    api<QueryResults>(`/api/v1/queries/${id}/results?start=${start}&length=${length}`),
  exportUrl: (queryId: number) => appUrl(`/api/v1/queries/${queryId}/export`),

  // schedule
  getSchedule: (queryId: number) => api<Schedule>(`/api/v1/queries/${queryId}/schedule`),
  putSchedule: (queryId: number, payload: SchedulePayload) =>
    api<Schedule>(`/api/v1/queries/${queryId}/schedule`, json('PUT', payload)),
  sendTestEmail: (queryId: number) => api<void>(`/api/v1/queries/${queryId}/schedule/test`, json('POST')),
  removeSchedule: (queryId: number) =>
    api<unknown>(`/api/v1/queries/${queryId}/schedule`, json('PUT', { frequency: 'none', time: '00:00', recipients: '' })),

  // organisation & team
  organisation: () => api<OrganisationDetail>('/api/v1/organisation'),
  updateOrganisation: (name: string) => api<OrganisationDetail>('/api/v1/organisation', json('PUT', { name })),
  members: () => api<Member[]>('/api/v1/organisation/members'),
  invite: (payload: InviteRequest) => api<{ emailSent: boolean }>('/api/v1/organisation/invites', json('POST', payload)),
  updateMember: (email: string, payload: InviteRequest) =>
    api<void>(`/api/v1/organisation/members/${encodeURIComponent(email)}`, json('PUT', payload)),
  removeMember: (email: string) => api<void>(`/api/v1/organisation/members/${encodeURIComponent(email)}`, json('DELETE')),

  // invitations received
  invitations: () => api<MyInvitations>('/api/v1/invitations'),
  acceptOrgInvite: (id: number) => api<void>(`/api/v1/invitations/organisations/${id}/accept`, json('POST')),
  declineOrgInvite: (id: number) => api<void>(`/api/v1/invitations/organisations/${id}/decline`, json('POST')),
  acceptDbInvite: (databaseId: number) => api<void>(`/api/v1/invitations/databases/${databaseId}/accept`, json('POST')),
  declineDbInvite: (databaseId: number) => api<void>(`/api/v1/invitations/databases/${databaseId}/decline`, json('POST')),

  // ssh keys
  sshKeys: () => api<SshKey[]>('/api/v1/ssh-keys'),
  uploadSshKey: (file: File) => {
    const form = new FormData();
    form.append('file', file);
    return api<{ id: number; filename: string }>('/api/v1/ssh-keys', { method: 'POST', body: form });
  },
};

/** Human-friendly message for any thrown value (ApiError carries the server's message). */
export function errorMessage(e: unknown, fallback = 'Something went wrong.'): string {
  return e instanceof Error && e.message ? e.message : fallback;
}
