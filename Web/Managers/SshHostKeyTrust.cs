using System;
using System.Security.Cryptography;

namespace QueryTree.Managers
{
    /// <summary>
    /// Trust on first use for SSH host keys (decision <c>ssh-host-key-trust</c>): a connection with
    /// no trusted fingerprint accepts the key its SSH server presents, and the caller records it;
    /// once a fingerprint is trusted, only a server presenting that same key is accepted.
    /// Pure, so it can be tested without an SSH server (<see cref="SSHProxy"/> calls it from
    /// <c>SshClient.HostKeyReceived</c>).
    /// </summary>
    public static class SshHostKeyTrust
    {
        public const string Sha256Prefix = "SHA256:";

        /// <summary>
        /// The OpenSSH-style SHA-256 fingerprint of a raw host key blob: <c>SHA256:</c> followed by
        /// the unpadded base64 of its hash, as <c>ssh-keygen -lf</c> prints it.
        /// </summary>
        public static string Fingerprint(byte[] hostKey)
        {
            ArgumentNullException.ThrowIfNull(hostKey);
            return Sha256Prefix + Convert.ToBase64String(SHA256.HashData(hostKey)).TrimEnd('=');
        }

        /// <summary>
        /// Whether to trust a server presenting <paramref name="presented"/> when the connection
        /// trusts <paramref name="trusted"/> (null or blank: nothing trusted yet). Returns the
        /// decision and, when refused, the error to show the user.
        /// </summary>
        public static HostKeyDecision Decide(string trusted, string presented)
        {
            if (string.IsNullOrWhiteSpace(presented))
                return new HostKeyDecision(false, false, "The SSH server did not present a host key.");

            if (string.IsNullOrWhiteSpace(trusted))
                return new HostKeyDecision(true, true, null);

            if (string.Equals(trusted.Trim(), presented, StringComparison.Ordinal))
                return new HostKeyDecision(true, false, null);

            return new HostKeyDecision(false, false, MismatchMessage(trusted.Trim(), presented));
        }

        public static string MismatchMessage(string trusted, string presented) =>
            $"The SSH server's host key has changed: it presented {presented} but this connection trusts {trusted}. " +
            "Someone may be intercepting the connection, or the server's key was replaced. " +
            "If you expected the change, reset the trusted host key on the connection page and connect again.";
    }

    /// <param name="Trusted">Whether the key may be used.</param>
    /// <param name="FirstUse">True when nothing was trusted yet, so the caller should record the presented key.</param>
    /// <param name="Error">Why the key was refused (null when trusted).</param>
    public sealed record HostKeyDecision(bool Trusted, bool FirstUse, string Error);
}
