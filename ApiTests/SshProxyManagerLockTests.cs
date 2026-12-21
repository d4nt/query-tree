using System;
using System.Threading;
using System.Threading.Tasks;
using QueryTree.Managers;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// A tunnel that is still connecting must not block lookups for other tunnels
    /// (task ssh-proxy-lock-during-connect). No SSH server needed: a tunnel that was never
    /// started never signals "started", so <see cref="SSHProxy.RequestUse"/> waits on it.
    /// </summary>
    public class SshProxyManagerLockTests
    {
        [Fact]
        public async Task SlowStartingTunnel_DoesNotBlockLookupForAnotherTunnel()
        {
            var host = "slow-" + Guid.NewGuid().ToString("N");
            var other = "other-" + Guid.NewGuid().ToString("N");
            var credentials = new SshProxyCredentials(null, "tunnel", "pw");

            SSHProxyManager.AddProxyForTest(new SSHProxy(host, 5432, "bastion", 22, credentials));

            var slow = Task.Run(() => SSHProxyManager.TryAcquireExistingProxy(host, 5432, "bastion", 22, credentials, null, out _));
            await Task.Delay(300);
            Assert.False(slow.IsCompleted); // really is waiting for the tunnel to start

            var lookup = Task.Run(() => SSHProxyManager.TryAcquireExistingProxy(other, 5432, "bastion", 22, credentials, null, out _));
            var finished = await Task.WhenAny(lookup, Task.Delay(TimeSpan.FromSeconds(5)));

            Assert.Same(lookup, finished);
            Assert.False(await lookup);
        }
    }
}
