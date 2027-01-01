// DTO types matching the /api/v1 contracts (see docs/api.md).

export interface SessionUser {
  id: string;
  firstName: string;
  lastName: string;
  email: string;
}

export interface Organisation {
  id: number;
  name: string | null;
}

export interface Session {
  user: SessionUser;
  organisation: Organisation;
}

export interface AppSettings {
  systemName: string;
  systemLogo: string | null;
  extraCss: string | null;
  allowAdvancedQuery: boolean;
  /** Privacy/terms link for the sign-in and register pages; null when none is configured. */
  privacyLinkUrl: string | null;
  privacyLinkText: string | null;
}

export type DbType = 'sqlserver' | 'postgresql' | 'mysql' | 'snowflake';

/** How QueryTree signs in to a database: a password, or (Snowflake only) an RSA key pair. */
export type AuthMethod = 'password' | 'keypair';

export interface ConnectionPermissions {
  canModifyQuery: boolean;
  canModifyDatabase: boolean;
  canManageAccess: boolean;
  canDeleteDatabase: boolean;
}

export interface ConnectionSummary {
  id: number;
  name: string;
  type: DbType;
  server: string;
  port: number;
  username: string;
  databaseName: string;
  description: string | null;
  useSsh: boolean;
  organisationName: string | null;
  /** The database belongs to the signed-in user's organisation (not shared in from another). */
  ownedByMyOrganisation: boolean;
  queryCount: number;
  scheduledReportCount: number;
  permissions: ConnectionPermissions;
}

export interface Connection extends ConnectionSummary {
  /** Snowflake only (null otherwise): the account identifier, e.g. "myorg-myaccount". */
  account: string | null;
  warehouse: string | null;
  schema: string | null;
  /** Snowflake only, optional: null means the user's default role. */
  role: string | null;
  authMethod: AuthMethod;
  useSshKey: boolean;
  sshServer: string | null;
  sshPort: number | null;
  sshUsername: string | null;
  sshKeyId: number | null;
  /** The SSH server's trusted host key ("SHA256:…"), recorded on the first tunnel; null until then or after a reset. */
  sshHostKeyFingerprint: string | null;
  createdOn: string;
}

export interface ConnectionPayload {
  name: string;
  type: DbType;
  server: string;
  port: number;
  username: string;
  databaseName: string;
  description?: string | null;
  password?: string | null;
  /** Snowflake fields (ignored for the other types). */
  account?: string | null;
  warehouse?: string | null;
  schema?: string | null;
  role?: string | null;
  authMethod?: AuthMethod;
  /** Key pair: the text of the private key file (write-only; null keeps the stored key). */
  privateKey?: string | null;
  /** Key pair: the passphrase of an encrypted private key (sent with a new key only). */
  privateKeyPassphrase?: string | null;
  useSsh: boolean;
  sshServer?: string | null;
  sshPort?: number | null;
  sshUsername?: string | null;
  sshPassword?: string | null;
  sshKeyId?: number | null;
  /**
   * An SSH host key fingerprint the user confirmed after a test: saved as the connection's
   * trusted key (create / update), and the only key a test accepts. Null keeps the trusted key.
   */
  sshHostKeyFingerprint?: string | null;
}

/** How the host key the SSH server presented relates to the trusted one. */
export type SshHostKeyStatus = 'new' | 'trusted' | 'changed';

export interface ConnectionTestResult {
  ok: boolean;
  error: string | null;
  /** Over SSH, once the key exchange got that far: the host key the server presented (accepted or not). */
  sshHostKeyFingerprint?: string | null;
  sshHostKeyStatus?: SshHostKeyStatus | null;
}

export interface TableColumn {
  name: string;
  dataType: string;
  isPrimaryKey: boolean;
  /** Set for foreign keys: the parent table's display name and key column. */
  referencesTable?: string | null;
  referencesColumn?: string | null;
}

export interface Table {
  name: string;
  displayName: string;
  columns: TableColumn[];
}

export interface Query {
  id: number;
  name: string;
  description: string | null;
  connectionId: number;
  queryDefinition: string | null;
  createdByEmail: string | null;
  createdOn: string | null;
  lastEditedByEmail: string | null;
  lastEditedOn: string | null;
  hasSchedule: boolean;
}

export type CellValue = string | number | boolean | null;

export interface QueryResults {
  status: string;
  columns: string[];
  columnTypes: string[];
  rows: CellValue[][];
  rowCount: number;
}

export interface PreviewResults extends QueryResults {
  sql: string | null;
  elapsedMs: number;
}

