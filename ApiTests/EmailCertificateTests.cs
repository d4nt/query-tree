using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// EmailSender checks the mail server's TLS certificate (issuer, dates, host name) unless
    /// Email:AllowInvalidCertificate is set. A local SMTP server presents the certificates, with TLS from
    /// the start (Email:UseSSL) or after STARTTLS. It offers AUTH in clear too, so a client that carried on
    /// without a valid certificate would be seen signing in. It can also leave STARTTLS out of its offer, for
    /// Email:RequireStartTls.
    /// </summary>
    public class EmailCertificateTests
    {
        private const string Host = "localhost";

        /// <summary>
        /// The tests that trust a test CA add it to the current user's root store, which on Linux is a folder
        /// in the home directory. Windows asks the user to confirm and macOS doesn't allow it.
        /// </summary>
        private sealed class LinuxTheoryAttribute : TheoryAttribute
        {
            public LinuxTheoryAttribute()
            {
                if (!OperatingSystem.IsLinux()) Skip = "Adding a trusted test CA without a prompt only works on Linux";
            }
        }

        private static X509Certificate2 SelfSigned(string hostName)
        {
            using var key = RSA.Create(2048);
            using var made = LeafRequest(hostName, key).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            return Loadable(made);
        }

        private static CertificateRequest LeafRequest(string hostName, RSA key)
        {
            var request = new CertificateRequest($"CN={hostName}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName(hostName);
            request.CertificateExtensions.Add(names.Build());
            return request;
        }

        private static X509Certificate2 Loadable(X509Certificate2 cert) =>
            X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null);

        /// <summary>A private CA, in the current user's trusted roots until disposed.</summary>
        private sealed class TrustedCa : IDisposable
        {
            private readonly X509Certificate2 _ca;

            public TrustedCa()
            {
                using var key = RSA.Create(2048);
                var request = new CertificateRequest($"CN=QueryTree test CA {Guid.NewGuid():N}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
                _ca = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(10));
                using var publicOnly = X509CertificateLoader.LoadCertificate(_ca.RawData);
                InRootStore(store => store.Add(publicOnly));
            }

            public X509Certificate2 Issue(string hostName, bool expired = false)
            {
                using var key = RSA.Create(2048);
                using var cert = LeafRequest(hostName, key).Create(_ca, DateTimeOffset.UtcNow.AddDays(-5),
                    DateTimeOffset.UtcNow.AddDays(expired ? -1 : 5), RandomNumberGenerator.GetBytes(8));
                using var withKey = cert.CopyWithPrivateKey(key);
                return Loadable(withKey);
            }

            private static void InRootStore(Action<X509Store> action)
            {
                using var store = new X509Store(StoreName.Root, StoreLocation.CurrentUser);
                store.Open(OpenFlags.ReadWrite);
                action(store);
            }

            public void Dispose()
            {
                using var publicOnly = X509CertificateLoader.LoadCertificate(_ca.RawData);
                InRootStore(store => store.Remove(publicOnly));
                _ca.Dispose();
            }
        }

        /// <summary>Serves one connection and records the commands it receives.</summary>
        private sealed class FakeSmtpServer : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly X509Certificate2 _cert;
            private readonly bool _tlsFromStart;
            private readonly bool _offerStartTls;
            private readonly Task _session;
            private readonly List<string> _received = new List<string>();

            public int Port { get; }

            public FakeSmtpServer(X509Certificate2 cert, bool tlsFromStart, bool offerStartTls = true)
            {
                _cert = cert;
                _tlsFromStart = tlsFromStart;
                _offerStartTls = offerStartTls;
                _listener.Start();
                Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
                _session = Task.Run(Serve);
            }

            /// <summary>Every command received, once the client has gone (so none can still be on its way).</summary>
            public List<string> Commands()
            {
                Assert.True(_session.Wait(TimeSpan.FromSeconds(30)), "The client didn't close its connection");
                return _received;
            }

            private async Task Serve()
            {
                try
                {
                    using var tcp = await _listener.AcceptTcpClientAsync();
                    if (_tlsFromStart) await TalkTls(tcp.GetStream(), greet: true);
                    else if (await Talk(tcp.GetStream(), greet: true, _offerStartTls)) await TalkTls(tcp.GetStream(), greet: false);
                }
                catch (Exception e) when (e is IOException || e is AuthenticationException
                    || e is System.Security.Authentication.AuthenticationException || e is SocketException || e is ObjectDisposedException)
                {
                    // The client refused the certificate and hung up, or the listener was stopped.
                }
            }

            private async Task TalkTls(Stream stream, bool greet)
            {
                using var ssl = new SslStream(stream);
                await ssl.AuthenticateAsServerAsync(_cert);
                await Talk(ssl, greet, offerStartTls: false);
            }

            /// <summary>Returns true when the client asked for STARTTLS.</summary>
            private async Task<bool> Talk(Stream stream, bool greet, bool offerStartTls)
            {
                using var reader = new StreamReader(stream, leaveOpen: true);
                using var writer = new StreamWriter(stream, leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
                if (greet) await writer.WriteLineAsync("220 test ESMTP");
                bool data = false;
                while (await reader.ReadLineAsync() is string line)
                {
                    if (data)
                    {
                        if (line == ".") { data = false; await writer.WriteLineAsync("250 queued"); }
                        continue;
                    }
                    _received.Add(line);
                    switch (line.Split(' ')[0].ToUpperInvariant())
                    {
                        case "EHLO": await writer.WriteLineAsync((offerStartTls ? "250-test\r\n250-STARTTLS" : "250-test") + "\r\n250 AUTH PLAIN"); break;
                        case "STARTTLS": await writer.WriteLineAsync("220 go ahead"); return true;
                        case "AUTH": await writer.WriteLineAsync("235 signed in"); break;
                        case "DATA": data = true; await writer.WriteLineAsync("354 go"); break;
                        case "QUIT": await writer.WriteLineAsync("221 bye"); return false;
                        default: await writer.WriteLineAsync("250 ok"); break;
                    }
                }
                return false;
            }

            public void Dispose() { _listener.Stop(); _cert.Dispose(); }
        }

        /// <summary>Sends an email with sign-in on. A null allowInvalid or requireStartTls leaves the setting out.</summary>
        private static void Send(FakeSmtpServer server, bool useSsl, bool? allowInvalid, bool? requireStartTls = null)
        {
            var settings = new Dictionary<string, string>
            {
                ["Email:SmtpHost"] = Host,
                ["Email:SmtpPort"] = server.Port.ToString(),
                ["Email:UseSSL"] = useSsl.ToString(),
                ["Email:UseAuthentication"] = "true",
                ["Email:SmtpUser"] = "user",
                ["Email:SmtpPassword"] = "secret",
                ["Email:SenderAddress"] = "from@example.com",
            };
            if (allowInvalid != null) settings["Email:AllowInvalidCertificate"] = allowInvalid.ToString();
            if (requireStartTls != null) settings["Email:RequireStartTls"] = requireStartTls.ToString();
            var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
            new EmailSender(config).SendMail("to@example.com", "Hi", "<p>hello</p>");
        }

        private static string[] Verbs(FakeSmtpServer server) =>
            server.Commands().Select(c => c.Split(' ')[0].ToUpperInvariant()).ToArray();

        private static void AssertDelivered(FakeSmtpServer server, bool useSsl, bool startTls = true)
        {
            var delivery = new[] { "EHLO", "AUTH", "MAIL", "RCPT", "DATA", "QUIT" };
            Assert.Equal(useSsl || !startTls ? delivery : new[] { "EHLO", "STARTTLS" }.Concat(delivery), Verbs(server));
        }

        /// <summary>Refused at the TLS handshake: no AUTH, no MAIL, nothing after STARTTLS.</summary>
        private static void AssertRefused(FakeSmtpServer server, bool useSsl, bool? allowInvalid = false, bool? requireStartTls = null)
        {
            Assert.Throws<SslHandshakeException>(() => Send(server, useSsl, allowInvalid, requireStartTls));
            Assert.Equal(useSsl ? Array.Empty<string>() : new[] { "EHLO", "STARTTLS" }, Verbs(server));
        }

        [LinuxTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void TrustedCertificate_ForTheHost_IsAccepted(bool useSsl)
        {
            // The CA publishes no revocation list, like many private CAs: that must not stop email.
            using var ca = new TrustedCa();
            using var server = new FakeSmtpServer(ca.Issue(Host), useSsl);
            Send(server, useSsl, allowInvalid: false);
            AssertDelivered(server, useSsl);
        }

        [LinuxTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void TrustedCertificate_ForAnotherHost_IsRefused(bool useSsl)
        {
            using var ca = new TrustedCa();
            using var server = new FakeSmtpServer(ca.Issue("mail.other.example"), useSsl);
            AssertRefused(server, useSsl);
        }

        [LinuxTheory]
        [InlineData(true)]
        [InlineData(false)]
        public void TrustedCertificate_ThatExpired_IsRefused(bool useSsl)
        {
            using var ca = new TrustedCa();
            using var server = new FakeSmtpServer(ca.Issue(Host, expired: true), useSsl);
            AssertRefused(server, useSsl);
        }

        [Theory]
        [InlineData(true, false)]
        [InlineData(false, false)]
        [InlineData(true, null)] // the setting left out: validates by default
        [InlineData(false, null)]
        public void UntrustedCertificate_IsRefused_BeforeSigningInOrSending(bool useSsl, bool? allowInvalid)
        {
            using var server = new FakeSmtpServer(SelfSigned(Host), useSsl);
            AssertRefused(server, useSsl, allowInvalid);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void InvalidCertificate_IsAccepted_WhenTheSettingAllowsIt(bool useSsl)
        {
            using var server = new FakeSmtpServer(SelfSigned("mail.other.example"), useSsl);
            Send(server, useSsl, allowInvalid: true);
            AssertDelivered(server, useSsl);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)] // accepting any certificate doesn't make a connection without one acceptable
        public void NoStartTlsOffer_IsRefused_BeforeSigningInOrSending_WhenRequired(bool allowInvalid)
        {
            using var server = new FakeSmtpServer(SelfSigned(Host), tlsFromStart: false, offerStartTls: false);
            Assert.Throws<NotSupportedException>(() => Send(server, useSsl: false, allowInvalid, requireStartTls: true));
            var verbs = Verbs(server);
            Assert.Contains("EHLO", verbs);
            Assert.DoesNotContain("AUTH", verbs);
            Assert.DoesNotContain("MAIL", verbs);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(null)] // the setting left out: off by default
        public void NoStartTlsOffer_IsDeliveredInClear_WhenNotRequired(bool? requireStartTls)
        {
            using var server = new FakeSmtpServer(SelfSigned(Host), tlsFromStart: false, offerStartTls: false);
            Send(server, useSsl: false, allowInvalid: false, requireStartTls);
            AssertDelivered(server, useSsl: false, startTls: false);
        }

        [Theory]
        [InlineData(true)] // UseSSL wins: TLS from the start, and STARTTLS isn't asked for
        [InlineData(false)]
        public void RequiringStartTls_StillDelivers_OverTls(bool useSsl)
        {
            using var server = new FakeSmtpServer(SelfSigned(Host), useSsl);
            Send(server, useSsl, allowInvalid: true, requireStartTls: true);
            AssertDelivered(server, useSsl);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RequiringStartTls_StillChecksTheCertificate(bool useSsl)
        {
            using var server = new FakeSmtpServer(SelfSigned(Host), useSsl);
            AssertRefused(server, useSsl, allowInvalid: false, requireStartTls: true);
        }
    }
}
