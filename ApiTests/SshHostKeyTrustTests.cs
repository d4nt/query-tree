using System.Text;
using QueryTree.Managers;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Trust on first use for SSH host keys (decision ssh-host-key-trust): the pure decision in
    /// <see cref="SshHostKeyTrust"/> and the way an <see cref="SSHProxy"/> tunnel applies it,
    /// without an SSH server. The live bastion case is in RealDatabaseMatrixApiTests.
    /// </summary>
    public class SshHostKeyTrustTests
    {
        private static readonly byte[] KeyA = Encoding.ASCII.GetBytes("host key A");
        private static readonly byte[] KeyB = Encoding.ASCII.GetBytes("host key B");

        [Fact]
        public void Fingerprint_IsOpenSshSha256_WithoutPadding()
        {
            // SHA-256("abc") = ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0= (FIPS 180-2 test vector)
            Assert.Equal("SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0", SshHostKeyTrust.Fingerprint(Encoding.ASCII.GetBytes("abc")));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("  ")]
        public void FirstUse_TrustsThePresentedKey_AndAsksToRecordIt(string trusted)
        {
            var decision = SshHostKeyTrust.Decide(trusted, "SHA256:abc");
            Assert.True(decision.Trusted);
            Assert.True(decision.FirstUse);
            Assert.Null(decision.Error);
        }

        [Fact]
        public void SameKey_IsTrusted()
        {
            var decision = SshHostKeyTrust.Decide("SHA256:abc", "SHA256:abc");
            Assert.True(decision.Trusted);
            Assert.False(decision.FirstUse);
            Assert.Null(decision.Error);
        }

        [Fact]
        public void DifferentKey_IsRefused_WithAMessageNamingBoth()
        {
            var decision = SshHostKeyTrust.Decide("SHA256:trusted", "SHA256:presented");
            Assert.False(decision.Trusted);
            Assert.False(decision.FirstUse);
            Assert.Contains("host key has changed", decision.Error);
            Assert.Contains("SHA256:trusted", decision.Error);
            Assert.Contains("SHA256:presented", decision.Error);
            Assert.Contains("reset the trusted host key", decision.Error);
        }

        [Fact]
        public void FingerprintComparison_IsCaseSensitive()
        {
            // base64 is case-sensitive: a fingerprint differing only in case is another key
            Assert.False(SshHostKeyTrust.Decide("SHA256:Abc", "SHA256:abc").Trusted);
        }

        [Fact]
        public void NoKeyPresented_IsRefused()
        {
            Assert.False(SshHostKeyTrust.Decide(null, null).Trusted);
            Assert.False(SshHostKeyTrust.Decide("SHA256:abc", "").Trusted);
        }

        [Fact]
        public void Status_SaysHowThePresentedKeyRelatesToTheTrustedOne()
        {
            Assert.Null(SshHostKeyTrust.Status("SHA256:abc", null));
            Assert.Equal(QueryTree.Enums.SshHostKeyStatus.New, SshHostKeyTrust.Status(null, "SHA256:abc"));
            Assert.Equal(QueryTree.Enums.SshHostKeyStatus.New, SshHostKeyTrust.Status(" ", "SHA256:abc"));
            Assert.Equal(QueryTree.Enums.SshHostKeyStatus.Trusted, SshHostKeyTrust.Status("SHA256:abc ", "SHA256:abc"));
            Assert.Equal(QueryTree.Enums.SshHostKeyStatus.Changed, SshHostKeyTrust.Status("SHA256:Abc", "SHA256:abc"));
        }

        [Fact]
        public void IsFingerprint_AcceptsOnlyWhatFingerprintMakes()
        {
            Assert.True(SshHostKeyTrust.IsFingerprint(SshHostKeyTrust.Fingerprint(KeyA)));
            Assert.True(SshHostKeyTrust.IsFingerprint("SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0"));
            Assert.False(SshHostKeyTrust.IsFingerprint(null));
            Assert.False(SshHostKeyTrust.IsFingerprint("SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0=")); // padded
            Assert.False(SshHostKeyTrust.IsFingerprint("sha256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0"));
            Assert.False(SshHostKeyTrust.IsFingerprint("SHA256:ungWv48Bz+pBQUDeXa4iI7ADYaOWF3qctBD/YfIAFa0\n"));
            Assert.False(SshHostKeyTrust.IsFingerprint("MD5:16:27:ac:a5:76:28:2d:36:63:1b:56:4d:eb:df:a6:48"));
        }

        // ------------------------------------------------------------------ the tunnel

        private static SSHProxy Tunnel(string trusted) =>
            new("db", 5432, "bastion", 22, new SshProxyCredentials(null, "tunnel", "pw"), trusted);

        [Fact]
        public void Tunnel_WithNothingTrusted_AcceptsAndRecordsTheKey_ThenHoldsItOnRekey()
        {
            var tunnel = Tunnel(null);
            Assert.Null(tunnel.PresentedHostKeyFingerprint);
            Assert.True(tunnel.AcceptHostKey(KeyA));
            Assert.Equal(SshHostKeyTrust.Fingerprint(KeyA), tunnel.HostKeyFingerprint);
            Assert.Equal(SshHostKeyTrust.Fingerprint(KeyA), tunnel.PresentedHostKeyFingerprint);
            Assert.Null(tunnel.HostKeyError);

            // a re-key in the same session must present the key accepted at connect time
            Assert.True(tunnel.AcceptHostKey(KeyA));
            Assert.False(tunnel.AcceptHostKey(KeyB));
            Assert.Equal(SshHostKeyTrust.Fingerprint(KeyA), tunnel.HostKeyFingerprint);
        }

        [Fact]
        public void Tunnel_WithATrustedKey_AcceptsOnlyThatKey()
        {
            string a = SshHostKeyTrust.Fingerprint(KeyA);

            var same = Tunnel(a);
            Assert.True(same.AcceptHostKey(KeyA));
            Assert.Equal(a, same.HostKeyFingerprint);

            var changed = Tunnel(a);
            Assert.False(changed.AcceptHostKey(KeyB));
            Assert.Null(changed.HostKeyFingerprint);
            // "Test connection" still reports the refused key, for the user to confirm.
            Assert.Equal(SshHostKeyTrust.Fingerprint(KeyB), changed.PresentedHostKeyFingerprint);
            Assert.Contains(a, changed.HostKeyError);
            Assert.Contains(SshHostKeyTrust.Fingerprint(KeyB), changed.HostKeyError);
        }

        [Fact]
        public void Tunnel_IsOnlyReused_ByRequestsTrustingTheKeyItAccepted()
        {
            var credentials = new SshProxyCredentials(null, "tunnel", "pw");
            string a = SshHostKeyTrust.Fingerprint(KeyA), b = SshHostKeyTrust.Fingerprint(KeyB);

            var tunnel = Tunnel(null);
            // not connected yet: a request that trusts a key can't know which key it will get
            Assert.False(tunnel.Matches("db", 5432, "bastion", 22, credentials, a));
            Assert.True(tunnel.Matches("db", 5432, "bastion", 22, credentials, null));

            tunnel.AcceptHostKey(KeyA);
            Assert.True(tunnel.Matches("db", 5432, "bastion", 22, credentials, a));
            Assert.False(tunnel.Matches("db", 5432, "bastion", 22, credentials, b));
            // nothing trusted yet (first use or after a reset): reuses it and records key A
            Assert.True(tunnel.Matches("db", 5432, "bastion", 22, credentials, null));
        }
    }
}
