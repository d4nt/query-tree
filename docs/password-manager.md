# Building a password manager

QueryTree has to store the passwords for the databases and SSH servers it connects to. All of
them go through one small .NET interface, `IPasswordManager`, so you can keep them in an
external secret store (Azure Key Vault, AWS Secrets Manager, HashiCorp Vault, …) instead of in
QueryTree's database.

## What it stores

Each secret has a name and a string value:

| Name | Value |
|---|---|
| `DatabasePassword_<connection id>` | the password for a database connection |
| `SSHPassword_<connection id>` | the SSH password for a connection that uses an SSH tunnel |
| `SshKeyFile_<key file id>` | an uploaded SSH private key file (Base64) |
| `SnowflakePrivateKey_<connection id>` | the RSA private key (PEM text) of a Snowflake connection that signs in with a key pair |
| `SnowflakePrivateKeyPassphrase_<connection id>` | the passphrase of that key, when it is encrypted |

The names are stored data: existing installations have secrets saved under them, so keep the
names exactly as they are (see `Web/Managers/SecretKeys.cs`).

## The built-in password manager

The default implementation (`Web/Managers/PasswordManager.cs`) encrypts each secret with
**AES-GCM** (256-bit key) and stores it in the `Secrets` table of QueryTree's own database. The
key is read from the file named by `Passwords:Keyfile` (default `querytree.key`), and the file is
created the first time a secret is saved (on Linux and macOS, readable by its owner only; see
[Security settings](security.md#stored-secrets)). Secrets written by older versions (AES-CBC) can still be
read.

- **Back up the key file** with the database. Without it, stored passwords can't be decrypted,
  and every connection's password has to be entered again.
- In a load-balanced setup, give every server **the same key file**, for example by creating one
  and pointing `Passwords:Keyfile` at a copy on each server.

## Writing your own

The interface is in `Web/Managers/PasswordManager.cs`:

```csharp
public interface IPasswordManager
{
    void SetSecret(string entityId, string value);
    void DeleteSecret(string entityId);
    string GetSecret(string entityId);   // null when there is no such secret
}
```

1. Write a class that implements it against your secret store. `GetSecret` should return `null`
   for a name it doesn't know.
2. Register it in place of the built-in one in `Web/Program.cs`:

   ```csharp
   builder.Services.AddTransient<IPasswordManager, MyVaultPasswordManager>();
   ```

   Constructor parameters (configuration, logging, your SDK clients) come from dependency
   injection as usual.
3. Build and deploy QueryTree with your change.

Swapping the implementation means changing `Program.cs`: there's no setting that loads a password
manager from another assembly. A modified QueryTree is covered by the
[LGPL v3](https://www.gnu.org/licenses/lgpl-3.0.html), so if you distribute it, you must make
your changes to QueryTree's source available.

Existing secrets don't move to a new password manager by themselves. Either copy them across
(read each one with the old implementation and write it with the new one), or enter the
connection passwords again after switching.
