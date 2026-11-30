using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using QueryTree.Enums;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The access rules and emails that live in DatabaseAccessManager, InvitationManager,
    /// OrganisationInviteManager and AccountEmails, seen through the endpoints that share them.
    /// </summary>
    public class AccessManagementApiTests : IDisposable
    {
        private QueryTreeFactory _factory;
        private HttpClient _client;
        private string _token;
        private ApplicationUser _me;

        public AccessManagementApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        /// <summary>Restarts the app with a mail server that refuses every message.</summary>
        private void UseFailingMail()
        {
            _factory.Dispose();
            _factory = new QueryTreeFactory(b => b.ConfigureTestServices(s => s.AddSingleton<IEmailSender, FailingEmailSender>()));
            _client = _factory.CreateDefaultClient();
        }

        private async Task SignInAsync(string email = "manager@example.com")
        {
            _me = await TestingAuth.CreateUserAsync(_factory, email);
            _token = await TestingAuth.LoginAsync(_client, _factory, _me);
        }

        private int AddDatabase(int organisationId, string name = "db") => _factory.WithDb(db =>
        {
            var c = new DatabaseConnection
            {
                OrganisationId = organisationId, Name = name, Type = DatabaseType.PostgreSQL,
                Server = "db.invalid", Port = 5432, Username = "u", DatabaseName = name, CreatedOn = DateTime.UtcNow
            };
            db.DatabaseConnections.Add(c);
            db.SaveChanges();
            return c.DatabaseConnectionID;
        });

        private void AddOrganisationInvite(int organisationId, string email, ApplicationUser from) => _factory.WithDb(db =>
        {
            db.OrganisationInvites.Add(new OrganisationInvite
            {
                OrganisationId = organisationId, InviteEmail = email, CreatedOn = DateTime.UtcNow,
                CreatedBy = db.ApplicationUsers.Find(from.Id)
            });
            return 0;
        });

        private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object body = null) =>
            _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(method, path) { Content = body == null ? null : JsonContent.Create(body) }, _token));

        [Fact]
        public async Task MailFailures_AreReportedButNeverUndoTheChange()
        {
            UseFailingMail();
            await SignInAsync();
            int db = AddDatabase(_me.OrganisationId);

            using var invite = await SendAsync(HttpMethod.Post, "/api/v1/organisation/invites", new { email = "new@example.com", isOrganisationAdmin = true });
            Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
            Assert.False((await invite.Content.ReadFromJsonAsync<JsonObject>()).GetValue<bool>("emailSent"));

            using var grant = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{db}/users", new { email = "viewer@example.com", accessType = "reportViewer" });
            Assert.Equal(HttpStatusCode.OK, grant.StatusCode);
            Assert.False((await grant.Content.ReadFromJsonAsync<JsonObject>()).GetValue<bool>("emailSent"));
            Assert.Equal(1, _factory.WithDb(d => d.UserDatabaseConnections.Count(uc => uc.InviteEmail == "viewer@example.com")));

            // Asked for explicitly, a confirmation email that can't be sent is an error...
            _factory.WithDb(d => { d.ApplicationUsers.Find(_me.Id).EmailConfirmed = false; return 0; });
            using var confirm = await SendAsync(HttpMethod.Post, "/api/v1/account/confirmation-email");
            Assert.Equal(HttpStatusCode.InternalServerError, confirm.StatusCode);

            // ...but registration still succeeds without one.
            var anonymous = _factory.CreateDefaultClient();
            using var antiforgery = await anonymous.GetAsync("/api/v1/antiforgery");
            string token = (await antiforgery.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("token");
            string cookie = antiforgery.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0];
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
            {
                Content = JsonContent.Create(new { firstName = "A", lastName = "B", organisationName = "Org", email = "fresh@example.com", password = TestingAuth.Password })
            };
            request.Headers.Add("X-XSRF-TOKEN", token);
            request.Headers.Add("Cookie", cookie);
            using var register = await anonymous.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, register.StatusCode);
        }

        [Fact]
        public async Task GrantingAccess_FindsTheAccountWhateverTheCase_AndAChangeOfRoleSendsNoInvite()
        {
            await SignInAsync();
            var other = await TestingAuth.CreateUserAsync(_factory, "other@example.com");
            int db = AddDatabase(_me.OrganisationId);

            using (var grant = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{db}/users", new { email = "Other@Example.COM", accessType = "reportViewer" }))
                Assert.Equal(HttpStatusCode.OK, grant.StatusCode);
            using (var change = await SendAsync(HttpMethod.Put, $"/api/v1/connections/{db}/users", new { email = "other@example.com", accessType = "reportBuilder" }))
                Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);

            var rows = _factory.WithDb(d => d.UserDatabaseConnections.Where(uc => uc.DatabaseConnectionID == db).ToList());
            var row = Assert.Single(rows);
            Assert.Equal(other.Id, row.ApplicationUserID);
            Assert.Null(row.InviteEmail);
            Assert.Equal(UserDatabaseTypes.ReportBuilder, row.Type);

            // The organisation-invite route links registered accounts the same way.
            int second = AddDatabase(_me.OrganisationId, "second");
            using (var invite = await SendAsync(HttpMethod.Post, "/api/v1/organisation/invites", new
            {
                email = "OTHER@example.com", isOrganisationAdmin = false,
                databasePermissions = new[] { new { databaseId = second, accessType = "reportViewer" } }
            }))
                Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
            Assert.Equal(other.Id, _factory.WithDb(d => d.UserDatabaseConnections.Single(uc => uc.DatabaseConnectionID == second).ApplicationUserID));
        }

        [Fact]
        public async Task Invite_SomeoneAlreadyInTheTeam_IsRefusedWhateverTheCase()
        {
            await SignInAsync();
            using var invite = await SendAsync(HttpMethod.Post, "/api/v1/organisation/invites", new { email = "x@example.com", isOrganisationAdmin = true });
            var colleague = await TestingAuth.CreateUserAsync(_factory, "colleague@example.com");
            _factory.WithDb(d => { d.ApplicationUsers.Find(colleague.Id).OrganisationId = _me.OrganisationId; return 0; });

            using var again = await SendAsync(HttpMethod.Post, "/api/v1/organisation/invites", new { email = "Colleague@example.com", isOrganisationAdmin = true });
            Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
            var error = (await again.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.True(error.GetValue<JsonObject>("details").ContainsKey("email"));
        }

        [Fact]
        public async Task InvitingAnOrganisationAdminTwice_KeepsOnePendingInvitation()
        {
            await SignInAsync();
            for (int i = 0; i < 2; i++)
            {
                using var invite = await SendAsync(HttpMethod.Post, "/api/v1/organisation/invites", new { email = i == 0 ? "twice@example.com" : "Twice@example.com", isOrganisationAdmin = true });
                Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
            }
            Assert.Equal(1, _factory.WithDb(d => d.OrganisationInvites.Count(oi => oi.InviteEmail == "twice@example.com")));
        }

        [Fact]
        public async Task RemoveMember_RefusesYourOwnEmail()
        {
            await SignInAsync();
            using var remove = await SendAsync(HttpMethod.Delete, "/api/v1/organisation/members/" + Uri.EscapeDataString(_me.Email!.ToUpperInvariant()));

            Assert.Equal(HttpStatusCode.BadRequest, remove.StatusCode);
            Assert.Equal(_me.OrganisationId, _factory.WithDb(d => d.ApplicationUsers.Find(_me.Id).OrganisationId));
        }

        [Fact]
        public async Task RemoveMember_SomeoneWithNoLinkToTheOrganisation_Is404_AndAMemberGetsTheirOwnOrganisation()
        {
            await SignInAsync();
            await TestingAuth.CreateUserAsync(_factory, "stranger@example.com");
            var colleague = await TestingAuth.CreateUserAsync(_factory, "colleague@example.com");
            _factory.WithDb(d => { d.ApplicationUsers.Find(colleague.Id).OrganisationId = _me.OrganisationId; return 0; });

            using (var stranger = await SendAsync(HttpMethod.Delete, "/api/v1/organisation/members/stranger%40example.com"))
                Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);

            using (var remove = await SendAsync(HttpMethod.Delete, "/api/v1/organisation/members/COLLEAGUE%40example.com"))
                Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
            int newOrg = _factory.WithDb(d => d.ApplicationUsers.Find(colleague.Id).OrganisationId);
            Assert.NotEqual(_me.OrganisationId, newOrg);
            Assert.True(_factory.WithDb(d => d.Organisations.Any(o => o.OrganisationId == newOrg)));
        }

        [Fact]
        public async Task MyInvitations_ListEachOrganisationOnce_WithItsNameAndInviter()
        {
            await SignInAsync("invitee@example.com");
            var alpha = await TestingAuth.CreateUserAsync(_factory, "alpha@example.com");
            var beta = await TestingAuth.CreateUserAsync(_factory, "beta@example.com");
            AddOrganisationInvite(alpha.OrganisationId, "invitee@example.com", alpha);
            AddOrganisationInvite(alpha.OrganisationId, "INVITEE@example.com", alpha);
            AddOrganisationInvite(beta.OrganisationId, "invitee@example.com", beta);
            AddOrganisationInvite(beta.OrganisationId, "someone-else@example.com", beta);

            var mine = await _client.GetFromJsonAsync<JsonObject>("/api/v1/invitations");
            var organisations = mine.GetValue<JsonArray>("organisations").Select(o => o!.AsObject()).ToList();

            Assert.Equal(2, organisations.Count);
            Assert.Contains(organisations, o => o.GetValue<string>("organisationName") == "alpha Org" && o.GetValue<string>("invitedByEmail") == "alpha@example.com");
            Assert.Contains(organisations, o => o.GetValue<string>("organisationName") == "beta Org" && o.GetValue<string>("invitedByEmail") == "beta@example.com");
        }
    }
}
