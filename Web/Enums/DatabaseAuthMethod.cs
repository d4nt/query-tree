namespace QueryTree.Enums
{
    /// <summary>
    /// How QueryTree signs in to a connection's database. Stored as a number: never renumber.
    /// The API names them in lower case (<c>password</c>, <c>keypair</c>).
    /// </summary>
    public enum DatabaseAuthMethod
    {
        /// <summary>User name + password (every database type).</summary>
        Password = 0,

        /// <summary>
        /// Snowflake only: key pair authentication (a JWT signed with the user's RSA private key,
        /// optionally passphrase protected). The key and passphrase are stored through the
        /// <see cref="QueryTree.Managers.IPasswordManager"/>.
        /// </summary>
        KeyPair = 1
    }
}
