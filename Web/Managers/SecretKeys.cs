using QueryTree.Enums;

namespace QueryTree.Managers
{
    /// <summary>
    /// Names of the secrets kept in the <see cref="IPasswordManager"/>: "&lt;SecretType&gt;_&lt;id&gt;".
    /// The format is stored data (existing installs have secrets under these names), so it
    /// must not change.
    /// </summary>
    public static class SecretKeys
    {
        public static string DatabasePassword(int connectionId) => Key(SecretType.DatabasePassword, connectionId);
        public static string SshPassword(int connectionId) => Key(SecretType.SSHPassword, connectionId);
        public static string SshKeyFile(int keyFileId) => Key(SecretType.SshKeyFile, keyFileId);

        private static string Key(SecretType type, int id) => type.ToString() + "_" + id;
    }
}