export type Frequency = 'daily' | 'weekly' | 'monthly' | 'none';

export interface Schedule {
  frequency: string;
  time: string | null;
  dayOfWeek: string | null;
  dayOfMonth: number | null;
  recipients: string;
  /** From the Hangfire recurring job; null until known. */
  nextRun?: string | null;
  lastRun?: string | null;
  lastRunStatus?: string | null;
}

export interface SchedulePayload {
  frequency: Frequency;
  time: string;
  dayOfWeek?: string | null;
  dayOfMonth?: number | null;
  recipients: string;
}

export interface MemberPermission {
  databaseId: number;
  accessType: string;
}

export interface Member {
  email: string;
  isOrganisationAdmin: boolean;
  permissions: MemberPermission[];
  status: 'active' | 'pending';
  name: string | null;
}

export type AccessType = 'admin' | 'reportBuilder' | 'reportViewer';

export interface ConnectionUser {
  email: string;
  name: string | null;
  /** 'organisationAdmin' = implicit full access via the owning organisation. */
  role: AccessType | 'organisationAdmin';
  status: 'active' | 'pending';
}

export interface Account {
  id: string;
  firstName: string;
  lastName: string;
  email: string;
  emailConfirmed: boolean;
  createdOn: string;
  organisation: Organisation;
  otherDatabases: { databaseId: number; databaseName: string; accessType: AccessType }[];
}

export interface OrganisationDetail {
  id: number;
  name: string;
  connectionCount: number;
  userCount: number;
}

export interface InviteRequest {
  email: string;
  isOrganisationAdmin: boolean;
  databasePermissions?: MemberPermission[] | null;
}

export interface OrganisationInvitation {
  id: number;
  organisationName: string;
  invitedByEmail: string;
}

export interface DatabaseInvitation {
  databaseId: number;
  databaseName: string;
  accessType: AccessType;
}

export interface MyInvitations {
  organisations: OrganisationInvitation[];
  databases: DatabaseInvitation[];
}

export interface SshKey {
  id: number;
  filename: string;
  createdOn: string;
}

// ------------------------------------------------------------------ engine
// Node-graph definition (Engine JSON). The backend parses a flat list of
// node objects plus a SelectedNodeId and SchemaVersion; see Engine/QuerySchema.cs.

export type NodeType =
  | 'Data Table'
  | 'Join'
  | 'Filter'
  | 'Sort'
  | 'Select'
  | 'Summarize'
  | 'Extract'
  | 'Append'
  | 'Bar Chart'
  | 'Line Chart'
  | 'Pie Chart'
  | 'Area Chart'
  | 'Scatter Chart'
  | 'Box Plot';

export interface NodeDef {
  Id: string;
  Type: NodeType;
  Inputs?: string[];
  // Canvas metadata (ignored by the Engine). Same keys the legacy jQuery builder
  // saved, so reports open in either builder with their layout intact.
  Name?: string;
  Top?: number;
  Left?: number;
  // Data Table
  Table?: string;
  // Join
  JoinType?: string;
  Table1Column?: string;
  Table2Column?: string;
  // Filter
  FilterColumnIndex?: number;
  Operator?: string;
  FilterCompareColumnIndex?: number | null;
  FilterValue1?: string | null;
  CaseSensitive?: boolean;
  // Sort
  SortColumns?: string[];
  SortDirections?: boolean[];
  // Select
  IncludedColumnIndexes?: number[];
  ColumnAliases?: (string | null)[];
  // Summarize (enums serialised as numeric strings)
  GroupByColumnIndexes?: number[];
  GroupByFunctions?: (string | null)[];
  AggFunctions?: string[];
  AggColumnIndexes?: number[];
  // Extract (enums are name strings)
  InputColumnIndex?: number;
  StartType?: string;
  StartPosition?: number;
  StartSearch?: string;
  EndType?: string;
  EndPosition?: number;
  EndSearch?: string;
  ResultColumnName?: string;
  // Append
  IncludeUniqueColumns?: boolean;
  // Charts
  HorizontalAxis?: string;
  Values1?: string;
  DataSeriesColumnIndexes?: number[];
  /** Area chart: stack the series on each other (else they overlap). Drawing only: ignored by the Engine. */
  Stacked?: boolean;
  /** Scatter chart: the input column whose values colour the points (null = none); returned last. */
  ColorColumnIndex?: number | null;
}

export interface QueryDefinition {
  /** Definition version (missing = 1); the API serves the current one. See Engine/QuerySchema.cs. */
  SchemaVersion?: number;
  Nodes: NodeDef[];
  SelectedNodeId: string;
}
