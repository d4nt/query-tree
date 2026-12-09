-- A QueryTree database as the last legacy release (1cfde02, Feb 2024: .NET 6, EF Core 6,
-- Hangfire 1.7.32 + Hangfire.SQLite 1.4.2) left it, for LegacyUpgradeApiTests.
-- Schema: the three deleted legacy migrations (git show 41b2cdc^:Web/Migrations), applied by
-- EF Core 6.0.11, plus the tables Hangfire.SQLite 1.4.2 creates; the history ProductVersions
-- are the EF 2.0 ones they were first applied with.
-- Data: two users, each with the organisation legacy registration created (password
-- "Legacy-Passw0rd!", an Identity V3 hash with PBKDF2-HMACSHA256 and 10000 iterations, as
-- Identity 2-6 wrote it); the viewer has Report Viewer access to the owner's MySQL connection
-- (over SSH); secrets encrypted
-- by a copy of the legacy AES-CBC PasswordManager under the 16-byte key
-- 00112233445566778899AABBCCDDEEFF (the test writes it as the key file), two reports saved by
-- the legacy jQuery builder and wizard (no SchemaVersion), a weekly schedule and the recurring
-- job Hangfire 1.7 stored for it (with the legacy report link /Queries/Details/1).
BEGIN TRANSACTION;
CREATE TABLE "__EFMigrationsHistory" (
    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
    "ProductVersion" TEXT NOT NULL
);
CREATE TABLE "AspNetRoles" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_AspNetRoles" PRIMARY KEY,
    "ConcurrencyStamp" TEXT NULL,
    "Name" TEXT NULL,
    "NormalizedName" TEXT NULL
);
CREATE TABLE "AspNetUserTokens" (
    "UserId" TEXT NOT NULL,
    "LoginProvider" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Value" TEXT NULL,
    CONSTRAINT "PK_AspNetUserTokens" PRIMARY KEY ("UserId", "LoginProvider", "Name")
);
CREATE TABLE "Organisations" (
    "OrganisationId" INTEGER NOT NULL CONSTRAINT "PK_Organisations" PRIMARY KEY AUTOINCREMENT,
    "CreatedOn" TEXT NOT NULL,
    "NumberOfConnections" INTEGER NOT NULL,
    "NumberOfUsers" INTEGER NOT NULL,
    "OrganisationName" TEXT NULL
);
CREATE TABLE "AspNetRoleClaims" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_AspNetRoleClaims" PRIMARY KEY AUTOINCREMENT,
    "ClaimType" TEXT NULL,
    "ClaimValue" TEXT NULL,
    "RoleId" TEXT NOT NULL,
    CONSTRAINT "FK_AspNetRoleClaims_AspNetRoles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "AspNetRoles" ("Id") ON DELETE CASCADE
);
CREATE TABLE "AspNetUsers" (
    "Id" TEXT NOT NULL CONSTRAINT "PK_AspNetUsers" PRIMARY KEY,
    "AccessFailedCount" INTEGER NOT NULL,
    "ConcurrencyStamp" TEXT NULL,
    "Discriminator" TEXT NOT NULL,
    "Email" TEXT NULL,
    "EmailConfirmed" INTEGER NOT NULL,
    "LockoutEnabled" INTEGER NOT NULL,
    "LockoutEnd" TEXT NULL,
    "NormalizedEmail" TEXT NULL,
    "NormalizedUserName" TEXT NULL,
    "PasswordHash" TEXT NULL,
    "PhoneNumber" TEXT NULL,
    "PhoneNumberConfirmed" INTEGER NOT NULL,
    "SecurityStamp" TEXT NULL,
    "TwoFactorEnabled" INTEGER NOT NULL,
    "UserName" TEXT NULL,
    "CreatedOn" TEXT NULL,
    "FirstName" TEXT NULL,
    "LastName" TEXT NULL,
    "OrganisationId" INTEGER NULL,
    "UserId" INTEGER NULL,
    CONSTRAINT "FK_AspNetUsers_Organisations_OrganisationId" FOREIGN KEY ("OrganisationId") REFERENCES "Organisations" ("OrganisationId") ON DELETE CASCADE
);
CREATE TABLE "AspNetUserClaims" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_AspNetUserClaims" PRIMARY KEY AUTOINCREMENT,
    "ClaimType" TEXT NULL,
    "ClaimValue" TEXT NULL,
    "UserId" TEXT NOT NULL,
    CONSTRAINT "FK_AspNetUserClaims_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
);
CREATE TABLE "AspNetUserLogins" (
    "LoginProvider" TEXT NOT NULL,
    "ProviderKey" TEXT NOT NULL,
    "ProviderDisplayName" TEXT NULL,
    "UserId" TEXT NOT NULL,
    CONSTRAINT "PK_AspNetUserLogins" PRIMARY KEY ("LoginProvider", "ProviderKey"),
    CONSTRAINT "FK_AspNetUserLogins_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
);
CREATE TABLE "AspNetUserRoles" (
    "UserId" TEXT NOT NULL,
    "RoleId" TEXT NOT NULL,
    CONSTRAINT "PK_AspNetUserRoles" PRIMARY KEY ("UserId", "RoleId"),
    CONSTRAINT "FK_AspNetUserRoles_AspNetRoles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "AspNetRoles" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_AspNetUserRoles_AspNetUsers_UserId" FOREIGN KEY ("UserId") REFERENCES "AspNetUsers" ("Id") ON DELETE CASCADE
);
CREATE TABLE "OrganisationInvites" (
    "OrganisationInviteId" INTEGER NOT NULL CONSTRAINT "PK_OrganisationInvites" PRIMARY KEY AUTOINCREMENT,
    "AcceptedOn" TEXT NULL,
    "CreatedById" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "InviteEmail" TEXT NULL,
    "OrganisationId" INTEGER NOT NULL,
    "RejectedOn" TEXT NULL,
    CONSTRAINT "FK_OrganisationInvites_AspNetUsers_CreatedById" FOREIGN KEY ("CreatedById") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "SshKeyFiles" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_SshKeyFiles" PRIMARY KEY AUTOINCREMENT,
    "ContentType" TEXT NULL,
    "CreatedById" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "Filename" TEXT NULL,
    CONSTRAINT "FK_SshKeyFiles_AspNetUsers_CreatedById" FOREIGN KEY ("CreatedById") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "DatabaseConnections" (
    "DatabaseConnectionID" INTEGER NOT NULL CONSTRAINT "PK_DatabaseConnections" PRIMARY KEY AUTOINCREMENT,
    "CreatedOn" TEXT NOT NULL,
    "DatabaseName" TEXT NOT NULL,
    "Description" TEXT NULL,
    "Name" TEXT NOT NULL,
    "OrganisationId" INTEGER NOT NULL,
    "Port" INTEGER NOT NULL,
    "Server" TEXT NOT NULL,
    "SshKeyFileID" INTEGER NULL,
    "SshPort" INTEGER NULL,
    "SshUsername" TEXT NULL,
    "Type" INTEGER NOT NULL,
    "UseSsh" INTEGER NOT NULL,
    "UseSshKey" INTEGER NOT NULL,
    "Username" TEXT NOT NULL, SshServer TEXT,
    CONSTRAINT "FK_DatabaseConnections_Organisations_OrganisationId" FOREIGN KEY ("OrganisationId") REFERENCES "Organisations" ("OrganisationId") ON DELETE CASCADE,
    CONSTRAINT "FK_DatabaseConnections_SshKeyFiles_SshKeyFileID" FOREIGN KEY ("SshKeyFileID") REFERENCES "SshKeyFiles" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "Queries" (
    "QueryID" INTEGER NOT NULL CONSTRAINT "PK_Queries" PRIMARY KEY AUTOINCREMENT,
    "CreatedById" TEXT NULL,
    "CreatedOn" TEXT NULL,
    "DatabaseConnectionID" INTEGER NOT NULL,
    "Description" TEXT NULL,
    "IsSimpleQuery" INTEGER NOT NULL,
    "LastEditedById" TEXT NULL,
    "LastEditedOn" TEXT NULL,
    "Name" TEXT NULL,
    "QueryDefinition" TEXT NULL,
    CONSTRAINT "FK_Queries_AspNetUsers_CreatedById" FOREIGN KEY ("CreatedById") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Queries_DatabaseConnections_DatabaseConnectionID" FOREIGN KEY ("DatabaseConnectionID") REFERENCES "DatabaseConnections" ("DatabaseConnectionID") ON DELETE CASCADE,
    CONSTRAINT "FK_Queries_AspNetUsers_LastEditedById" FOREIGN KEY ("LastEditedById") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT
);
CREATE TABLE "UserDatabaseConnections" (
    "UserDatabaseConnectionID" INTEGER NOT NULL CONSTRAINT "PK_UserDatabaseConnections" PRIMARY KEY AUTOINCREMENT,
    "ApplicationUserID" TEXT NULL,
    "CreatedById" TEXT NULL,
    "CreatedOn" TEXT NOT NULL,
    "DatabaseConnectionID" INTEGER NOT NULL,
    "InviteEmail" TEXT NULL,
    "Type" INTEGER NOT NULL,
    CONSTRAINT "FK_UserDatabaseConnections_AspNetUsers_ApplicationUserID" FOREIGN KEY ("ApplicationUserID") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_UserDatabaseConnections_AspNetUsers_CreatedById" FOREIGN KEY ("CreatedById") REFERENCES "AspNetUsers" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_UserDatabaseConnections_DatabaseConnections_DatabaseConnectionID" FOREIGN KEY ("DatabaseConnectionID") REFERENCES "DatabaseConnections" ("DatabaseConnectionID") ON DELETE CASCADE
);
CREATE TABLE "ScheduledReports" (
    "ScheduleID" INTEGER NOT NULL CONSTRAINT "PK_ScheduledReports" PRIMARY KEY,
    "DayOfMonth" INTEGER NULL,
    "DayOfWeek" INTEGER NULL,
    "FrequencyScheduled" INTEGER NOT NULL,
    "Recipients" TEXT NULL,
    "Time" TEXT NULL,
    CONSTRAINT "FK_ScheduledReports_Queries_ScheduleID" FOREIGN KEY ("ScheduleID") REFERENCES "Queries" ("QueryID") ON DELETE CASCADE
);
CREATE TABLE "Secrets" (
    "SecretID" TEXT NOT NULL CONSTRAINT "PK_Secrets" PRIMARY KEY,
    "SecretData" TEXT NULL
);
CREATE TABLE [HangFire.Schema] (
        [Version]       integer NOT NULL

);
CREATE TABLE [HangFire.Job] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [StateId]       integer,
        [StateName]     nvarchar(20) COLLATE NOCASE,
        [InvocationData] nvarchar NOT NULL COLLATE NOCASE,
        [Arguments]     nvarchar NOT NULL COLLATE NOCASE,
        [CreatedAt]     datetime NOT NULL,
        [ExpireAt]      datetime

);
CREATE TABLE [HangFire.State] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [JobId] integer NOT NULL,
        [Name]  nvarchar(20) NOT NULL COLLATE NOCASE,
        [Reason]        nvarchar(100) COLLATE NOCASE,
        [CreatedAt]     datetime NOT NULL,
        [Data]  nvarchar COLLATE NOCASE
,
    FOREIGN KEY ([JobId])
        REFERENCES [HangFire.Job]([Id])
		ON UPDATE CASCADE
        ON DELETE CASCADE
);
CREATE TABLE [HangFire.JobParameter] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [JobId] integer NOT NULL,
        [Name]  nvarchar(40) NOT NULL COLLATE NOCASE,
        [Value] nvarchar COLLATE NOCASE
