using Renci.SshNet;
using Renci.SshNet.Common;
using System;
using System.Net.Sockets;
using System.Threading;

namespace QueryTree.Managers
{
    public class SSHProxy
    {
        public readonly string ProxyServer = "127.0.0.1";

        public readonly string Server;

        public readonly int Port;

        public readonly string SshServer;

        public readonly int SshPort;

        public int ProxyPort { get; private set; }

        public string Error { get; set; }

        /// <summary>The host key fingerprint the connection trusts (null: trust on first use).</summary>
        public readonly string TrustedHostKeyFingerprint;

        /// <summary>
        /// The fingerprint of the host key the SSH server presented and this tunnel accepted
        /// (null until connected, or when the key was refused). Callers record it on a
        /// connection that had no trusted fingerprint yet.
        /// </summary>
        public string HostKeyFingerprint { get; private set; }

        /// <summary>
        /// The fingerprint of the host key the SSH server last presented, accepted or not (null
        /// until the key exchange got that far). "Test connection" shows it for the user to confirm.
        /// </summary>
        public string PresentedHostKeyFingerprint { get; private set; }

        public SSHProxy(string server, int port, string sshServer, int sshPort, SshProxyCredentials sshCredentials, string trustedHostKeyFingerprint = null)
        {
            this.Server = server;
            this.Port = port;
            this.SshServer = sshServer;
            this.SshPort = sshPort;
            this.SshCredentials = sshCredentials;
            this.TrustedHostKeyFingerprint = string.IsNullOrWhiteSpace(trustedHostKeyFingerprint) ? null : trustedHostKeyFingerprint.Trim();

            _lastUsed = DateTime.Now;
        }

        /// <summary>
        /// Whether this tunnel may serve a request for <paramref name="server"/>:<paramref name="port"/>
        /// through <paramref name="sshServer"/>:<paramref name="sshPort"/> signed in with
        /// <paramref name="credentials"/>. The SSH host and credentials count: a tunnel opened by
        /// one user's password or key is never reused for a different (possibly wrong) one.
        /// A request that trusts a host key (<paramref name="trustedHostKeyFingerprint"/>) only
        /// reuses a tunnel whose server presented that key; a request with nothing trusted yet
        /// may reuse any tunnel (and records the key that tunnel accepted).
        /// </summary>
        public bool Matches(string server, int port, string sshServer, int sshPort, SshProxyCredentials credentials, string trustedHostKeyFingerprint = null)
        {
            return string.Equals(Server, server, StringComparison.OrdinalIgnoreCase)
                && Port == port
                && string.Equals(SshServer, sshServer, StringComparison.OrdinalIgnoreCase)
                && SshPort == sshPort
                && SshCredentials != null && credentials != null
                && SshCredentials.Identity == credentials.Identity
                && (string.IsNullOrWhiteSpace(trustedHostKeyFingerprint)
                    || string.Equals(HostKeyFingerprint, trustedHostKeyFingerprint.Trim(), StringComparison.Ordinal));
        }


        public bool RequestUse()
        {
            bool result = false;

            if (_startedWaitEvent != null)
                _startedWaitEvent.WaitOne();

            lock (_usageLock)
            {
                if (_isRunning)
                {
                    _numCurrentUsers++;
                    result = true;
                    _lastUsed = DateTime.Now;
                }
            }

            return result;
        }

        public void EndUse()
        {
            lock (_usageLock)
            {
                if (_numCurrentUsers > 0)
                    _numCurrentUsers--;
            }
        }

        public void WaitUntilStarted()
        {
            lock(_usageLock)
            {
                if (_isStarted)
                    return;
            }
            if (_startedWaitEvent != null)
                _startedWaitEvent.WaitOne();
        }

        private SshClient GetSshClient()
        {
            var client = SshCredentials.UseSshKey
                ? new SshClient(SshServer, SshPort, SshCredentials.Username, SshCredentials.PrivateKeyFile)
                : new SshClient(SshServer, SshPort, SshCredentials.Username, SshCredentials.Password);
            client.HostKeyReceived += OnHostKeyReceived;
            return client;
        }

        /// <summary>
        /// Trust on first use: accept the server's key when nothing is trusted yet, otherwise only
        /// the trusted one. Runs before authentication, so a refused server never sees the
        /// password or key signature. Also runs on re-keying, where the key accepted at connect
        /// time is the one to match.
        /// </summary>
        private void OnHostKeyReceived(object sender, HostKeyEventArgs e)
        {
            e.CanTrust = AcceptHostKey(e.HostKey);
        }

        /// <summary>The host key decision for this tunnel (internal so tests can drive it without an SSH server).</summary>
        internal bool AcceptHostKey(byte[] hostKey)
        {
            string presented = hostKey == null || hostKey.Length == 0 ? null : SshHostKeyTrust.Fingerprint(hostKey);
            PresentedHostKeyFingerprint = presented;
            var decision = SshHostKeyTrust.Decide(TrustedHostKeyFingerprint ?? HostKeyFingerprint, presented);
            if (decision.Trusted)
            {
                HostKeyFingerprint = presented;
                _hostKeyError = null;
            }
            else
            {
                _hostKeyError = decision.Error;
            }
            return decision.Trusted;
        }

