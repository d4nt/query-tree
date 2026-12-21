namespace QueryTree.Enums
{
    /// <summary>
    /// How the host key an SSH server presented during "Test connection" relates to the key the
    /// connection trusts. The API names them in lower case (<c>new</c>, <c>trusted</c>, <c>changed</c>).
    /// </summary>
    public enum SshHostKeyStatus
    {
        /// <summary>Nothing trusted yet (a new connection, a new SSH server, or after a reset): confirm it to trust it.</summary>
        New = 0,

        /// <summary>The key the connection trusts (or the fingerprint the request confirmed).</summary>
        Trusted = 1,

        /// <summary>Another key than the trusted one: the tunnel was refused.</summary>
        Changed = 2
    }
}
