using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QueryTree.Enums;
using QueryTree.Managers;
using QueryTree.Models;

namespace QueryTree.ApiTests
{
    /// <summary>Who is calling, relative to the organisation that owns the database under test.</summary>
    public enum Persona
    {
        /// <summary>Not signed in (but holding an anonymous anti-forgery token pair).</summary>
        Anonymous,
        /// <summary>Signed in and connected to the owning organisation (a viewer of its <i>other</i> database), but no role on this one.</summary>
        NoAccess,
        /// <summary>Another organisation's user with a reportViewer row on the database.</summary>
        Viewer,
        /// <summary>Another organisation's user with a reportBuilder row on the database.</summary>
        Builder,
        /// <summary>Another organisation's user with an admin row on the database.</summary>
        Admin,
        /// <summary>A member of the owning organisation (implicitly admin of all its databases).</summary>
        Member,
        /// <summary>A member of an unrelated organisation with databases and reports of its own.</summary>
        OtherOrganisation,
    }

    /// <summary>An /api/v1 route as the app maps it, e.g. ("PUT", "/api/v1/connections/{id:int}").</summary>
    public sealed record ApiRoute(string Method, string Template, string Action)
    {
        public string Key => $"{Method} {Template}";
        public bool IsMutating => Method is not ("GET" or "HEAD" or "OPTIONS" or "TRACE");
        public override string ToString() => $"{Key} ({Action})";
    }

    /// <summary>
    /// Fresh records for one request of the security tests, owned by the <see cref="Persona.Member"/>'s
    /// organisation: so a destructive call (delete, remove member, accept) never affects another cell.
    /// </summary>
    public sealed record SecurityWorld(
        int Seq,
        int ConnectionId,         // the database under test; the personas' roles are on this one
        int OtherConnectionId,    // the same organisation's second database (NoAccess is a viewer of it)
        int QueryId,              // a scheduled report on ConnectionId
        string ColleagueEmail,    // another member of the owning organisation
        string PendingGranteeEmail, // a pending (unregistered) reportViewer invitation on ConnectionId
        int OrganisationInviteId, // the owning organisation's invitation to someone outside the personas
        string ColleagueId);

    /// <summary>
    /// One app with a signed-in client per <see cref="Persona"/>, a SQLite file standing in for
    /// the user's database (see <see cref="SqliteBackedDbManager"/>), and helpers to discover the
    /// app's /api/v1 routes and to send requests as any persona.
    /// </summary>
    public sealed class SecurityHarness : IDisposable
    {
        public const string ReportDefinition = """{"Nodes":[{"Id":"t1","Type":"Data Table","Table":"employees"}],"SelectedNodeId":"t1"}""";

        public QueryTreeFactory Factory { get; }
        private readonly SqliteTarget _target = new();
        private readonly Dictionary<Persona, (HttpClient Client, string Token, ApplicationUser User)> _sessions = new();
        private int _seq;

        private SecurityHarness()
        {
            Factory = new QueryTreeFactory(b => b.ConfigureTestServices(services =>
            {
                // Tests call every route with the same cookies, "sign out everywhere" included: don't
                // re-check them, or a run longer than the app's 5 minutes would lose its sessions.
                services.PostConfigure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromDays(1));
                services.RemoveAll<DbManager>();
                services.AddTransient<DbManager>(sp => new SqliteBackedDbManager(
                    _target,
                    sp.GetRequiredService<IPasswordManager>(),
                    sp.GetRequiredService<IMemoryCache>(),
                    sp.GetRequiredService<IConfiguration>(),
                    sp.GetRequiredService<ILoggerFactory>()));
            }));
            _target.Path = System.IO.Path.Combine(Factory.WorkDir, "userdb.sqlite");
            _target.Seed("Carol");
        }

        public static async Task<SecurityHarness> CreateAsync()
        {
            var harness = new SecurityHarness();
            await harness.SignInEveryoneAsync();
            return harness;
        }

        public void Dispose()
        {
            foreach (var session in _sessions.Values) session.Client.Dispose();
            SqliteConnection.ClearAllPools();
            Factory.Dispose();
        }