        /// <summary>Why the server's host key was refused (null when it wasn't).</summary>
        internal string HostKeyError => _hostKeyError;

        public void Run()
        {
            try
            {
                using (var sshClient = GetSshClient())
                {
                    bool ended = false;
                    try
                    {
                        sshClient.Connect();

                        int triesLeft = Retries;
                        bool success = false;
                        do
                        {

                            ProxyPort = GetPort();
                            triesLeft--;
                            try
                            {
                                using (var forwardedPortLocal = new ForwardedPortLocal(ProxyServer, (uint)ProxyPort, this.Server, (uint)Port))
                                {
                                    sshClient.AddForwardedPort(forwardedPortLocal);
                                    try
                                    {
                                        forwardedPortLocal.Start();

                                        // proxy has started
                                        lock (_usageLock)
                                        {
                                            _isStarted = true;
                                            _isRunning = true;
                                            _numCurrentUsers = 0;
                                        }

                                        // signal started
                                        _startedWaitEvent.Set();

                                        // keep alive while running is set to true
                                        while (_isRunning)
                                        {
                                            Thread.Sleep(PollInterval);

                                            lock (_usageLock)
                                            {
                                                TimeSpan timeSinceLastUsed = DateTime.Now - _lastUsed;
                                                // if it's under the min lifetime let it stay alive
                                                // if its other the timeout, kill it regardless
                                                // if its in between check if anybody is using it.
                                                if (sshClient.IsConnected == false)
                                                    _isRunning = false;
                                                else if (timeSinceLastUsed < MinAliveTime)
                                                    _isRunning = true;
                                                else if (Timeout <= timeSinceLastUsed)
                                                    _isRunning = false;
                                                else
                                                    _isRunning = _numCurrentUsers > 0;

                                                if (_isRunning == false)
                                                    ended = true;
                                            }
                                        }
                                    }
                                    catch
                                    {
                                        throw;
                                    }
                                    finally
                                    {
                                        lock (_usageLock)
                                        {
                                            _isRunning = false;
                                        }
                                        if (forwardedPortLocal != null && forwardedPortLocal.IsStarted)
                                        {
                                            forwardedPortLocal.Stop();
                                        }
                                    }
                                }
                            }
                            catch (SocketException e)
                            {
                                if (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
                                    success = false;
                                else
                                    Error = e.Message;
                            }
                        } while (success == false && triesLeft > 0 && ended == false);
                    }
                    catch (SocketException e)
                    {
                        switch (e.SocketErrorCode)
                        {
                            case SocketError.TimedOut: Error = "Connection timed out."; break;
                            case SocketError.AccessDenied: Error = "Access denied."; break;
                            case SocketError.HostNotFound: Error = string.Format("Host='{0}' could not be found.", Server); break;
                            default: Error = e.Message; break;
                        }
                    }
                    catch (SshException e)
                    {
                        if (e.Message == "User cannot be authenticated." || e.Message == "No suitable authentication method found to complete authentication.")
                        {
                            Error = string.Format("Access denied for user='{0}'.", SshCredentials.Username);
                        }
                        else
                        {
                            Error = e.Message;
                        }
                    }
                    catch (Exception e)
                    {
                        //Elmah.ErrorSignal.FromCurrentContext().Raise(e);
                        Error = "An unexpected error occurred: " + e;
                    }
                    finally
                    {
                        if (sshClient != null && sshClient.IsConnected)
                        {
                            sshClient.Disconnect();
                        }
                    }
                }
            }
            catch
            {
               
                Error = "An unexpected error occurred.";
            }
            finally
            {
                // A refused host key surfaces as a generic key exchange failure: say why.
                if (_hostKeyError != null)
                    Error = _hostKeyError;

                // signal started
                _startedWaitEvent.Set();
                SSHProxyManager.RemoveProxy(this);
            }
        }

        // The tunnel is a listening port on 127.0.0.1 with no credentials of its own, so it stays
        // open only briefly after its last use (see docs/security.md, SSH tunnel local ports).
        private static TimeSpan PollInterval = new TimeSpan(0, 0, 5);
        private static TimeSpan MinAliveTime = new TimeSpan(0, 0, 30);
        private static TimeSpan Timeout = new TimeSpan(0, 10, 0);

        private const int Retries = 10;

        private static object _portLock = new object();

        private static int _nextLocalPort = 10102;

        private static int GetPort()
        {
            int result;
            lock (_portLock)
            {
                result = _nextLocalPort;
                if (_nextLocalPort < 11102)
                    _nextLocalPort++;
                else
                    _nextLocalPort = 10102;
            }
            return result;
        }

        private object _usageLock = new object();

        private int _numCurrentUsers = 0;
        private DateTime _lastUsed;

        private bool _isRunning = false;
        private bool _isStarted = false;

        private ManualResetEvent _startedWaitEvent = new ManualResetEvent(false);

        private readonly SshProxyCredentials SshCredentials;

        private string _hostKeyError;
    }
}
