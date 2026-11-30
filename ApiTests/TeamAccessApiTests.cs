using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using QueryTree.Enums;
using QueryTree.Models;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// PUT /api/v1/organisation/members/{email} may only change access to the caller's own
    /// organisation's databases, for people connected to that organisation.
    /// </summary>
    public class TeamAccessApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory;
        private readonly HttpClient _client;
        private string _token;
        private ApplicationUser _me;

        public TeamAccessApiTests()
        {
            _factory = new QueryTreeFactory();
            _client = _factory.CreateDefaultClient();
        }

        public void Dispose() => _factory.Dispose();

        private async Task SignInAsync()
        {
            _me = await TestingAuth.CreateUserAsync(_factory, "owner@example.com");
            _token = await TestingAuth.LoginAsync(_client, _factory, _me);
        }

        private int AddDatabase(int organisationId, string name) => _factory.WithDb(db =>
        {
            var c = new DatabaseConnection
            {
                OrganisationId = organisationId,
                Name = name,
                Type = DatabaseType.PostgreSQL,
                Server = "db.example.com",
                Port = 5432,
                Username = "u",
                DatabaseName = name,
                CreatedOn = DateTime.UtcNow
            };
            db.DatabaseConnections.Add(c);
            db.SaveChanges();
            return c.DatabaseConnectionID;
        });

        private void Grant(ApplicationUser user, int databaseId, UserDatabaseTypes type) => _factory.WithDb(db =>
        {
            db.UserDatabaseConnections.Add(new UserDatabaseConnection
            {
                ApplicationUserID = user.Id,
                DatabaseConnectionID = databaseId,
                Type = type,
                CreatedOn = DateTime.UtcNow
            });
            return 0;
        });

        private UserDatabaseTypes?[] AccessOf(ApplicationUser user, int databaseId) => _factory.WithDb(db =>
            db.UserDatabaseConnections
                .Where(uc => uc.ApplicationUserID == user.Id && uc.DatabaseConnectionID == databaseId)
                .Select(uc => (UserDatabaseTypes?)uc.Type)
                .ToArray());

        private Task<HttpResponseMessage> UpdateMemberAsync(string email, JsonObject body) =>
            _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Put, "/api/v1/organisation/members/" + Uri.EscapeDataString(email))
                {
                    Content = JsonContent.Create(body)
                }, _token));

        private static JsonObject Permissions(params (int DatabaseId, string Access)[] permissions) => new()
        {
            ["email"] = "ignored@example.com",
            ["isOrganisationAdmin"] = false,
            ["databasePermissions"] = new JsonArray(permissions
                .Select(p => (JsonNode)new JsonObject { ["databaseId"] = p.DatabaseId, ["accessType"] = p.Access })
                .ToArray())
        };

        [Fact]
        public async Task UpdateMember_SomeoneOutsideTheOrganisation_Returns404AndGrantsNothing()
        {
            await SignInAsync();
            var stranger = await TestingAuth.CreateUserAsync(_factory, "stranger@example.com");
            var victim = await TestingAuth.CreateUserAsync(_factory, "victim@example.com");
            int victimDb = AddDatabase(victim.OrganisationId, "victim-db");
            int myDb = AddDatabase(_me.OrganisationId, "my-db");

            using var response = await UpdateMemberAsync(stranger.Email, Permissions((victimDb, "admin"), (myDb, "admin")));

            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Empty(AccessOf(stranger, victimDb));
            Assert.Empty(AccessOf(stranger, myDb));
        }

        [Fact]
        public async Task UpdateMember_AnotherOrganisationsDatabase_Returns400AndChangesNothing()
        {
            await SignInAsync();
            var member = await TestingAuth.CreateUserAsync(_factory, "member@example.com");
            var victim = await TestingAuth.CreateUserAsync(_factory, "victim@example.com");
            int myDb = AddDatabase(_me.OrganisationId, "my-db");
            int victimDb = AddDatabase(victim.OrganisationId, "victim-db");
            Grant(member, myDb, UserDatabaseTypes.ReportViewer);

            using var response = await UpdateMemberAsync(member.Email, Permissions((myDb, "admin"), (victimDb, "admin")));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Empty(AccessOf(member, victimDb));
            // validated before anything was written
            Assert.Equal(new UserDatabaseTypes?[] { UserDatabaseTypes.ReportViewer }, AccessOf(member, myDb));
        }

        [Fact]
        public async Task UpdateMember_LeavesAccessToOtherOrganisationsDatabasesAlone()
        {
            await SignInAsync();
            var member = await TestingAuth.CreateUserAsync(_factory, "member@example.com");
            var other = await TestingAuth.CreateUserAsync(_factory, "other@example.com");
            int myDb = AddDatabase(_me.OrganisationId, "my-db");
            int otherDb = AddDatabase(other.OrganisationId, "other-db");
            Grant(member, myDb, UserDatabaseTypes.ReportViewer);
            Grant(member, otherDb, UserDatabaseTypes.Admin);

            // Remove every permission we know about.
            using var response = await UpdateMemberAsync(member.Email, Permissions());

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Empty(AccessOf(member, myDb));
            Assert.Equal(new UserDatabaseTypes?[] { UserDatabaseTypes.Admin }, AccessOf(member, otherDb));
        }

        [Fact]
        public async Task UpdateMember_ChangesAndAddsRolesOnOwnDatabases()
        {
            await SignInAsync();
            var member = await TestingAuth.CreateUserAsync(_factory, "Member@Example.com");
            int db1 = AddDatabase(_me.OrganisationId, "db1");
            int db2 = AddDatabase(_me.OrganisationId, "db2");
            int db3 = AddDatabase(_me.OrganisationId, "db3");
            Grant(member, db1, UserDatabaseTypes.ReportViewer);
            Grant(member, db3, UserDatabaseTypes.ReportViewer);

            // Email matching ignores case.
            using var response = await UpdateMemberAsync("member@example.COM",
                Permissions((db1, "reportBuilder"), (db2, "admin"), (db3, "none")));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(new UserDatabaseTypes?[] { UserDatabaseTypes.ReportBuilder }, AccessOf(member, db1));
            Assert.Equal(new UserDatabaseTypes?[] { UserDatabaseTypes.Admin }, AccessOf(member, db2));
            Assert.Empty(AccessOf(member, db3));
        }

        [Theory]
        [InlineData("99")]
        [InlineData("1")]
        [InlineData("admin,reportViewer")]
        [InlineData("owner")]
        public async Task UpdateMember_UnknownAccessType_Returns400(string accessType)
        {
            await SignInAsync();
            var member = await TestingAuth.CreateUserAsync(_factory, "member@example.com");
            int myDb = AddDatabase(_me.OrganisationId, "my-db");
            Grant(member, myDb, UserDatabaseTypes.ReportViewer);

            using var response = await UpdateMemberAsync(member.Email, Permissions((myDb, accessType)));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(new UserDatabaseTypes?[] { UserDatabaseTypes.ReportViewer }, AccessOf(member, myDb));
        }

        [Fact]
        public async Task UpdateMember_PromoteToAdmin_InvitesOnceAndDropsOwnDatabaseRows()
        {
            await SignInAsync();
            var member = await TestingAuth.CreateUserAsync(_factory, "member@example.com");
            var other = await TestingAuth.CreateUserAsync(_factory, "other@example.com");
            int myDb = AddDatabase(_me.OrganisationId, "my-db");
            int otherDb = AddDatabase(other.OrganisationId, "other-db");
            Grant(member, myDb, UserDatabaseTypes.ReportViewer);
            Grant(member, otherDb, UserDatabaseTypes.ReportViewer);

            var promote = new JsonObject { ["email"] = member.Email, ["isOrganisationAdmin"] = true };
            using (var first = await UpdateMemberAsync(member.Email, promote)) Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            using (var second = await UpdateMemberAsync(member.Email, promote)) Assert.Equal(HttpStatusCode.OK, second.StatusCode);

            Assert.Empty(AccessOf(member, myDb));
            Assert.Single(AccessOf(member, otherDb));
            int invites = _factory.WithDb(db => db.OrganisationInvites.Count(oi => oi.OrganisationId == _me.OrganisationId && oi.InviteEmail == "member@example.com"));
            Assert.Equal(1, invites);
        }

        [Fact]
        public async Task Invite_UnknownAccessTypeOrForeignDatabase_Returns400AndStoresNothing()
        {
            await SignInAsync();
            var other = await TestingAuth.CreateUserAsync(_factory, "other@example.com");
            int myDb = AddDatabase(_me.OrganisationId, "my-db");
            int otherDb = AddDatabase(other.OrganisationId, "other-db");

            foreach (var permissions in new[] { new[] { (myDb, "99") }, new[] { (myDb, "admin"), (otherDb, "admin") } })
            {
                var body = new JsonObject
                {
                    ["email"] = "new.person@example.com",
                    ["isOrganisationAdmin"] = false,
                    ["databasePermissions"] = new JsonArray(permissions
                        .Select(p => (JsonNode)new JsonObject { ["databaseId"] = p.Item1, ["accessType"] = p.Item2 })
                        .ToArray())
                };
                using var response = await _client.SendAsync(TestingAuth.WithToken(
                    new HttpRequestMessage(HttpMethod.Post, "/api/v1/organisation/invites") { Content = JsonContent.Create(body) }, _token));
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            }

            Assert.Equal(0, _factory.WithDb(db => db.UserDatabaseConnections.Count()));
        }

        [Fact]
        public async Task Invite_StoresEmailNormalised_AndRemoveMatchesAnyCase()
        {
            await SignInAsync();
            int myDb = AddDatabase(_me.OrganisationId, "my-db");

            var body = new JsonObject
            {
                ["email"] = "  New.Person@Example.COM ",
                ["isOrganisationAdmin"] = false,
                ["databasePermissions"] = new JsonArray(new JsonObject { ["databaseId"] = myDb, ["accessType"] = "reportViewer" })
            };
            using (var invite = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Post, "/api/v1/organisation/invites") { Content = JsonContent.Create(body) }, _token)))
            {
                Assert.Equal(HttpStatusCode.Created, invite.StatusCode);
            }
            Assert.Equal("new.person@example.com", _factory.WithDb(db => db.UserDatabaseConnections.Single().InviteEmail));

            // Rows written before normalisation may be mixed case; removal still finds them.
            _factory.WithDb(db =>
            {
                db.OrganisationInvites.Add(new OrganisationInvite { InviteEmail = "New.Person@Example.com", OrganisationId = _me.OrganisationId, CreatedOn = DateTime.UtcNow });
                return 0;
            });

            using var remove = await _client.SendAsync(TestingAuth.WithToken(
                new HttpRequestMessage(HttpMethod.Delete, "/api/v1/organisation/members/NEW.PERSON%40example.com"), _token));

            Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);
            Assert.Equal(0, _factory.WithDb(db => db.UserDatabaseConnections.Count()));
            Assert.Equal(0, _factory.WithDb(db => db.OrganisationInvites.Count(oi => oi.AcceptedOn == null && oi.RejectedOn == null)));
        }

        [Fact]
        public async Task Connections_FlagWhetherTheDatabaseBelongsToMyOrganisation()
        {
            await SignInAsync();
            var other = await TestingAuth.CreateUserAsync(_factory, "other@example.com");
            int myDb = AddDatabase(_me.OrganisationId, "my-db");
            int sharedDb = AddDatabase(other.OrganisationId, "shared-db");
            Grant(_me, sharedDb, UserDatabaseTypes.ReportViewer);

            var list = await _client.GetFromJsonAsync<JsonArray>("/api/v1/connections");
            bool Owned(int id) => list.Single(c => c!["id"]!.GetValue<int>() == id)!["ownedByMyOrganisation"]!.GetValue<bool>();

            Assert.True(Owned(myDb));
            Assert.False(Owned(sharedDb));

            var detail = await _client.GetFromJsonAsync<JsonObject>($"/api/v1/connections/{sharedDb}");
            Assert.False(detail.GetValue<bool>("ownedByMyOrganisation"));
        }
    }
}
