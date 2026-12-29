using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using MimeKit;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// EmailSender checks the mail server's TLS certificate unless Email:AllowInvalidCertificate is set.
    /// A local TLS server presents a self-signed certificate for another host name.
    /// </summary>
    public class EmailCertificateTests
    {
        private sealed class FakeSmtpServer : IDisposable
        {
            private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
            private readonly X509Certificate2 _cert;
            private readonly Task _loop;
            public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
            public List<string> Received { get; } = new List<string>();

            public FakeSmtpServer()
            {
                using var key = RSA.Create(2048);
                var req = new CertificateRequest("CN=mail.other.example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                using var made = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
                _cert = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
                _listener.Start();
                _loop = Task.Run(Serve);
            }

            private async Task Serve()
            {
                try
                {
                    while (true)
                    {
                        using var tcp = await _listener.AcceptTcpClientAsync();
                        try { await Talk(tcp); } catch { /* a client that refuses the certificate */ }
                    }
                }
                catch { /* listener stopped */ }
            }

            private async Task Talk(TcpClient tcp)
            {
                using var ssl = new SslStream(tcp.GetStream());
                await ssl.AuthenticateAsServerAsync(_cert);
                using var r = new System.IO.StreamReader(ssl);
                using var w = new System.IO.StreamWriter(ssl) { NewLine = "\r\n", AutoFlush = true };
                await w.WriteLineAsync("220 test ESMTP");
                bool data = false;
                while (await r.ReadLineAsync() is string line)
                {
                    if (data)
                    {
                        if (line == ".") { data = false; await w.WriteLineAsync("250 queued"); }
                        continue;
                    }
                    lock (Received) Received.Add(line);
                    if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase)) await w.WriteLineAsync("250 test");
                    else if (line.StartsWith("DATA", StringComparison.OrdinalIgnoreCase)) { data = true; await w.WriteLineAsync("354 go"); }
                    else if (line.StartsWith("QUIT", StringComparison.OrdinalIgnoreCase)) { await w.WriteLineAsync("221 bye"); return; }
                    else await w.WriteLineAsync("250 ok");
                }
            }

            public void Dispose() { _listener.Stop(); }
        }

        private static EmailSender Sender(int port, bool allowInvalid) => new EmailSender(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Email:SmtpHost"] = "127.0.0.1",
                ["Email:SmtpPort"] = port.ToString(),
                ["Email:UseSSL"] = "true",
                ["Email:UseAuthentication"] = "false",
                ["Email:SenderAddress"] = "from@example.com",
                ["Email:AllowInvalidCertificate"] = allowInvalid ? "true" : "false",
            }).Build());

        [Fact]
        public void UntrustedCertificate_IsRefused_AndNothingIsSent()
        {
            using var server = new FakeSmtpServer();
            Assert.ThrowsAny<Exception>(() => Sender(server.Port, false).SendMail("to@example.com", "Hi", "<p>secret</p>"));
            lock (server.Received) Assert.Empty(server.Received);
        }

        [Fact]
        public void UntrustedCertificate_IsAccepted_WhenTheSettingAllowsIt()
        {
            using var server = new FakeSmtpServer();
            Sender(server.Port, true).SendMail("to@example.com", "Hi", "<p>hello</p>");
            lock (server.Received) Assert.Contains(server.Received, l => l.StartsWith("DATA"));
        }

        [Fact]
        public void Setting_DefaultsToValidating()
        {
            using var server = new FakeSmtpServer();
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string>
            {
                ["Email:SmtpHost"] = "127.0.0.1", ["Email:SmtpPort"] = server.Port.ToString(), ["Email:UseSSL"] = "true",
                ["Email:SenderAddress"] = "from@example.com",
            }).Build();
            Assert.ThrowsAny<Exception>(() => new EmailSender(config).SendMail("to@example.com", "Hi", "x"));
        }
    }
}
