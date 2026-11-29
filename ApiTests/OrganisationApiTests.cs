using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace QueryTree.ApiTests
{
    public class OrganisationApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;

        public OrganisationApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task EnsureAuthAsync()
        {
            var user = await TestingAuth.CreateUserAsync(_factory, "org-admin@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, user);
        }

        [Fact]
        public async Task Organisation_Detail_ReturnsCounts()
        {
            await EnsureAuthAsync();

            using var response = await _client.GetAsync("/api/v1/organisation");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();
            Assert.True(body.GetValue<int>("id") > 0);
            Assert.NotNull(body["name"]);
            Assert.Equal(0, body.GetValue<int>("connectionCount"));
            Assert.Equal(1, body.GetValue<int>("userCount"));
        }

        [Fact]
        public async Task Organisation_Members_IncludesCurrentUser()
        {
            await EnsureAuthAsync();

            using var response = await _client.GetAsync("/api/v1/organisation/members");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var arr = await response.Content.ReadFromJsonAsync<JsonArray>();
            Assert.Contains(arr, e =>
                ((JsonObject)e)["email"]!.GetValue<string>() == "org-admin@example.com" &&
                ((JsonObject)e)["isOrganisationAdmin"]!.GetValue<bool>());
        }

        [Fact]
        public async Task Organisation_Invite_WithDatabaseAccess_AddsMemberAndInvitedEmail()
        {
            await EnsureAuthAsync();

            // a database in our organisation
            var conn = new JsonObject
            {
                ["name"] = "Shared DB",
                ["type"] = "postgresql",
                ["server"] = "db.example.com",
                ["port"] = 5432,
                ["username"] = "u",
                ["databaseName"] = "sales",
                ["password"] = "p",
                ["useSsh"] = false
            };
            using var createConn = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(conn)
                }, _token));
            createConn.EnsureSuccessStatusCode();
            var connId = (await createConn.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            // invite a new (unregistered) email with report viewer access
            var invite = new JsonObject
            {
                ["email"] = "analyst@example.com",
                ["isOrganisationAdmin"] = false,
                ["databasePermissions"] = new JsonArray
                {
                    new JsonObject { ["databaseId"] = connId, ["accessType"] = "reportViewer" }
                }
            };
            using var put = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/organisation/invites")
                {
                    Content = JsonContent.Create(invite)
                }, _token));
            Assert.Equal(HttpStatusCode.Created, put.StatusCode);

            using var members = await _client.GetAsync("/api/v1/organisation/members");
            members.EnsureSuccessStatusCode();
            var arr = await members.Content.ReadFromJsonAsync<JsonArray>();

            var invited = (JsonObject)Assert.Single(arr, e => ((JsonObject)e)["email"]!.GetValue<string>() == "analyst@example.com");
            Assert.False(invited.GetValue<bool>("isOrganisationAdmin"));
            var perms = invited.GetValue<JsonArray>("permissions");
            Assert.Single(perms);
            Assert.Equal("ReportViewer", ((JsonObject)perms[0])["accessType"]!.GetValue<string>());
        }

        [Fact]
        public async Task Organisation_Invite_WithInvalidEmail_Returns400()
        {
            await EnsureAuthAsync();

            var invite = new JsonObject
            {
                ["email"] = "not-an-email",
                ["isOrganisationAdmin"] = true
            };
            using var response = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/organisation/invites")
                {
                    Content = JsonContent.Create(invite)
                }, _token));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var err = (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("validation", err.GetValue<string>("code"));
        }

        [Fact]
        public async Task Organisation_RemoveMember_RemovesInvitedEmail()
        {
            await EnsureAuthAsync();

            var conn = new JsonObject
            {
                ["name"] = "Shared DB",
                ["type"] = "postgresql",
                ["server"] = "db.example.com",
                ["port"] = 5432,
                ["username"] = "u",
                ["databaseName"] = "sales",
                ["password"] = "p",
                ["useSsh"] = false
            };
            using var createConn = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(conn)
                }, _token));
            createConn.EnsureSuccessStatusCode();
            var connId = (await createConn.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");

            var invite = new JsonObject
            {
                ["email"] = "leaver@example.com",
                ["isOrganisationAdmin"] = false,
                ["databasePermissions"] = new JsonArray
                {
                    new JsonObject { ["databaseId"] = connId, ["accessType"] = "reportViewer" }
                }
            };
            using (var put = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/organisation/invites")
                {
                    Content = JsonContent.Create(invite)
                }, _token)))
            {
                put.EnsureSuccessStatusCode();
            }

            // remove the invited email
            using var del = await _client.SendAsync(TestingAuth.WithToken(new HttpRequestMessage(HttpMethod.Delete, "/api/v1/organisation/members/leaver@example.com"), _token));
            Assert.Equal(HttpStatusCode.NoContent, del.StatusCode);

            using var members = await _client.GetAsync("/api/v1/organisation/members");
            members.EnsureSuccessStatusCode();
            var arr = await members.Content.ReadFromJsonAsync<JsonArray>();
            Assert.DoesNotContain(arr, e => ((JsonObject)e).GetValue<string>("email") == "leaver@example.com");
        }

        [Fact]
        public async Task Invitations_Mine_ShowsOrganisationInvite()
        {
            var admin = await TestingAuth.CreateUserAsync(_factory, "inviter@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, admin);

            var invite = new JsonObject
            {
                ["email"] = "invitee@example.com",
                ["isOrganisationAdmin"] = true
            };
            using var put = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/organisation/invites")
                {
                    Content = JsonContent.Create(invite)
                }, _token));
            Assert.Equal(HttpStatusCode.Created, put.StatusCode);

            // the invitee sees it in their invitations
            var invitee = await TestingAuth.CreateUserAsync(_factory, "invitee@example.com");
            using var inviteeClient = _factory.CreateDefaultClient();
            await TestingAuth.LoginAsync(inviteeClient, _factory, invitee);

            using var response = await inviteeClient.GetAsync("/api/v1/invitations");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonObject>();
            var orgs = body.GetValue<JsonArray>("organisations");
            var mine = Assert.Single(orgs, o => ((JsonObject)o).GetValue<string>("organisationName") != null);
            Assert.Equal("inviter@example.com", mine.GetValue<string>("invitedByEmail"));
        }
    }
}
