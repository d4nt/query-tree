using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using QueryTree.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace QueryTree.Managers
{
    public interface IPasswordManager
    {
        void SetSecret(string entityId, string value);
        void DeleteSecret(string entityId);
        string GetSecret(string entityId);
    }

    public class PasswordManager : IPasswordManager
    {
		private ApplicationDbContext _db;
		private IWebHostEnvironment _env;
        private IOptions<PasswordsConfiguration> _config;
        private readonly ILogger<PasswordManager> _logger;

		public PasswordManager(
            ApplicationDbContext dbContext,
            IWebHostEnvironment environment,
            IOptions<PasswordsConfiguration> config,
            ILogger<PasswordManager> logger = null
        )
        {
            _db = dbContext;
            _env = environment;
            _config = config;
            _logger = logger;
        }

        private byte[] GetRandomBytes(int len)
        {
            var rnd = RandomNumberGenerator.Create();
            var bytes = new byte[len];
            rnd.GetBytes(bytes);
            return bytes;
        }

        // Secret blob formats (first 4 bytes are a little-endian version tag):
        //   v1 (0x01): AES-GCM (AEAD) - 00 00 00 01 || nonce(12) || ciphertext || tag(16)
        //   legacy:    unversioned AES-CBC - iv(16) || ciphertext (no authentication)
        // The 4-byte tag makes it vanishingly unlikely (2^-32) that a legacy blob's
        // random IV is misread as the v1 marker. New keys are 256-bit; existing
        // 128-bit key files still work (AES-GCM accepts 128/192/256-bit keys).
        private const byte FormatVersion1 = 0x01;
        private const int GcmNonceSize = 12;
        private const int GcmTagSize = 16;

        private string Encrypt(string val)
        {
            byte[] key = GetKey();
            byte[] nonce = GetRandomBytes(GcmNonceSize);
            byte[] plaintext = Encoding.UTF8.GetBytes(val);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[GcmTagSize];

            using (var aes = new AesGcm(key, GcmTagSize))
            {
                aes.Encrypt(nonce, plaintext, ciphertext, tag);
            }

            var result = new byte[4 + nonce.Length + ciphertext.Length + tag.Length];
            result[0] = FormatVersion1;
            Buffer.BlockCopy(nonce, 0, result, 4, nonce.Length);
            Buffer.BlockCopy(ciphertext, 0, result, 4 + nonce.Length, ciphertext.Length);
            Buffer.BlockCopy(tag, 0, result, 4 + nonce.Length + ciphertext.Length, tag.Length);

            return Convert.ToBase64String(result);
        }

        private string Decrypt(string val)
        {
            byte[] key = GetKey();
            var fullCipher = Convert.FromBase64String(val);

            if (fullCipher.Length > 4 && fullCipher[0] == FormatVersion1)
            {
                int nonceEnd = 4 + GcmNonceSize;
                int tagStart = fullCipher.Length - GcmTagSize;
                if (tagStart <= nonceEnd)
                    throw new System.Security.Cryptography.CryptographicException("Malformed secret blob.");

                byte[] nonce = fullCipher[4..nonceEnd];
                byte[] tag = fullCipher[tagStart..];
                byte[] ciphertext = fullCipher[nonceEnd..tagStart];
                byte[] plaintext = new byte[ciphertext.Length];

                using (var aes = new AesGcm(key, GcmTagSize))
                {
                    aes.Decrypt(nonce, ciphertext, tag, plaintext);
                }

                return Encoding.UTF8.GetString(plaintext);
            }

            // Legacy format: AES-CBC, iv(16) || ciphertext, no authentication tag.
            if (fullCipher.Length <= 16)
                throw new System.Security.Cryptography.CryptographicException("Malformed secret blob.");

            var iv = new byte[16];
            var cipher = new byte[fullCipher.Length - 16];

            Buffer.BlockCopy(fullCipher, 0, iv, 0, iv.Length);
            Buffer.BlockCopy(fullCipher, iv.Length, cipher, 0, cipher.Length);
            
            using (var aes = Aes.Create())
            {
                aes.Key = key;
                aes.IV = iv;

                using (var decryptor = aes.CreateDecryptor(aes.Key, aes.IV))
                {
                    using (var msDecrypt = new MemoryStream(cipher))
                    {
                        using (var csDecrypt = new CryptoStream(msDecrypt, decryptor, CryptoStreamMode.Read))
                        {
                            using (var srDecrypt = new StreamReader(csDecrypt))
                            {
                                return srDecrypt.ReadToEnd();
                            }
                        }
                    }
                }
            }
        }

        private byte[] GetKey()
        {
			var keyFilePath = Path.IsPathRooted(_config.Value.Keyfile) ?
                _config.Value.Keyfile :
                Path.Combine(_env.ContentRootPath, _config.Value.Keyfile);

            if (!File.Exists(keyFilePath))
            {
                try
                {
                    // New key files are 256-bit. (Existing 128-bit files remain usable: AES-GCM
                    // accepts 128/192/256-bit keys, so no key migration is required.)
                    var key = GetRandomBytes(32);
                    using (var keyFile = CreateOwnerOnlyFile(keyFilePath))
                    {
                        keyFile.Write(key, 0, key.Length);
                    }
                    return key;
                }
                catch (IOException) when (File.Exists(keyFilePath))
                {
                    // Another request created it first: use that one.
                }
            }

            WarnIfReadableByOthers(keyFilePath);
            return File.ReadAllBytes(keyFilePath);
        }

        /// <summary>
        /// Creates a new file that only its owner can read or write (mode 0600) on Linux and
        /// macOS. Fails if the file already exists, so an existing key is never overwritten.
        /// On Windows the file takes the folder's permissions (see docs/security.md).
        /// </summary>
        internal static FileStream CreateOwnerOnlyFile(string path)
        {
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }
            return new FileStream(path, options);
        }

        // Paths already checked by WarnIfReadableByOthers (once per process, not on every secret).
        private static readonly ConcurrentDictionary<string, bool> _checkedKeyFiles = new();

        /// <summary>
        /// Logs a warning (once per process) when an existing key file can be read by users other
        /// than its owner. The file isn't changed: it may be shared deliberately (e.g. a
        /// read-only mount on several servers), so tightening it is left to the administrator.
        /// </summary>
        private void WarnIfReadableByOthers(string keyFilePath)
        {
            if (OperatingSystem.IsWindows() || !_checkedKeyFiles.TryAdd(keyFilePath, true))
                return;

            try
            {
                var mode = File.GetUnixFileMode(keyFilePath);
                const UnixFileMode others = UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                    UnixFileMode.OtherRead | UnixFileMode.OtherWrite;
                if ((mode & others) != 0)
                {
                    _logger?.LogWarning(
                        "The key file {KeyFile} can be read or written by other users. Restrict it to the account QueryTree runs as (chmod 600).",
                        keyFilePath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Can't stat it: reading it will report the real problem.
            }
        }

        public void SetSecret(string entityId, string secret)
        {
            var dbSecret = _db.Secrets.FirstOrDefault(s => s.SecretID == entityId);
            if (dbSecret == null)
            {
                dbSecret = new Secret()
                {
                    SecretID = entityId
                };

                _db.Secrets.Add(dbSecret);
            }

            dbSecret.SecretData = Encrypt(secret);

            _db.SaveChanges();
        }

        public void DeleteSecret(string entityId)
        {
            _db.Secrets.RemoveWhere(s => s.SecretID == entityId);
            // Saved straight away, like SetSecret (callers don't always save afterwards).
            _db.SaveChanges();
        }

        public string GetSecret(string entityId)
        {
			var dbSecret = _db.Secrets.FirstOrDefault(s => s.SecretID == entityId);
            if (dbSecret != null) 
            {
                return Decrypt(dbSecret.SecretData);
            }

            return null;
        }
    }
}