using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Every /api/v1 endpoint called by every <see cref="Persona"/>, against the outcome declared
    /// for it in <see cref="Matrix"/>. A route the app maps that the table doesn't list fails the
    /// build, so a new endpoint can't ship without someone deciding who may call it.
    ///
    /// Each request gets fresh records (<see cref="SecurityHarness.NewWorldAsync"/>), so the
    /// outcome of one cell never depends on another (e.g. a delete that already happened).
    /// A temp SQLite file stands in for the user's database, so endpoints that run reports
    /// succeed for the personas allowed to call them.
    /// </summary>
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class AuthorisationMatrixApiTests : IAsyncLifetime
    {
        /// <summary>Expected status for each persona, in <see cref="Persona"/> order.</summary>
        public sealed record Outcome(int Anonymous, int NoAccess, int Viewer, int Builder, int Admin, int Member, int OtherOrganisation)
        {
            public int For(Persona p) => p switch
            {
                Persona.Anonymous => Anonymous,
                Persona.NoAccess => NoAccess,
                Persona.Viewer => Viewer,
                Persona.Builder => Builder,
                Persona.Admin => Admin,
                Persona.Member => Member,
                _ => OtherOrganisation,
            };
        }

        /// <summary>
        /// One endpoint: how to call it for a given world, the outcome per persona, and an optional
        /// check of a successful response's content (returns a problem description, or null).
        /// </summary>
        public sealed record Row(
            string Method,
            string Template,
            Func<SecurityWorld, string> Path,
            Func<SecurityWorld, HttpContent> Body,
            Outcome Expect,
            Func<Persona, SecurityWorld, JsonNode, string> Check = null)
        {
            public string Key => $"{Method} {Template}";
        }

        private static Outcome E(int anonymous, int noAccess, int viewer, int builder, int admin, int member, int other)
            => new(anonymous, noAccess, viewer, builder, admin, member, other);

        private static HttpContent Json(object body) => JsonContent.Create(body);
        private static HttpContent Raw(string json) => new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        private static readonly Func<SecurityWorld, HttpContent> NoBody = _ => null;

        private static HttpContent ConnectionBody(int? connectionId = null) => Json(new
        {
            connectionId, name = "Renamed", type = "mysql", server = "db.invalid", port = 3306,
            username = "u", databaseName = "sales", password = "p", useSsh = false
        });

        private static bool HasRole(Persona p) => p is Persona.Viewer or Persona.Builder or Persona.Admin or Persona.Member;

        // Outcome rows, by who may do what on the database under test:
        //   anon  none  view  build admin member other
        // "none" is connected to the owning organisation but has no role on this database;
        // "other" is an unrelated organisation. 404 is the API's answer both for "doesn't exist"
        // and "you may not see it" (it never reveals which).
        public static readonly IReadOnlyList<Row> Matrix = new List<Row>
        {
            // ---------------------------------------------------------- anonymous endpoints
            new("GET", "/api/v1/antiforgery", _ => "/api/v1/antiforgery", NoBody, E(200, 200, 200, 200, 200, 200, 200)),
            new("GET", "/api/v1/settings", _ => "/api/v1/settings", NoBody, E(200, 200, 200, 200, 200, 200, 200)),
            // The OpenAPI document (mapped in Development, as the tests run): it describes the API, not anyone's data.
            new("GET", "/api/v1/openapi.json", _ => "/api/v1/openapi.json", NoBody, E(200, 200, 200, 200, 200, 200, 200)),
            new("POST", "/api/v1/auth/login", _ => "/api/v1/auth/login",
                _ => Json(new { email = "nobody@example.com", password = "wrong", rememberMe = false }),
                E(400, 400, 400, 400, 400, 400, 400)),
            new("POST", "/api/v1/auth/logout", _ => "/api/v1/auth/logout", NoBody, E(204, 204, 204, 204, 204, 204, 204)),
            new("POST", "/api/v1/auth/register", _ => "/api/v1/auth/register",
                w => Json(new { firstName = "N", lastName = "P", organisationName = "Org", email = $"registered{w.Seq}@example.com", password = TestingAuth.Password }),
                E(204, 204, 204, 204, 204, 204, 204)),
            new("POST", "/api/v1/auth/forgot-password", _ => "/api/v1/auth/forgot-password",
                w => Json(new { email = w.ColleagueEmail }), E(204, 204, 204, 204, 204, 204, 204)),
            new("POST", "/api/v1/auth/reset-password", _ => "/api/v1/auth/reset-password",
                w => Json(new { email = w.ColleagueEmail, code = "forged", password = "N3w-passw0rd!" }), E(400, 400, 400, 400, 400, 400, 400)),
            new("POST", "/api/v1/auth/confirm-email", _ => "/api/v1/auth/confirm-email",
                w => Json(new { userId = w.ColleagueId, code = "forged" }), E(400, 400, 400, 400, 400, 400, 400)),

            // ---------------------------------------------------------- the caller's own account
            new("GET", "/api/v1/session", _ => "/api/v1/session", NoBody, E(401, 200, 200, 200, 200, 200, 200)),
            new("GET", "/api/v1/account", _ => "/api/v1/account", NoBody, E(401, 200, 200, 200, 200, 200, 200),
                // Only the caller's own roles on other organisations' databases are listed.
                (p, w, body) => body["otherDatabases"]!.AsArray().Any(d => d!["databaseId"]!.GetValue<int>() == w.ConnectionId)
                    == (p is Persona.Viewer or Persona.Builder or Persona.Admin) ? null : "otherDatabases is wrong about the database under test"),
            new("PUT", "/api/v1/account", _ => "/api/v1/account", _ => Json(new { firstName = "F", lastName = "L" }), E(401, 200, 200, 200, 200, 200, 200)),
            // Wrong current password: authorised callers reach the action and get its validation error.
            new("POST", "/api/v1/account/password", _ => "/api/v1/account/password",
                _ => Json(new { currentPassword = "wrong", newPassword = "N3w-passw0rd!" }), E(401, 400, 400, 400, 400, 400, 400)),
            // Already confirmed: authorised callers reach the action and are told so.
            new("POST", "/api/v1/account/confirmation-email", _ => "/api/v1/account/confirmation-email", NoBody, E(401, 400, 400, 400, 400, 400, 400)),
            // The harness keeps the personas' cookies working afterwards (see SecurityHarness).
            new("POST", "/api/v1/account/sign-out-everywhere", _ => "/api/v1/account/sign-out-everywhere", NoBody, E(401, 204, 204, 204, 204, 204, 204)),
            new("GET", "/api/v1/ssh-keys", _ => "/api/v1/ssh-keys", NoBody, E(401, 200, 200, 200, 200, 200, 200)),
            // Not a key file: authorised callers reach the action and get its validation error.
            new("POST", "/api/v1/ssh-keys", _ => "/api/v1/ssh-keys", _ => SshKeyUpload(), E(401, 400, 400, 400, 400, 400, 400)),

            // ---------------------------------------------------------- invitations received
            new("GET", "/api/v1/invitations", _ => "/api/v1/invitations", NoBody, E(401, 200, 200, 200, 200, 200, 200),
                (p, w, body) => body["organisations"]!.AsArray().Any(o => o!["id"]!.GetValue<int>() == w.OrganisationInviteId)
                    ? "lists an invitation addressed to someone else" : null),
            // The invitations in the world are addressed to other people: nobody here may take them up.
            new("POST", "/api/v1/invitations/organisations/{id:int}/accept", w => $"/api/v1/invitations/organisations/{w.OrganisationInviteId}/accept", NoBody, E(401, 404, 404, 404, 404, 404, 404)),
            new("POST", "/api/v1/invitations/organisations/{id:int}/decline", w => $"/api/v1/invitations/organisations/{w.OrganisationInviteId}/decline", NoBody, E(401, 404, 404, 404, 404, 404, 404)),
            new("POST", "/api/v1/invitations/databases/{databaseId:int}/accept", w => $"/api/v1/invitations/databases/{w.ConnectionId}/accept", NoBody, E(401, 404, 404, 404, 404, 404, 404)),
            new("POST", "/api/v1/invitations/databases/{databaseId:int}/decline", w => $"/api/v1/invitations/databases/{w.ConnectionId}/decline", NoBody, E(401, 404, 404, 404, 404, 404, 404)),

            // ---------------------------------------------------------- organisation (always the caller's own)
            new("GET", "/api/v1/organisation", _ => "/api/v1/organisation", NoBody, E(401, 200, 200, 200, 200, 200, 200)),
            new("PUT", "/api/v1/organisation", _ => "/api/v1/organisation", _ => Json(new { name = "Renamed Org" }), E(401, 200, 200, 200, 200, 200, 200)),
            new("GET", "/api/v1/organisation/members", _ => "/api/v1/organisation/members", NoBody, E(401, 200, 200, 200, 200, 200, 200),
                (p, w, body) => body.AsArray().Any(m => m!["email"]!.GetValue<string>() == w.ColleagueEmail) == (p == Persona.Member)
                    ? null : "the owning organisation's colleague is listed to the wrong people"),
            // Inviting someone with a role on the database under test: only its own organisation may grant it.
            new("POST", "/api/v1/organisation/invites", _ => "/api/v1/organisation/invites",
                w => Json(new { email = $"invitee{w.Seq}@example.com", isOrganisationAdmin = false, databasePermissions = new[] { new { databaseId = w.ConnectionId, accessType = "admin" } } }),
                E(401, 400, 400, 400, 400, 201, 400)),
            new("PUT", "/api/v1/organisation/members/{email}", w => $"/api/v1/organisation/members/{Uri.EscapeDataString(w.ColleagueEmail)}",
                w => Json(new { email = w.ColleagueEmail, isOrganisationAdmin = true }), E(401, 404, 404, 404, 404, 200, 404)),
            new("DELETE", "/api/v1/organisation/members/{email}", w => $"/api/v1/organisation/members/{Uri.EscapeDataString(w.ColleagueEmail)}", NoBody, E(401, 404, 404, 404, 404, 204, 404)),

            // ---------------------------------------------------------- connections
            new("GET", "/api/v1/connections", _ => "/api/v1/connections", NoBody, E(401, 200, 200, 200, 200, 200, 200),
                (p, w, body) => body.AsArray().Any(c => c!["id"]!.GetValue<int>() == w.ConnectionId) == HasRole(p)
                    ? null : "the database under test is listed to the wrong people"),
            // A new connection always belongs to the caller's own organisation.
            new("POST", "/api/v1/connections", _ => "/api/v1/connections", _ => ConnectionBody(), E(401, 201, 201, 201, 201, 201, 201)),
            new("GET", "/api/v1/connections/{id:int}", w => $"/api/v1/connections/{w.ConnectionId}", NoBody, E(401, 404, 200, 200, 200, 200, 404)),
            new("PUT", "/api/v1/connections/{id:int}", w => $"/api/v1/connections/{w.ConnectionId}", _ => ConnectionBody(), E(401, 404, 404, 404, 200, 200, 404)),
            new("DELETE", "/api/v1/connections/{id:int}", w => $"/api/v1/connections/{w.ConnectionId}", NoBody, E(401, 404, 404, 404, 204, 204, 404)),
            // Testing a saved connection can use its stored password: admins only.
            new("POST", "/api/v1/connections/test", _ => "/api/v1/connections/test", w => ConnectionBody(w.ConnectionId), E(401, 404, 404, 404, 200, 200, 404)),
            // Forgetting the trusted SSH host key changes what the tunnel accepts: admins only.
            new("DELETE", "/api/v1/connections/{id:int}/ssh-host-key", w => $"/api/v1/connections/{w.ConnectionId}/ssh-host-key", NoBody, E(401, 404, 404, 404, 200, 200, 404)),
            new("GET", "/api/v1/connections/{id:int}/status", w => $"/api/v1/connections/{w.ConnectionId}/status", NoBody, E(401, 404, 200, 200, 200, 200, 404)),
            new("GET", "/api/v1/connections/{id:int}/tables", w => $"/api/v1/connections/{w.ConnectionId}/tables", NoBody, E(401, 404, 200, 200, 200, 200, 404)),
            new("GET", "/api/v1/connections/{id:int}/queries", w => $"/api/v1/connections/{w.ConnectionId}/queries", NoBody, E(401, 404, 200, 200, 200, 200, 404)),
            new("POST", "/api/v1/connections/{id:int}/preview", w => $"/api/v1/connections/{w.ConnectionId}/preview",
                _ => Raw("""{"nodes":[{"Id":"t1","Type":"Data Table","Table":"employees"}],"nodeId":"t1"}"""), E(401, 404, 404, 200, 200, 200, 404)),

            // ---------------------------------------------------------- connection users (Users tab)
            new("GET", "/api/v1/connections/{id:int}/users", w => $"/api/v1/connections/{w.ConnectionId}/users", NoBody, E(401, 404, 404, 404, 200, 200, 404)),
            new("PUT", "/api/v1/connections/{id:int}/users", w => $"/api/v1/connections/{w.ConnectionId}/users",
                w => Json(new { email = $"grantee{w.Seq}@example.com", accessType = "admin" }), E(401, 404, 404, 404, 200, 200, 404)),
            new("DELETE", "/api/v1/connections/{id:int}/users/{email}", w => $"/api/v1/connections/{w.ConnectionId}/users/{Uri.EscapeDataString(w.PendingGranteeEmail)}", NoBody, E(401, 404, 404, 404, 204, 204, 404)),

            // ---------------------------------------------------------- reports
            new("POST", "/api/v1/queries", _ => "/api/v1/queries",
                w => Json(new { connectionId = w.ConnectionId, name = "New", queryDefinition = SecurityHarness.ReportDefinition }), E(401, 404, 404, 201, 201, 201, 404)),
            new("GET", "/api/v1/queries/{id:int}", w => $"/api/v1/queries/{w.QueryId}", NoBody, E(401, 404, 200, 200, 200, 200, 404)),
            new("PUT", "/api/v1/queries/{id:int}", w => $"/api/v1/queries/{w.QueryId}",
                _ => Json(new { name = "Edited", queryDefinition = SecurityHarness.ReportDefinition }), E(401, 404, 404, 200, 200, 200, 404)),
            new("DELETE", "/api/v1/queries/{id:int}", w => $"/api/v1/queries/{w.QueryId}", NoBody, E(401, 404, 404, 204, 204, 204, 404)),
            new("GET", "/api/v1/queries/{id:int}/results", w => $"/api/v1/queries/{w.QueryId}/results", NoBody, E(401, 404, 200, 200, 200, 200, 404)),
            new("GET", "/api/v1/queries/{id:int}/export", w => $"/api/v1/queries/{w.QueryId}/export", NoBody, E(401, 404, 200, 200, 200, 200, 404)),

            // ---------------------------------------------------------- schedules
            new("GET", "/api/v1/queries/{id:int}/schedule", w => $"/api/v1/queries/{w.QueryId}/schedule", NoBody, E(401, 404, 200, 200, 200, 200, 404)),
            new("PUT", "/api/v1/queries/{id:int}/schedule", w => $"/api/v1/queries/{w.QueryId}/schedule",
                _ => Json(new { frequency = "daily", time = "09:30", recipients = "someone@example.com" }), E(401, 404, 404, 200, 200, 200, 404)),
            // A test email goes to the caller only, so anyone who can see the report may send one.
            new("POST", "/api/v1/queries/{id:int}/schedule/test", w => $"/api/v1/queries/{w.QueryId}/schedule/test", NoBody, E(401, 404, 204, 204, 204, 204, 404)),
        };

        private static HttpContent SshKeyUpload()
        {
            var form = new MultipartFormDataContent();
            var file = new ByteArrayContent(System.Text.Encoding.ASCII.GetBytes("not a private key"));
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "file", "id_rsa");
            return form;
        }

        private SecurityHarness _harness;

        public async Task InitializeAsync() => _harness = await SecurityHarness.CreateAsync();

        public Task DisposeAsync()
        {
            _harness.Dispose();
            return Task.CompletedTask;
        }

        [Fact]
        public void TheMatrix_ListsEveryRouteTheAppMaps_AndNothingElse()
        {
            var mapped = SecurityHarness.DiscoverRoutes(_harness.Factory.Services);
            var declared = Matrix.Select(r => r.Key).ToList();

            var duplicates = declared.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            var undeclared = mapped.Where(r => !declared.Contains(r.Key)).Select(r => r.ToString()).ToList();
            var stale = declared.Where(k => mapped.All(r => r.Key != k)).ToList();

            Assert.True(duplicates.Count == 0, "Declared twice in the authorisation matrix: " + string.Join(", ", duplicates));
            Assert.True(undeclared.Count == 0,
                "These /api/v1 routes have no row in AuthorisationMatrixApiTests.Matrix; declare who may call them:\n" + string.Join("\n", undeclared));
            Assert.True(stale.Count == 0, "Matrix rows for routes the app no longer maps: " + string.Join(", ", stale));
        }

        [Fact]
        public async Task EveryEndpoint_GivesEachPersonaTheDeclaredOutcome()
        {
            var failures = new List<string>();

            foreach (var row in Matrix)
            {
                foreach (var persona in Enum.GetValues<Persona>())
                {
                    var world = await _harness.NewWorldAsync();
                    using var response = await _harness.SendAsync(persona, row.Method, row.Path(world), row.Body(world));
                    int expected = row.Expect.For(persona);
                    string text = await response.Content.ReadAsStringAsync();

                    if ((int)response.StatusCode != expected)
                    {
                        failures.Add($"{row.Key} as {persona}: {(int)response.StatusCode}, expected {expected}  {text[..Math.Min(text.Length, 200)]}");
                        continue;
                    }

                    // Refusals use the error envelope; 404 never says whether the record exists.
                    if (expected is 401 or 404)
                    {
                        string code = JsonNode.Parse(text)?["error"]?["code"]?.GetValue<string>();
                        string want = expected == 401 ? "unauthorized" : "not_found";
                        if (code != want) failures.Add($"{row.Key} as {persona}: error code {code ?? "(none)"}, expected {want}");
                    }

                    if (row.Check != null && expected / 100 == 2 && row.Check(persona, world, JsonNode.Parse(text)) is string problem)
                        failures.Add($"{row.Key} as {persona}: {problem}");
                }
            }

            Assert.True(failures.Count == 0, $"{failures.Count} authorisation matrix cell(s) differ from the table:\n" + string.Join("\n", failures));
        }
    }
}
