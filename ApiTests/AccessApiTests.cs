using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Per-connection access (Users tab), invitations received by a user, member status,
    /// organisation rename, and the builder preview endpoint's request validation.
    /// </summary>
    public class AccessApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;

        public AccessApiTests()
        {
            _factory = new QueryTreeFactory();
        }

        public void Dispose() => _factory.Dispose();

        private async Task<(HttpClient Client, string Token)> SignInAsync(string email)
        {
            var client = _factory.CreateDefaultClient();
            var user = await TestingAuth.CreateUserAsync(_factory, email);
            var token = await TestingAuth.LoginAsync(client, _factory, user);
            return (client, token);
        }

        private static async Task<int> CreateConnectionAsync(HttpClient client, string token, string name = "Sales")
        {
            using var response = await client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/connections")
                {
                    Content = JsonContent.Create(new
                    {
                        name,
                        type = "postgresql",
                        server = "db.invalid",
                        port = 5432,
                        username = "u",
                        databaseName = "d",
                        password = "p",
                        useSsh = false
                    })
                }, token));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<int>("id");
        }

        private static Task<HttpResponseMessage> Send(HttpClient client, string token, HttpMethod method, string path, object body = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (body != null) request.Content = JsonContent.Create(body);
            return client.SendAsync(TestingAuth.WithToken(request, token));
        }

        // ------------------------------------------------------------------ connection users

        [Fact]
        public async Task ConnectionUsers_GrantChangeAndRemove_ForAnUnregisteredEmail()
        {
            var (client, token) = await SignInAsync("owner@example.com");
            var id = await CreateConnectionAsync(client, token);

            using (var grant = await Send(client, token, HttpMethod.Put, $"/api/v1/connections/{id}/users", new { email = "guest@example.com", accessType = "reportViewer" }))
            {
                // A new grant reports whether the invitation email went out (no SMTP in tests).
                Assert.Equal(HttpStatusCode.OK, grant.StatusCode);
                Assert.NotNull((await grant.Content.ReadFromJsonAsync<JsonObject>())["emailSent"]);
            }

            var users = await client.GetFromJsonAsync<JsonArray>($"/api/v1/connections/{id}/users");
            var owner = users.Cast<JsonObject>().Single(u => u.GetValue<string>("email") == "owner@example.com");
            Assert.Equal("organisationAdmin", owner.GetValue<string>("role"));
            var guest = users.Cast<JsonObject>().Single(u => u.GetValue<string>("email") == "guest@example.com");
            Assert.Equal("reportViewer", guest.GetValue<string>("role"));
            Assert.Equal("pending", guest.GetValue<string>("status"));

            using (var change = await Send(client, token, HttpMethod.Put, $"/api/v1/connections/{id}/users", new { email = "guest@example.com", accessType = "reportBuilder" }))
                Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
            users = await client.GetFromJsonAsync<JsonArray>($"/api/v1/connections/{id}/users");
            Assert.Equal("reportBuilder", users.Cast<JsonObject>().Single(u => u.GetValue<string>("email") == "guest@example.com").GetValue<string>("role"));
            Assert.Single(users.Cast<JsonObject>(), u => u.GetValue<string>("email") == "guest@example.com");

            using (var remove = await Send(client, token, HttpMethod.Delete, $"/api/v1/connections/{id}/users/guest@example.com"))
                Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
            users = await client.GetFromJsonAsync<JsonArray>($"/api/v1/connections/{id}/users");
            Assert.DoesNotContain(users.Cast<JsonObject>(), u => u.GetValue<string>("email") == "guest@example.com");
        }

        [Fact]
        public async Task ConnectionUsers_RejectsInvalidInput_AndOrganisationMembers()
        {
            var (client, token) = await SignInAsync("owner2@example.com");
            var id = await CreateConnectionAsync(client, token);

            using (var badRole = await Send(client, token, HttpMethod.Put, $"/api/v1/connections/{id}/users", new { email = "x@example.com", accessType = "superuser" }))
                Assert.Equal(HttpStatusCode.BadRequest, badRole.StatusCode);
            using (var badEmail = await Send(client, token, HttpMethod.Put, $"/api/v1/connections/{id}/users", new { email = "nope", accessType = "admin" }))
                Assert.Equal(HttpStatusCode.BadRequest, badEmail.StatusCode);
            using (var self = await Send(client, token, HttpMethod.Put, $"/api/v1/connections/{id}/users", new { email = "owner2@example.com", accessType = "reportViewer" }))
                Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
        }

        [Fact]
        public async Task ConnectionUsers_AreHiddenFromOtherOrganisations()
        {
            var (ownerClient, ownerToken) = await SignInAsync("owner3@example.com");
            var id = await CreateConnectionAsync(ownerClient, ownerToken);
            var (otherClient, _) = await SignInAsync("stranger@example.com");

            using var response = await otherClient.GetAsync($"/api/v1/connections/{id}/users");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        [Fact]
        public async Task GrantedViewer_SeesTheConnection_WithViewerPermissions()
        {
            var (ownerClient, ownerToken) = await SignInAsync("owner4@example.com");
            var id = await CreateConnectionAsync(ownerClient, ownerToken, "Shared DB");
            var (viewerClient, _) = await SignInAsync("viewer@example.com");

            using (var grant = await Send(ownerClient, ownerToken, HttpMethod.Put, $"/api/v1/connections/{id}/users", new { email = "viewer@example.com", accessType = "reportViewer" }))
                Assert.Equal(HttpStatusCode.OK, grant.StatusCode);

            var detail = await viewerClient.GetFromJsonAsync<JsonObject>($"/api/v1/connections/{id}");
            var perms = detail.GetValue<JsonObject>("permissions");
            Assert.False(perms.GetValue<bool>("canModifyQuery"));
            Assert.False(perms.GetValue<bool>("canManageAccess"));

            // The viewer's account lists it as a database shared from another organisation.
            var account = await viewerClient.GetFromJsonAsync<JsonObject>("/api/v1/account");
            var shared = account.GetValue<JsonArray>("otherDatabases").Cast<JsonObject>().Single();
            Assert.Equal("reportViewer", shared.GetValue<string>("accessType"));
        }

        // ------------------------------------------------------------------ invitations

        [Fact]
        public async Task OrganisationInvite_CanBeAccepted_MovingTheUserIntoTheOrganisation()
        {
            var (aClient, aToken) = await SignInAsync("inviter@example.com");
            var (bClient, bToken) = await SignInAsync("invitee@example.com");

            using (var invite = await Send(aClient, aToken, HttpMethod.Post, "/api/v1/organisation/invites", new { email = "invitee@example.com", isOrganisationAdmin = true }))
                Assert.Equal(HttpStatusCode.Created, invite.StatusCode);

            // Pending in the inviter's member list.
            var members = await aClient.GetFromJsonAsync<JsonArray>("/api/v1/organisation/members");
            Assert.Equal("pending", members.Cast<JsonObject>().Single(m => m.GetValue<string>("email") == "invitee@example.com").GetValue<string>("status"));

            var mine = await bClient.GetFromJsonAsync<JsonObject>("/api/v1/invitations");
            var inviteId = mine.GetValue<JsonArray>("organisations").Cast<JsonObject>().Single().GetValue<int>("id");

            using (var accept = await Send(bClient, bToken, HttpMethod.Post, $"/api/v1/invitations/organisations/{inviteId}/accept"))
                Assert.Equal(HttpStatusCode.NoContent, accept.StatusCode);

            var aOrg = await aClient.GetFromJsonAsync<JsonObject>("/api/v1/session");
            var bOrg = await bClient.GetFromJsonAsync<JsonObject>("/api/v1/session");
            Assert.Equal(
                aOrg.GetValue<JsonObject>("organisation").GetValue<int>("id"),
                bOrg.GetValue<JsonObject>("organisation").GetValue<int>("id"));

            members = await aClient.GetFromJsonAsync<JsonArray>("/api/v1/organisation/members");
            Assert.Equal("active", members.Cast<JsonObject>().Single(m => m.GetValue<string>("email") == "invitee@example.com").GetValue<string>("status"));

            mine = await bClient.GetFromJsonAsync<JsonObject>("/api/v1/invitations");
            Assert.Empty(mine.GetValue<JsonArray>("organisations"));
        }

        [Fact]
        public async Task OrganisationInvite_CanBeDeclined_AndIsGoneAfterwards()
        {
            var (aClient, aToken) = await SignInAsync("inviter2@example.com");
            var (bClient, bToken) = await SignInAsync("invitee2@example.com");
            using (await Send(aClient, aToken, HttpMethod.Post, "/api/v1/organisation/invites", new { email = "invitee2@example.com", isOrganisationAdmin = true })) { }

            var inviteId = (await bClient.GetFromJsonAsync<JsonObject>("/api/v1/invitations"))
                .GetValue<JsonArray>("organisations").Cast<JsonObject>().Single().GetValue<int>("id");

            using (var decline = await Send(bClient, bToken, HttpMethod.Post, $"/api/v1/invitations/organisations/{inviteId}/decline"))
                Assert.Equal(HttpStatusCode.NoContent, decline.StatusCode);
            using (var again = await Send(bClient, bToken, HttpMethod.Post, $"/api/v1/invitations/organisations/{inviteId}/accept"))
                Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        }

        [Fact]
        public async Task OrganisationInvite_CannotBeAcceptedBySomeoneElse()
        {
            var (aClient, aToken) = await SignInAsync("inviter3@example.com");
            var (bClient, _) = await SignInAsync("invitee3@example.com");
            var (cClient, cToken) = await SignInAsync("intruder@example.com");
            using (await Send(aClient, aToken, HttpMethod.Post, "/api/v1/organisation/invites", new { email = "invitee3@example.com", isOrganisationAdmin = true })) { }
            var inviteId = (await bClient.GetFromJsonAsync<JsonObject>("/api/v1/invitations"))
                .GetValue<JsonArray>("organisations").Cast<JsonObject>().Single().GetValue<int>("id");

            using var response = await Send(cClient, cToken, HttpMethod.Post, $"/api/v1/invitations/organisations/{inviteId}/accept");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        // ------------------------------------------------------------------ organisation

        [Fact]
        public async Task Organisation_CanBeRenamed()
        {
            var (client, token) = await SignInAsync("renamer@example.com");

            using var response = await Send(client, token, HttpMethod.Put, "/api/v1/organisation", new { name = "Renamed Ltd" });

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Renamed Ltd", (await response.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("name"));
            using var blank = await Send(client, token, HttpMethod.Put, "/api/v1/organisation", new { name = " " });
            Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        }

        // ------------------------------------------------------------------ preview

        [Fact]
        public async Task Preview_ValidatesTheRequest()
        {
            var (client, token) = await SignInAsync("builder@example.com");
            var id = await CreateConnectionAsync(client, token);

            using (var empty = await Send(client, token, HttpMethod.Post, $"/api/v1/connections/{id}/preview", new { nodes = Array.Empty<object>(), nodeId = "a" }))
                Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);

            // Engine node JSON is PascalCase (JsonContent would camel-case an anonymous type).
            var nodes = JsonNode.Parse("""[{ "Id": "a", "Type": "Data Table", "Table": "orders" }]""");
            using (var unknownNode = await Send(client, token, HttpMethod.Post, $"/api/v1/connections/{id}/preview", new { nodes, nodeId = "zzz" }))
                Assert.Equal(HttpStatusCode.BadRequest, unknownNode.StatusCode);

            // The test connection points at an unreachable host: that is an upstream failure.
            using var unreachable = await Send(client, token, HttpMethod.Post, $"/api/v1/connections/{id}/preview", new { nodes, nodeId = "a" });
            Assert.Equal(HttpStatusCode.BadGateway, unreachable.StatusCode);
            var error = (await unreachable.Content.ReadFromJsonAsync<JsonObject>()).GetValue<JsonObject>("error");
            Assert.Equal("upstream_error", error.GetValue<string>("code"));
        }

        [Fact]
        public async Task Preview_IsNotAvailableToOtherOrganisations()
        {
            var (ownerClient, ownerToken) = await SignInAsync("owner5@example.com");
            var id = await CreateConnectionAsync(ownerClient, ownerToken);
            var (otherClient, otherToken) = await SignInAsync("other5@example.com");

            using var response = await Send(otherClient, otherToken, HttpMethod.Post, $"/api/v1/connections/{id}/preview",
                new { nodes = JsonNode.Parse("""[{ "Id": "a", "Type": "Data Table", "Table": "orders" }]"""), nodeId = "a" });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }
}
