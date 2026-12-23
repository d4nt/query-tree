# Connecting Snowflake

QueryTree connects to Snowflake by **account identifier** over HTTPS (there is no server, port or
SSH tunnel to set). Choose **Snowflake** on the new database connection form and enter:

| Field | What to enter |
|---|---|
| Account identifier | the `<account>` in `https://<account>.snowflakecomputing.com`, e.g. `myorg-myaccount` (or a legacy locator such as `xy12345.us-east-2.aws`) |
| Warehouse | the virtual warehouse reports run on |
| Database, Schema | where the report tables are; tables in this schema are listed without a schema prefix, others as `SCHEMA.TABLE` |
| Role | optional: blank uses the user's default role |
| Username | the Snowflake user QueryTree signs in as |
| Authentication | **Password**, or **Key pair** (recommended for service users) |

![The new database connection form for Snowflake, with key pair sign-in](images/snowflake-connection.png)

Then click **Test connection** before saving. Give QueryTree a user and role that can only read
the report tables: QueryTree only ever reads. For example (as an administrator, with your own names):

```sql
CREATE ROLE REPORTER;
GRANT USAGE ON WAREHOUSE REPORTING_WH TO ROLE REPORTER;
GRANT USAGE ON DATABASE SALES TO ROLE REPORTER;
GRANT USAGE ON SCHEMA SALES.PUBLIC TO ROLE REPORTER;
GRANT SELECT ON ALL TABLES IN SCHEMA SALES.PUBLIC TO ROLE REPORTER;
GRANT SELECT ON ALL VIEWS IN SCHEMA SALES.PUBLIC TO ROLE REPORTER;

CREATE USER svc_reports TYPE = SERVICE DEFAULT_ROLE = REPORTER DEFAULT_WAREHOUSE = REPORTING_WH;
GRANT ROLE REPORTER TO USER svc_reports;
```

A `TYPE = SERVICE` user can't have a password: give it a [key pair](#key-pair-sign-in).

## Key pair sign-in

Snowflake is phasing out single-factor passwords for service users; key pair authentication is
what it recommends instead. Create an RSA key pair (an encrypted key is best; QueryTree stores the
passphrase as a secret too):

```sh
openssl genrsa 2048 | openssl pkcs8 -topk8 -v2 aes256 -inform PEM -out rsa_key.p8
openssl rsa -in rsa_key.p8 -pubout -out rsa_key.pub
```

Assign the public key to the Snowflake user (the key text without its `-----BEGIN/END-----` lines):

```sql
ALTER USER svc_reports SET RSA_PUBLIC_KEY = 'MIIBIjANBgkqh...';
```

On the connection form choose **Key pair**, pick `rsa_key.p8` as the **Private key file** and enter
its **Key passphrase**. The file is checked when you test or save: it must be an RSA private key in
PEM form (PKCS#8 `.p8`, encrypted PKCS#8 or PKCS#1), and the passphrase must open it.

- The key and passphrase are stored encrypted through the [password manager](password-manager.md)
  and never shown again: editing the connection keeps them unless you choose a new key file.
- Switching a connection between password and key pair asks for the new secret and forgets the old
  one.
- OAuth and other Snowflake sign-in methods aren't supported.

## Good to know

- Names are shown as Snowflake stores them: `CREATE TABLE orders` is listed as `ORDERS`.
- Tables and views of every schema the role can use are listed. Declared primary and foreign keys,
  which Snowflake doesn't enforce, are used to suggest joins.
- Text filters ignore case unless **Match case** is ticked in the visual builder.
- "Today" in relative date filters, such as *Last 7 days*, follows the user's `TIMEZONE` setting in
  Snowflake. To change it: `ALTER USER svc_reports SET TIMEZONE = 'Europe/London';`.
- **Extract** on a date or timestamp reads it as text in the user's output format (by default
  `2025-03-31` and `2025-03-31 23:30:00.000`).
- Every report, preview and row count runs on the warehouse, which uses Snowflake credits.

## Driver license

QueryTree connects with Snowflake's own .NET driver,
[Snowflake.Data](https://github.com/snowflakedb/snowflake-connector-net), which is licensed under
Apache-2.0. It is included in QueryTree's builds and Docker image; there is nothing to install.

To run QueryTree's tests on a Snowflake account, see the
[development guide](dev.md#snowflake-real-account).

The API fields are described in [JSON API](api.md) (*Connections*, Snowflake).