,
    FOREIGN KEY ([JobId])
        REFERENCES [HangFire.Job]([Id])
		ON UPDATE CASCADE
        ON DELETE CASCADE
);
CREATE TABLE [HangFire.JobQueue] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [JobId] integer NOT NULL,
        [Queue] nvarchar(50) NOT NULL COLLATE NOCASE,
        [FetchedAt]     datetime

);
CREATE TABLE [HangFire.Server] (
        [Id]    nvarchar(100) PRIMARY KEY NOT NULL COLLATE NOCASE,
        [Data]  nvarchar COLLATE NOCASE,
        [LastHeartbeat] datetime NOT NULL

);
CREATE TABLE [HangFire.List] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [Key]   nvarchar(100) NOT NULL COLLATE NOCASE,
        [Value] nvarchar COLLATE NOCASE,
        [ExpireAt]      datetime

);
CREATE TABLE [HangFire.Set] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [Key]   nvarchar(100) NOT NULL COLLATE NOCASE,
        [Score] float NOT NULL,
        [Value] nvarchar(256) NOT NULL COLLATE NOCASE,
        [ExpireAt]      datetime

);
CREATE TABLE [HangFire.Counter] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [Key]   nvarchar(100) NOT NULL COLLATE NOCASE,
        [Value] smallint NOT NULL,
        [ExpireAt]      datetime

);
CREATE TABLE [HangFire.Hash] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [Key]   nvarchar(100) NOT NULL COLLATE NOCASE,
        [Field] nvarchar(100) NOT NULL COLLATE NOCASE,
        [Value] nvarchar COLLATE NOCASE,
        [ExpireAt]      datetime COLLATE NOCASE

);
CREATE TABLE [HangFire.AggregatedCounter] (
        [Id]    INTEGER PRIMARY KEY AUTOINCREMENT NOT NULL,
        [Key]   nvarchar(100) NOT NULL COLLATE NOCASE,
        [Value] integer NOT NULL,
        [ExpireAt]      datetime

);
CREATE UNIQUE INDEX "RoleNameIndex" ON "AspNetRoles" ("NormalizedName");
CREATE INDEX "IX_AspNetRoleClaims_RoleId" ON "AspNetRoleClaims" ("RoleId");
CREATE INDEX "EmailIndex" ON "AspNetUsers" ("NormalizedEmail");
CREATE UNIQUE INDEX "UserNameIndex" ON "AspNetUsers" ("NormalizedUserName");
CREATE INDEX "IX_AspNetUsers_OrganisationId" ON "AspNetUsers" ("OrganisationId");
CREATE INDEX "IX_AspNetUserClaims_UserId" ON "AspNetUserClaims" ("UserId");
CREATE INDEX "IX_AspNetUserLogins_UserId" ON "AspNetUserLogins" ("UserId");
CREATE INDEX "IX_AspNetUserRoles_RoleId" ON "AspNetUserRoles" ("RoleId");
CREATE INDEX "IX_DatabaseConnections_OrganisationId" ON "DatabaseConnections" ("OrganisationId");
CREATE INDEX "IX_DatabaseConnections_SshKeyFileID" ON "DatabaseConnections" ("SshKeyFileID");
CREATE INDEX "IX_OrganisationInvites_CreatedById" ON "OrganisationInvites" ("CreatedById");
CREATE INDEX "IX_Queries_CreatedById" ON "Queries" ("CreatedById");
CREATE INDEX "IX_Queries_DatabaseConnectionID" ON "Queries" ("DatabaseConnectionID");
CREATE INDEX "IX_Queries_LastEditedById" ON "Queries" ("LastEditedById");
CREATE INDEX "IX_SshKeyFiles_CreatedById" ON "SshKeyFiles" ("CreatedById");
CREATE INDEX "IX_UserDatabaseConnections_ApplicationUserID" ON "UserDatabaseConnections" ("ApplicationUserID");
CREATE INDEX "IX_UserDatabaseConnections_CreatedById" ON "UserDatabaseConnections" ("CreatedById");
CREATE INDEX "IX_UserDatabaseConnections_DatabaseConnectionID" ON "UserDatabaseConnections" ("DatabaseConnectionID");
CREATE INDEX [Job_IX_HangFire_Job_ExpireAt]
ON [HangFire.Job]
([ExpireAt] DESC);
CREATE INDEX [Job_IX_HangFire_Job_StateName]
ON [HangFire.Job]
([StateName] DESC);
CREATE INDEX [State_IX_HangFire_State_JobId]
ON [HangFire.State]
([JobId] DESC);
CREATE INDEX [JobParameter_IX_HangFire_JobParameter_JobIdAndName]
ON [HangFire.JobParameter]
([JobId] DESC, [Name] DESC);
CREATE INDEX [JobQueue_IX_HangFire_JobQueue_QueueAndFetchedAt]
ON [HangFire.JobQueue]
([Queue] DESC, [FetchedAt] DESC);
CREATE INDEX [List_IX_HangFire_List_ExpireAt]
ON [HangFire.List]
([ExpireAt] DESC);
CREATE INDEX [List_IX_HangFire_List_Key]
ON [HangFire.List]
([Key] DESC);
CREATE INDEX [Set_IX_HangFire_Set_ExpireAt]
ON [HangFire.Set]
([ExpireAt] DESC);
CREATE INDEX [Set_IX_HangFire_Set_Key]
ON [HangFire.Set]
([Key] DESC);
CREATE UNIQUE INDEX [Set_UX_HangFire_Set_KeyAndValue]
ON [HangFire.Set]
([Key] DESC, [Value] DESC);
CREATE INDEX [Counter_IX_HangFire_Counter_Key]
ON [HangFire.Counter]
([Key] DESC);
CREATE INDEX [Hash_IX_HangFire_Hash_ExpireAt]
ON [HangFire.Hash]
([ExpireAt] DESC);
CREATE INDEX [Hash_IX_HangFire_Hash_Key]
ON [HangFire.Hash]
([Key] DESC);
CREATE UNIQUE INDEX [Hash_UX_HangFire_Hash_Key_Field]
ON [HangFire.Hash]
([Key] DESC, [Field] DESC);
CREATE UNIQUE INDEX [AggregatedCounter_UX_HangFire_CounterAggregated_Key]
ON [HangFire.AggregatedCounter]
([Key] DESC);
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20170906223136_Initial Version', '2.0.0-rtm-26452');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20170915175020_Added Secrets table', '2.0.0-rtm-26452');
INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion") VALUES ('20180307104120_Added SSH Server', '2.0.1-rtm-125');
INSERT INTO "Organisations" ("OrganisationId", "CreatedOn", "NumberOfConnections", "NumberOfUsers", "OrganisationName") VALUES (1, '2019-03-01 09:00:00', 0, 0, 'Legacy Ltd');
INSERT INTO "Organisations" ("OrganisationId", "CreatedOn", "NumberOfConnections", "NumberOfUsers", "OrganisationName") VALUES (2, '2019-04-02 10:30:00', 0, 0, 'Victor''s organisation');
INSERT INTO "AspNetUsers" ("Id", "AccessFailedCount", "ConcurrencyStamp", "Discriminator", "Email", "EmailConfirmed", "LockoutEnabled", "LockoutEnd", "NormalizedEmail", "NormalizedUserName", "PasswordHash", "PhoneNumber", "PhoneNumberConfirmed", "SecurityStamp", "TwoFactorEnabled", "UserName", "CreatedOn", "FirstName", "LastName", "OrganisationId", "UserId") VALUES ('3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', 0, 'c1a5e3f7-0b2d-4c6e-8a9f-1b3d5f7a9c0e', 'ApplicationUser', 'owner@legacy.example.com', 1, 1, NULL, 'OWNER@LEGACY.EXAMPLE.COM', 'OWNER@LEGACY.EXAMPLE.COM', 'AQAAAAEAACcQAAAAEAQnZYfe8woNJCFDgt9NXFj8u8vThwRA2Bs7bz/Tkn5Hg1Z7M4RDwcO7g0ir5Y+gwA==', NULL, 0, 'LEGACYSECURITYSTAMPOWNER0000000', 0, 'owner@legacy.example.com', '2019-03-01 09:00:00', 'Olive', 'Owner', 1, NULL);
INSERT INTO "AspNetUsers" ("Id", "AccessFailedCount", "ConcurrencyStamp", "Discriminator", "Email", "EmailConfirmed", "LockoutEnabled", "LockoutEnd", "NormalizedEmail", "NormalizedUserName", "PasswordHash", "PhoneNumber", "PhoneNumberConfirmed", "SecurityStamp", "TwoFactorEnabled", "UserName", "CreatedOn", "FirstName", "LastName", "OrganisationId", "UserId") VALUES ('8d4b6f0a-2c3e-4a5b-9d7f-6e1c3a5b7d92', 0, 'f2b4d6e8-1a3c-4e5f-9b7d-0c2e4a6b8d1f', 'ApplicationUser', 'viewer@legacy.example.com', 1, 1, NULL, 'VIEWER@LEGACY.EXAMPLE.COM', 'VIEWER@LEGACY.EXAMPLE.COM', 'AQAAAAEAACcQAAAAEAQnZYfe8woNJCFDgt9NXFj8u8vThwRA2Bs7bz/Tkn5Hg1Z7M4RDwcO7g0ir5Y+gwA==', NULL, 0, 'LEGACYSECURITYSTAMPVIEWER000000', 0, 'viewer@legacy.example.com', '2019-04-02 10:30:00', 'Victor', 'Viewer', 2, NULL);
INSERT INTO "OrganisationInvites" ("OrganisationInviteId", "AcceptedOn", "CreatedById", "CreatedOn", "InviteEmail", "OrganisationId", "RejectedOn") VALUES (1, NULL, '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-05-01 08:05:00', 'colleague@legacy.example.com', 1, NULL);
INSERT INTO "SshKeyFiles" ("Id", "ContentType", "CreatedById", "CreatedOn", "Filename") VALUES (1, 'application/octet-stream', '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-03-02 11:00:00', 'bastion_rsa');
INSERT INTO "DatabaseConnections" ("DatabaseConnectionID", "CreatedOn", "DatabaseName", "Description", "Name", "OrganisationId", "Port", "Server", "SshKeyFileID", "SshPort", "SshUsername", "Type", "UseSsh", "UseSshKey", "Username", "SshServer") VALUES (1, '2019-03-01 09:05:00', 'sales', 'Sales reporting replica', 'Sales DB', 1, 3306, 'db.legacy.example.com', NULL, 22, 'tunnel', 0, 1, 0, 'reports', 'bastion.legacy.example.com');
INSERT INTO "Queries" ("QueryID", "CreatedById", "CreatedOn", "DatabaseConnectionID", "Description", "IsSimpleQuery", "LastEditedById", "LastEditedOn", "Name", "QueryDefinition") VALUES (1, '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-03-03 12:00:00', 1, NULL, 0, '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-03-04 12:00:00', 'Legacy employees', '{"Nodes":[{"Type":"Data Table","Id":"5b1c1a8e-3d4f-4f7a-9a51-0c2e7d9b11aa","Name":"employees","Top":40,"Left":40,"Table":"employees","Columns":["ID","Name"],"ColumnTypes":["int","varchar"]},{"Type":"Filter","Id":"0a1b2c3d-4e5f-4a6b-9c7d-8e9f0a1b2c3d","Name":"Filter 1","Top":120,"Left":260,"Inputs":["5b1c1a8e-3d4f-4f7a-9a51-0c2e7d9b11aa"],"FilterColumnIndex":1,"Operator":"DoesNotEqual","FilterCompareColumnIndex":"","FilterValue1":"Bob","CaseSensitive":false,"Columns":[],"ColumnTypes":[]},{"Type":"Sort","Id":"1e2d3c4b-5a69-4788-97a6-b5c4d3e2f1a0","Name":"Sort 1","Top":120,"Left":480,"Inputs":["0a1b2c3d-4e5f-4a6b-9c7d-8e9f0a1b2c3d"],"SortColumns":["Name"],"SortDirections":[true],"Columns":[],"ColumnTypes":[]}],"SelectedNodeId":"1e2d3c4b-5a69-4788-97a6-b5c4d3e2f1a0"}');
INSERT INTO "Queries" ("QueryID", "CreatedById", "CreatedOn", "DatabaseConnectionID", "Description", "IsSimpleQuery", "LastEditedById", "LastEditedOn", "Name", "QueryDefinition") VALUES (2, '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-06-01 12:00:00', 1, NULL, 1, '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-06-01 12:00:00', 'Legacy wizard count', '{"Nodes":[{"Type":"Data Table","Id":"7d6c5b4a-3928-4716-a5b4-c3d2e1f0a9b8","Name":"employees","Top":30,"Left":30,"Table":"employees","Columns":[],"ColumnTypes":[]},{"Type":"Summarize","Id":"2b3c4d5e-6f70-4182-93a4-b5c6d7e8f901","Name":"Summarize 1","Top":30,"Left":250,"Inputs":["7d6c5b4a-3928-4716-a5b4-c3d2e1f0a9b8"],"GroupByColumnIndexes":[],"GroupByFunctions":[],"AggFunctions":["1"],"AggColumnIndexes":[0],"Columns":[],"ColumnTypes":[]}],"SelectedNodeId":"2b3c4d5e-6f70-4182-93a4-b5c6d7e8f901"}');
INSERT INTO "UserDatabaseConnections" ("UserDatabaseConnectionID", "ApplicationUserID", "CreatedById", "CreatedOn", "DatabaseConnectionID", "InviteEmail", "Type") VALUES (1, '8d4b6f0a-2c3e-4a5b-9d7f-6e1c3a5b7d92', '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-04-02 10:31:00', 1, NULL, 3);
INSERT INTO "UserDatabaseConnections" ("UserDatabaseConnectionID", "ApplicationUserID", "CreatedById", "CreatedOn", "DatabaseConnectionID", "InviteEmail", "Type") VALUES (2, NULL, '3f9c2a8e-5b7d-4e1f-9a6c-2d8b4e0f1a37', '2019-05-01 08:00:00', 1, 'pending@legacy.example.com', 2);
INSERT INTO "ScheduledReports" ("ScheduleID", "DayOfMonth", "DayOfWeek", "FrequencyScheduled", "Recipients", "Time") VALUES (1, NULL, 1, 2, 'cto@example.com,cfo@example.com', '08:30:00');
INSERT INTO "Secrets" ("SecretID", "SecretData") VALUES ('DatabasePassword_1', 'HLyfHI4LSGSc/oh/8e3YSz8ezYmUWN6MA1t8I8WgmBo7o3yhwFFCpsatRvqnZVGs');
INSERT INTO "Secrets" ("SecretID", "SecretData") VALUES ('SSHPassword_1', 'eSrnn80SeDsjKfH6zsVl/egIcM2fPqIJX7dpSrFKnUI=');
INSERT INTO "Secrets" ("SecretID", "SecretData") VALUES ('SshKeyFile_1', '7J1RGWdc3ucdGES0kSqcFsjCrHDXxQGqIbPAKLlHaAtG2FHPq9i4i38gX3DKsR/Cpve3pn83aXR62KZX34+b1yVod00aKKJGTmlehXESyt6XUpxUsD7iM2Xdjml7b14n');
INSERT INTO "HangFire.Set" ("Id", "Key", "Score", "Value", "ExpireAt") VALUES (1, 'recurring-jobs', 1709541000.0, '1', NULL);
INSERT INTO "HangFire.Hash" ("Id", "Key", "Field", "Value", "ExpireAt") VALUES (1, 'recurring-job:1', 'Queue', 'default', NULL);
INSERT INTO "HangFire.Hash" ("Id", "Key", "Field", "Value", "ExpireAt") VALUES (2, 'recurring-job:1', 'Cron', '30 8 * * 1', NULL);
INSERT INTO "HangFire.Hash" ("Id", "Key", "Field", "Value", "ExpireAt") VALUES (3, 'recurring-job:1', 'TimeZoneId', 'UTC', NULL);
INSERT INTO "HangFire.Hash" ("Id", "Key", "Field", "Value", "ExpireAt") VALUES (4, 'recurring-job:1', 'Job', '{"Type":"QueryTree.Managers.IScheduledEmailManager, QueryTree, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null","Method":"BuildScheduledEmail","ParameterTypes":"[\"System.String, System.Private.CoreLib, Version=6.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e\",\"System.String, System.Private.CoreLib, Version=6.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e\",\"System.String, System.Private.CoreLib, Version=6.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e\",\"System.Int32, System.Private.CoreLib, Version=6.0.0.0, Culture=neutral, PublicKeyToken=7cec85d7bea7798e\"]","Arguments":"[\"\\\"Legacy employees\\\"\",\"\\\"https://legacy.example.com/Queries/Details/1\\\"\",\"\\\"cto@example.com,cfo@example.com\\\"\",\"1\"]"}', NULL);
INSERT INTO "HangFire.Hash" ("Id", "Key", "Field", "Value", "ExpireAt") VALUES (5, 'recurring-job:1', 'CreatedAt', '2023-05-07T10:00:00.0000000Z', NULL);
INSERT INTO "HangFire.Hash" ("Id", "Key", "Field", "Value", "ExpireAt") VALUES (6, 'recurring-job:1', 'NextExecution', '2024-03-04T08:30:00.0000000Z', NULL);
INSERT INTO "HangFire.Hash" ("Id", "Key", "Field", "Value", "ExpireAt") VALUES (7, 'recurring-job:1', 'V', '2', NULL);
COMMIT;
