
using QueryTree.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace QueryTree.Managers
{
    public static class SSHProxyManager
    {
        private static void Initialize()
        {
            lock (_lock)
            {
                if (_proxies == null)
                {
                    _proxies = new List<SSHProxy>();
                }
            }
        }

        private static object _lock = new object();

        private static List<SSHProxy> _proxies = null;

        private static void UseProxy(SSHProxy proxy, Action<SSHProxy> action)
        {
            try
            {
                action(proxy);
            }
            catch
            {
                throw;
            }
            finally
            {
                proxy.EndUse();
            }
        }

        internal static bool TryAcquireExistingProxy(string server, int port, string sshServer, int sshPort, SshProxyCredentials credentials, string trustedHostKeyFingerprint, out SSHProxy proxy)
        {
            proxy = null;
            Initialize();

            for (int i = 0; i < 4; i++)
            {
                // Only pick candidates under the global lock. RequestUse can wait for a tunnel that is
                // still connecting, so it runs outside the lock: one slow SSH host must not block
                // lookups for other tunnels.
                List<SSHProxy> validProxies;
                lock (_lock)
                {
                    validProxies = _proxies.Where(p => p.Matches(server, port, sshServer, sshPort, credentials, trustedHostKeyFingerprint)).ToList();
                }

                foreach (var validProxy in validProxies)
                {
                    if (validProxy.RequestUse())
                    {
                        proxy = validProxy;
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Registers a tunnel without starting it (tests).</summary>
        internal static void AddProxyForTest(SSHProxy proxy)
        {
            Initialize();
            lock (_lock) { _proxies.Add(proxy); }
        }

        public static bool TryUseProxy(IPasswordManager passwordManager, DatabaseConnection connection, Action<SSHProxy> action, out string error)
        {
            SshProxyCredentials credentials = new SshProxyCredentials(passwordManager, connection);
            return TryUseProxy(connection.Server, connection.Port, connection.SshServer, connection.SshPort.GetValueOrDefault(22), credentials, connection.SshHostKeyFingerprint, action, out error);
        }

        /// <summary>
        /// Runs <paramref name="action"/> through a tunnel to <paramref name="server"/>:<paramref name="port"/>
        /// via the SSH server, reusing an open one when it matches. The SSH server must present
        /// the key <paramref name="trustedHostKeyFingerprint"/> names; when that is null, any key
        /// is accepted (trust on first use) and <see cref="SSHProxy.HostKeyFingerprint"/> tells
        /// the action which one, for the caller to record.
        /// </summary>
        public static bool TryUseProxy(string server, int port, string sshServer, int sshPort, SshProxyCredentials credentials, string trustedHostKeyFingerprint, Action<SSHProxy> action, out string error)
        {
            return TryUseProxy(server, port, sshServer, sshPort, credentials, trustedHostKeyFingerprint, action, out error, out _);
        }

        /// <summary>
        /// As above; <paramref name="presentedHostKeyFingerprint"/> is the host key the SSH server
        /// presented (null when the key exchange didn't get that far), also when it was refused.
        /// </summary>
        public static bool TryUseProxy(string server, int port, string sshServer, int sshPort, SshProxyCredentials credentials, string trustedHostKeyFingerprint, Action<SSHProxy> action, out string error, out string presentedHostKeyFingerprint)
        {
            error = null;
            presentedHostKeyFingerprint = null;

            Initialize();

            SSHProxy proxy = null;

            if (TryAcquireExistingProxy(server, port, sshServer, sshPort, credentials, trustedHostKeyFingerprint, out proxy))
            {
                presentedHostKeyFingerprint = proxy.PresentedHostKeyFingerprint;
                UseProxy(proxy, action);
                return true;
            }
            else 
            {
                proxy = new SSHProxy(server, port, sshServer, sshPort, credentials, trustedHostKeyFingerprint);

                lock (_lock)
                {
                    _proxies.Add(proxy);
                }

                Task.Run(() => proxy.Run());
                proxy.WaitUntilStarted();
                presentedHostKeyFingerprint = proxy.PresentedHostKeyFingerprint;

                if (proxy.RequestUse())
                {
                    UseProxy(proxy, action);
                    return true;
                }
                else
                {
                    error = proxy.Error;
                    return false;
                }
            }
        }

        public static void RemoveProxy(SSHProxy proxy)
        {
            Initialize();
            lock (_lock)
            {
                _proxies.Remove(proxy);
            }
        }
    }
}
