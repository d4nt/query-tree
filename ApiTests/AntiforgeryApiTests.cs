using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using TokenMode = QueryTree.ApiTests.SecurityHarness.TokenMode;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// Every mutating /api/v1 route, found from the app's own endpoint table (so a new route is
    /// covered the moment it is mapped), refuses a request whose anti-forgery token is missing,
    /// malformed or someone else's, even with a valid session cookie.
    /// </summary>
    [Collection(QueryTreeFactory.HangfireCollection)]
    public class AntiforgeryApiTests : IAsyncLifetime
    {
        /// <summary>
        /// Mutating routes that deliberately do NOT check the anti-forgery token, each with the
        /// reason. Empty on purpose: even the anonymous auth POSTs are protected (login and
        /// register CSRF would sign a victim's browser into an attacker's account), and logout is
        /// protected so other sites can't sign people out. Add a route here only with a reason
        /// that survives review.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string> Exempt = new Dictionary<string, string>
        {
        };

        private SecurityHarness _harness;

        public async Task InitializeAsync() => _harness = await SecurityHarness.CreateAsync();

        public Task DisposeAsync()
        {
            _harness.Dispose();
            return Task.CompletedTask;
        }

        /// <summary>Fills a route template with ids from <paramref name="world"/> (values only matter for the control request).</summary>
        private static string Fill(string template, SecurityWorld world) =>
            Regex.Replace(template, @"\{([^}:]+)(:[^}]*)?\}", m =>
                m.Groups[2].Value.Contains("int")
                    ? (template.StartsWith("/api/v1/queries/") ? world.QueryId : world.ConnectionId).ToString()
                    : Uri.EscapeDataString(world.PendingGranteeEmail));

        private static async Task<string> ErrorCode(HttpResponseMessage response)
        {
            var text = await response.Content.ReadAsStringAsync();
            try { return JsonNode.Parse(text)?["error"]?["code"]?.GetValue<string>(); }
            catch (System.Text.Json.JsonException) { return null; }
        }

        [Fact]
        public async Task EveryMutatingRoute_RejectsMissingOrInvalidTokens()
        {
            var endpoints = _harness.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
            bool AllowsAnonymous(ApiRoute route) => endpoints.Any(e =>
                "/" + e.RoutePattern.RawText?.TrimStart('/') == route.Template && e.Metadata.GetMetadata<IAllowAnonymous>() != null);

            var mutating = SecurityHarness.DiscoverRoutes(_harness.Factory.Services).Where(r => r.IsMutating).ToList();
            Assert.NotEmpty(mutating);
            var failures = new List<string>();

            foreach (var route in mutating.Where(r => !Exempt.ContainsKey(r.Key)))
            {
                var world = await _harness.NewWorldAsync();
                string path = Fill(route.Template, world);
                string method = route.Method == "*" ? "POST" : route.Method;

                // Signed in (valid session cookie); anonymous too where the route lets anonymous callers in.
                var callers = AllowsAnonymous(route) ? new[] { Persona.Member, Persona.Anonymous } : new[] { Persona.Member };
                foreach (var caller in callers)
                {
                    foreach (var mode in new[] { TokenMode.Missing, TokenMode.Garbage, TokenMode.SomeoneElses })
                    {
                        using var response = await _harness.SendAsync(caller, method, path, JsonContent.Create(new { }), mode);
                        string code = await ErrorCode(response);
                        if (response.StatusCode != HttpStatusCode.BadRequest || code != "antiforgery")
                            failures.Add($"{route} as {caller}, token {mode}: {(int)response.StatusCode} {code ?? "(no error code)"}, expected 400 antiforgery");
                    }

                    // Control: the same request with the caller's own token gets past the check
                    // (so the rejections above are about the token, not the cookie or the route).
                    using var control = await _harness.SendAsync(caller, method, path, JsonContent.Create(new { }), TokenMode.Valid);
                    if (await ErrorCode(control) == "antiforgery")
                        failures.Add($"{route} as {caller}: a valid token was rejected too");
                }
            }

            Assert.True(failures.Count == 0, "Anti-forgery is not enforced as expected:\n" + string.Join("\n", failures));
        }

        [Fact]
        public async Task TheAllowList_NamesOnlyRealMutatingRoutes_ThatReallyAreExempt()
        {
            var mutating = SecurityHarness.DiscoverRoutes(_harness.Factory.Services).Where(r => r.IsMutating).Select(r => r.Key).ToHashSet();
            var unknown = Exempt.Keys.Where(k => !mutating.Contains(k)).ToList();
            Assert.True(unknown.Count == 0, "Anti-forgery allow-list entries that aren't mutating /api/v1 routes: " + string.Join(", ", unknown));
            Assert.All(Exempt.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));

            // An entry for a route that is in fact protected is stale and should be removed.
            var world = await _harness.NewWorldAsync();
            foreach (var key in Exempt.Keys)
            {
                var parts = key.Split(' ', 2);
                using var response = await _harness.SendAsync(Persona.Member, parts[0], Fill(parts[1], world), JsonContent.Create(new { }), TokenMode.Missing);
                Assert.NotEqual("antiforgery", await ErrorCode(response));
            }
        }
    }
}
