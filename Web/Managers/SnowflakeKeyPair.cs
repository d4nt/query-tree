using System;
using System.Security.Cryptography;

namespace QueryTree.Managers
{
    /// <summary>
    /// The private key (PEM) and optional passphrase a Snowflake connection signs in with (key
    /// pair authentication: the driver signs a JWT with the key). Both are secrets: they live in
    /// the <see cref="IPasswordManager"/> (<see cref="SecretKeys.SnowflakePrivateKey"/>,
    /// <see cref="SecretKeys.SnowflakePrivateKeyPassphrase"/>) and <see cref="ToString"/> never
    /// prints them.
    /// </summary>
    public sealed class SnowflakeKeyPair
    {
        /// <summary>The longest PEM accepted (an 8192-bit encrypted RSA key is about 6.5 KB).</summary>
        public const int MaxPemLength = 16 * 1024;

        private const string Pkcs8Label = "PRIVATE KEY";
        private const string EncryptedPkcs8Label = "ENCRYPTED PRIVATE KEY";
        private const string Pkcs1Label = "RSA PRIVATE KEY";

        public SnowflakeKeyPair(string privateKey, string passphrase)
        {
            PrivateKey = privateKey;
            Passphrase = string.IsNullOrEmpty(passphrase) ? null : passphrase;
        }

        /// <summary>The RSA private key, PEM encoded (PKCS#8, encrypted PKCS#8 or PKCS#1).</summary>
        public string PrivateKey { get; }

        /// <summary>The passphrase of an encrypted key; null for an unencrypted one.</summary>
        public string Passphrase { get; }

        public override string ToString() => "SnowflakeKeyPair(***)";

        /// <summary>The key pair stored for connection <paramref name="connectionId"/> (its parts may be null if missing).</summary>
        public static SnowflakeKeyPair Load(IPasswordManager passwords, int connectionId) => new(
            passwords.GetSecret(SecretKeys.SnowflakePrivateKey(connectionId)),
            passwords.GetSecret(SecretKeys.SnowflakePrivateKeyPassphrase(connectionId)));

        /// <summary>Stores the key pair for connection <paramref name="connectionId"/> (no passphrase: any stored one is removed).</summary>
        public void Save(IPasswordManager passwords, int connectionId)
        {
            passwords.SetSecret(SecretKeys.SnowflakePrivateKey(connectionId), PrivateKey);
            if (Passphrase != null)
                passwords.SetSecret(SecretKeys.SnowflakePrivateKeyPassphrase(connectionId), Passphrase);
            else
                passwords.DeleteSecret(SecretKeys.SnowflakePrivateKeyPassphrase(connectionId));
        }

        /// <summary>Removes the key pair stored for connection <paramref name="connectionId"/>, if any.</summary>
        public static void Delete(IPasswordManager passwords, int connectionId)
        {
            passwords.DeleteSecret(SecretKeys.SnowflakePrivateKey(connectionId));
            passwords.DeleteSecret(SecretKeys.SnowflakePrivateKeyPassphrase(connectionId));
        }

        /// <summary>
        /// Checks a private key as uploaded (the text of a <c>.p8</c> / <c>.pem</c> file) and the
        /// passphrase given with it: it must be one RSA private key in PEM form (Snowflake key pair
        /// authentication uses RSA), unencrypted (PKCS#8 or PKCS#1) or encrypted PKCS#8, and an
        /// encrypted key must open with the passphrase. On success <paramref name="keyPair"/> holds
        /// just the PEM block (line endings normalised, text around it dropped) and the passphrase
        /// only if the key is encrypted. On failure <paramref name="field"/> names the request
        /// field at fault (<c>privateKey</c> or <c>privateKeyPassphrase</c>) and
        /// <paramref name="message"/> says why, without quoting either.
        /// </summary>
        public static bool TryParse(string privateKey, string passphrase, out SnowflakeKeyPair keyPair, out string field, out string message)
        {
            keyPair = null;
            field = "privateKey";
            message = null;

            if (string.IsNullOrWhiteSpace(privateKey))
            {
                message = "privateKey is required for key pair authentication.";
                return false;
            }
            if (privateKey.Length > MaxPemLength)
            {
                message = $"privateKey may be at most {MaxPemLength} characters.";
                return false;
            }

            string text = privateKey.Replace("\r\n", "\n").Replace('\r', '\n');
            if (text.Contains("Proc-Type:", StringComparison.Ordinal))
            {
                // A legacy OpenSSL-encrypted PKCS#1 key (PEM headers): neither .NET nor the driver read it.
                message = "This encrypted key format isn't supported: convert the key to encrypted PKCS#8 (openssl pkcs8 -topk8 -v2 aes256).";
                return false;
            }
            if (!PemEncoding.TryFind(text, out PemFields fields))
            {
                message = "privateKey is not a PEM private key (a .p8 file that starts with -----BEGIN PRIVATE KEY----- or -----BEGIN ENCRYPTED PRIVATE KEY-----).";
                return false;
            }

            string label = text[fields.Label].ToString();
            string pem = text[fields.Location].ToString();
            using var rsa = RSA.Create();
            switch (label)
            {
                case EncryptedPkcs8Label:
                    if (string.IsNullOrEmpty(passphrase))
                    {
                        field = "privateKeyPassphrase";
                        message = "privateKeyPassphrase is required: the private key is encrypted.";
                        return false;
                    }
                    try
                    {
                        rsa.ImportFromEncryptedPem(pem, passphrase);
                    }
                    catch (Exception e) when (e is CryptographicException or ArgumentException)
                    {
                        field = "privateKeyPassphrase";
                        message = "The passphrase doesn't open the private key, or the key isn't an RSA key.";
                        return false;
                    }
                    keyPair = new SnowflakeKeyPair(pem + "\n", passphrase);
                    return true;

                case Pkcs8Label:
                case Pkcs1Label:
                    try
                    {
                        rsa.ImportFromPem(pem);
                    }
                    catch (Exception e) when (e is CryptographicException or ArgumentException)
                    {
                        message = "privateKey is not an RSA private key (Snowflake key pair authentication uses RSA).";
                        return false;
                    }
                    // Unencrypted: a passphrase sent along has nothing to open and isn't kept.
                    keyPair = new SnowflakeKeyPair(pem + "\n", null);
                    return true;

                default:
                    message = label.Contains("PUBLIC", StringComparison.Ordinal)
                        ? "privateKey is a public key: upload the private key (the public key is the one assigned to the Snowflake user)."
                        : "privateKey is not an RSA private key in PEM form (PKCS#8, as Snowflake's key pair guide generates).";
                    return false;
            }
        }
    }
}