        public ApplicationUser User(Persona persona) => _sessions[persona].User;
        public string Token(Persona persona) => _sessions[persona].Token;

        private async Task SignInEveryoneAsync()
        {
            // Anonymous: a client holding only the anonymous anti-forgery cookie + token, so the
            // [AllowAnonymous] POSTs (login, register, ...) can be reached at all.
            var anonymous = Factory.CreateDefaultClient();
            using (var af = await anonymous.GetAsync("/api/v1/antiforgery"))
            {
                af.EnsureSuccessStatusCode();
                string token = (await af.Content.ReadFromJsonAsync<JsonObject>()).GetValue<string>("token");
                string cookie = af.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0];
                anonymous.DefaultRequestHeaders.Add("Cookie", cookie);
                _sessions[Persona.Anonymous] = (anonymous, token, null);
            }

            foreach (var persona in Enum.GetValues<Persona>().Where(p => p != Persona.Anonymous))
            {
                var user = await TestingAuth.CreateUserAsync(Factory, persona.ToString().ToLowerInvariant() + "@example.com");
                var client = Factory.CreateDefaultClient();
                var token = await TestingAuth.LoginAsync(client, Factory, user);
                _sessions[persona] = (client, token, user);
            }

            // The other organisation has data of its own (a database with a scheduled report).
            int theirs = AddConnection(User(Persona.OtherOrganisation).OrganisationId, "theirs");
            AddQuery(theirs, User(Persona.OtherOrganisation));
        }

        // ------------------------------------------------------------------ records

        /// <summary>Seeds a fresh <see cref="SecurityWorld"/> (each persona's role is on its new database).</summary>
        public async Task<SecurityWorld> NewWorldAsync()
        {
            int seq = ++_seq;
            var member = User(Persona.Member);
            int connectionId = AddConnection(member.OrganisationId, $"sales{seq}");
            int otherConnectionId = AddConnection(member.OrganisationId, $"hr{seq}");
            int queryId = AddQuery(connectionId, member);

            Grant(User(Persona.Viewer), connectionId, UserDatabaseTypes.ReportViewer);
            Grant(User(Persona.Builder), connectionId, UserDatabaseTypes.ReportBuilder);
            Grant(User(Persona.Admin), connectionId, UserDatabaseTypes.Admin);
            Grant(User(Persona.NoAccess), otherConnectionId, UserDatabaseTypes.ReportViewer);

            string pending = $"pending{seq}@example.com";
            Factory.WithDb(db =>
            {
                db.UserDatabaseConnections.Add(new UserDatabaseConnection
                {
                    DatabaseConnectionID = connectionId, InviteEmail = pending,
                    Type = UserDatabaseTypes.ReportViewer, CreatedOn = DateTime.UtcNow
                });
                return 0;
            });

            int inviteId = Factory.WithDb(db =>
            {
                var invite = new OrganisationInvite
                {
                    OrganisationId = member.OrganisationId, InviteEmail = $"outsider{seq}@example.com",
                    CreatedOn = DateTime.UtcNow, CreatedBy = db.ApplicationUsers.Find(member.Id)
                };
                db.OrganisationInvites.Add(invite);
                db.SaveChanges();
                return invite.OrganisationInviteId;
            });

            // A colleague in the owning organisation (no password: never signs in).
            string colleagueEmail = $"colleague{seq}@example.com";
            var colleague = new ApplicationUser
            {
                Id = Guid.NewGuid().ToString("N"), UserName = colleagueEmail, Email = colleagueEmail, EmailConfirmed = true,
                FirstName = "Col", LastName = "League", CreatedOn = DateTime.UtcNow, OrganisationId = member.OrganisationId
            };
            using (var scope = Factory.Services.CreateScope())
            {
                var result = await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().CreateAsync(colleague);
                if (!result.Succeeded) throw new InvalidOperationException("could not create colleague");
            }

            return new SecurityWorld(seq, connectionId, otherConnectionId, queryId, colleagueEmail, pending, inviteId, colleague.Id);
        }

        private int AddConnection(int organisationId, string name) => Factory.WithDb(db =>
        {
            var c = new DatabaseConnection
            {
                OrganisationId = organisationId, Name = name, Type = DatabaseType.MySQL,
                Server = "db.example.com", Port = 3306, Username = "u", DatabaseName = name, CreatedOn = DateTime.UtcNow
            };
            db.DatabaseConnections.Add(c);
            db.SaveChanges();
            return c.DatabaseConnectionID;
        });

        private int AddQuery(int connectionId, ApplicationUser author) => Factory.WithDb(db =>
        {
            var by = db.ApplicationUsers.Find(author.Id);
            var q = new Query
            {
                DatabaseConnectionID = connectionId, Name = "Employees", QueryDefinition = ReportDefinition,
                CreatedBy = by, LastEditedBy = by, CreatedOn = DateTime.UtcNow, LastEditedOn = DateTime.UtcNow
            };
            q.ScheduledReport = new ScheduledReport
            {
                Query = q, FrequencyScheduled = FrequencyScheduled.Daily, Time = new TimeSpan(8, 0, 0), Recipients = author.Email
            };
            db.Queries.Add(q);
            db.SaveChanges();
            return q.QueryID;
        });

        private void Grant(ApplicationUser user, int connectionId, UserDatabaseTypes type) => Factory.WithDb(db =>
        {
            db.UserDatabaseConnections.Add(new UserDatabaseConnection
            {
                ApplicationUserID = user.Id, DatabaseConnectionID = connectionId, Type = type, CreatedOn = DateTime.UtcNow
            });
            return 0;
        });

        // ------------------------------------------------------------------ requests

        /// <summary>The way a request carries (or fails to carry) the anti-forgery token.</summary>
        public enum TokenMode
        {
            /// <summary>The caller's own valid token on mutations (what the SPA does).</summary>
            Valid,
            /// <summary>No X-XSRF-TOKEN header at all.</summary>
            Missing,
            /// <summary>A header that isn't a token.</summary>
            Garbage,
            /// <summary>A genuine token, but minted for another signed-in user.</summary>
            SomeoneElses,
        }

        public Task<HttpResponseMessage> SendAsync(Persona persona, string method, string path, HttpContent content, TokenMode mode = TokenMode.Valid)
        {
            var (client, token, _) = _sessions[persona];
            var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = content };
            string header = mode switch
            {
                TokenMode.Valid => token,
                TokenMode.Garbage => "not-a-token",
                TokenMode.SomeoneElses => Token(persona == Persona.OtherOrganisation ? Persona.Member : Persona.OtherOrganisation),
                _ => null,
            };
            if (header != null && method != "GET") request.Headers.Add("X-XSRF-TOKEN", header);
            return client.SendAsync(request);
        }

        // ------------------------------------------------------------------ routes

        /// <summary>
        /// Every /api/v1 route the running app maps (from its <see cref="EndpointDataSource"/>), one per
        /// HTTP method. A route that accepts any method is reported as method "*".
        /// </summary>
        public static IReadOnlyList<ApiRoute> DiscoverRoutes(IServiceProvider services)
        {
            var routes = new List<ApiRoute>();
            foreach (var endpoint in services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>())
            {
                string template = "/" + (endpoint.RoutePattern.RawText ?? string.Empty).TrimStart('/');
                if (!template.StartsWith("/api/v1/", StringComparison.OrdinalIgnoreCase)) continue;

                var action = endpoint.Metadata.GetMetadata<ControllerActionDescriptor>();
                string name = action == null ? endpoint.DisplayName : $"{action.ControllerTypeInfo.Name}.{action.ActionName}";
                var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
                foreach (var method in methods is { Count: > 0 } ? methods : new[] { "*" })
                {
                    routes.Add(new ApiRoute(method.ToUpperInvariant(), template, name));
                }
            }
            return routes.OrderBy(r => r.Template).ThenBy(r => r.Method).ToList();
        }
    }
}
