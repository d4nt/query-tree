using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QueryTree.Api;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// ASP.NET Core data protection keys (DataProtection:KeysFolder): two app instances that share
    /// the keys folder (and, like load-balanced servers, the database and key file) accept each
    /// other's sign-in cookies, anti-forgery tokens and password-reset tokens; a restarted instance
    /// keeps accepting them; instances with their own folders don't.
    /// </summary>
    public class DataProtectionApiTests : IDisposable
    {
        private readonly string _shared;
        private readonly List<QueryTreeFactory> _factories = new();

        public DataProtectionApiTests()
        {
            _shared = Path.Combine(Path.GetTempPath(), "querytree_api_tests", "dp_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_shared);
        }

        public void Dispose()
        {
            foreach (var factory in _factories) factory.Dispose();
            try { Directory.Delete(_shared, recursive: true); } catch { /* best effort */ }
        }

        private string SharedKeysFolder => Path.Combine(_shared, "keys");

        /// <summary>An instance on the shared database and key file, with the given keys folder.</summary>
        private QueryTreeFactory Instance(string keysFolder)
        {
            var factory = new QueryTreeFactory(b =>
            {
                b.UseSetting("ConnectionStrings:DefaultConnection", $"Filename={Path.Combine(_shared, "shared.db")};");
                b.UseSetting("Passwords:Keyfile", Path.Combine(_shared, "shared.key"));
                b.UseSetting(HostConfiguration.DataProtectionKeysFolderKey, keysFolder);
            });
            _factories.Add(factory);
            return factory;
        }

        private static string CookieHeader(HttpClient client) => client.DefaultRequestHeaders.GetValues("Cookie").Single();

        private static HttpClient ClientWithCookies(QueryTreeFactory factory, string cookieHeader)
        {
            var client = factory.CreateDefaultClient();
            client.DefaultRequestHeaders.Add("Cookie", cookieHeader);
            return client;
        }

        private static HttpRequestMessage UpdateProfile(string token, string firstName)
            => TestingAuth.WithToken(new HttpRequestMessage(HttpMethod.Put, "/api/v1/account")
            {
                Content = JsonContent.Create(new { firstName, lastName = "User" })
            }, token);

        [Fact]
        public async Task SignInCookieAndAntiforgeryToken_FromOneInstance_AreAcceptedByASecondSharingTheKeysFolder()
        {
            var first = Instance(SharedKeysFolder);
            var second = Instance(SharedKeysFolder);
            var user = await TestingAuth.CreateUserAsync(first, "shared-keys@example.com");

            var firstClient = first.CreateDefaultClient();
            string token = await TestingAuth.LoginAsync(firstClient, first, user);

            // The cookies and token were issued by the first instance; the second has never seen them.
            using var secondClient = ClientWithCookies(second, CookieHeader(firstClient));
            using (var session = await secondClient.GetAsync("/api/v1/session"))
            {
                Assert.Equal(HttpStatusCode.OK, session.StatusCode);
            }
            using (var update = await secondClient.SendAsync(UpdateProfile(token, "Second")))
            {
                Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            }

            // Both instances wrote to (or read from) the one key ring in the shared folder.
            Assert.NotEmpty(Directory.GetFiles(SharedKeysFolder, "key-*.xml"));
        }

        [Fact]
        public async Task SignInCookie_IsStillAccepted_AfterTheInstanceIsReplaced()
        {
            // Recreating a container: the old instance goes away, a new one starts on the same volume.
            var first = Instance(SharedKeysFolder);
            var user = await TestingAuth.CreateUserAsync(first, "restart@example.com");
            var firstClient = first.CreateDefaultClient();
            string token = await TestingAuth.LoginAsync(firstClient, first, user);
            string cookies = CookieHeader(firstClient);
            first.Dispose();
            _factories.Remove(first);

            var replacement = Instance(SharedKeysFolder);
            using var client = ClientWithCookies(replacement, cookies);
            using (var session = await client.GetAsync("/api/v1/session"))
            {
                Assert.Equal(HttpStatusCode.OK, session.StatusCode);
            }
            using (var update = await client.SendAsync(UpdateProfile(token, "Replaced")))
            {
                Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            }
        }

        [Fact]
        public async Task PasswordResetToken_FromOneInstance_IsAcceptedByASecondSharingTheKeysFolder()
        {
            var first = Instance(SharedKeysFolder);
            var second = Instance(SharedKeysFolder);
            var user = await TestingAuth.CreateUserAsync(first, "reset-shared@example.com");

            string code;
            using (var scope = first.Services.CreateScope())
            {
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                code = await users.GeneratePasswordResetTokenAsync(await users.FindByIdAsync(user.Id));
            }

            var client = second.CreateDefaultClient();
            using var af = await client.GetAsync("/api/v1/antiforgery");
            string afToken = (await af.Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonObject>()).GetValue<string>("token");
            string afCookie = af.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0];

            var reset = TestingAuth.WithToken(new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/reset-password")
            {
                Content = JsonContent.Create(new { email = user.Email, code, password = "N3w-Passw0rd!" })
            }, afToken);
            reset.Headers.Add("Cookie", afCookie);
            using var response = await client.SendAsync(reset);

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        [Fact]
        public async Task SignInCookie_IsRejected_ByAnInstanceWithItsOwnKeys()
        {
            // The control for the tests above: same database, different keys folders.
            var first = Instance(Path.Combine(_shared, "keys-a"));
            var second = Instance(Path.Combine(_shared, "keys-b"));
            var user = await TestingAuth.CreateUserAsync(first, "own-keys@example.com");
            var firstClient = first.CreateDefaultClient();
            await TestingAuth.LoginAsync(firstClient, first, user);

            using var secondClient = ClientWithCookies(second, CookieHeader(firstClient));
            using var session = await secondClient.GetAsync("/api/v1/session");

            Assert.Equal(HttpStatusCode.Unauthorized, session.StatusCode);
        }

        [Fact]
        public void ApplicationName_IsFixed()
        {
            var factory = Instance(SharedKeysFolder);

            var options = factory.Services.GetRequiredService<IOptions<DataProtectionOptions>>().Value;
            Assert.Equal(HostConfiguration.DataProtectionApplicationName, options.ApplicationDiscriminator);
        }

        [Fact]
        public async Task KeysFolder_IsCreatedOwnerOnly()
        {
            string folder = Path.Combine(_shared, "new", "keys");
            var factory = Instance(folder);
            var user = await TestingAuth.CreateUserAsync(factory, "new-folder@example.com");
            await TestingAuth.LoginAsync(factory.CreateDefaultClient(), factory, user);

            Assert.True(Directory.Exists(folder));
            Assert.NotEmpty(Directory.GetFiles(folder, "key-*.xml"));
            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                    File.GetUnixFileMode(folder));
            }
        }

        [Fact]
        public void KeysFolder_RelativePath_IsResolvedAgainstTheContentRoot_AndUnsetMeansTheDefault()
        {
            string root = Path.Combine(_shared, "contentroot");
            IConfiguration With(string value) => new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string> { [HostConfiguration.DataProtectionKeysFolderKey] = value })
                .Build();

            Assert.Equal(Path.Combine(root, "dp-keys"), HostConfiguration.DataProtectionKeysFolder(With("dp-keys"), root));
            Assert.Equal(Path.Combine(_shared, "abs"), HostConfiguration.DataProtectionKeysFolder(With(Path.Combine(_shared, "abs")), root));
            Assert.Null(HostConfiguration.DataProtectionKeysFolder(With(""), root));
            Assert.Null(HostConfiguration.DataProtectionKeysFolder(With(null), root));
        }
    }
}
