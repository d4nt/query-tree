using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using QueryTree.Api;
using Xunit;

namespace QueryTree.ApiTests
{
    /// <summary>
    /// The OpenAPI document (<see cref="ApiOpenApi"/>, docs/api.md): served in Development, lists every
    /// /api/v1 controller action and nothing else, and describes the API's conventions on each one
    /// (error envelope, sign-in cookie, X-XSRF-TOKEN on mutations). The statuses the authorisation
    /// matrix observes for each route must be among the ones the document declares.
    /// </summary>
    public class OpenApiDocumentApiTests : IDisposable
    {
        private readonly QueryTreeFactory _factory = new();
        private QueryTreeFactory _other;

        public void Dispose()
        {
            _other?.Dispose();
            _factory.Dispose();
        }

        /// <summary>A controller action as the app maps it: method + route template with constraints removed.</summary>
        private sealed record MappedAction(string Method, string Path, bool Anonymous)
        {
            public override string ToString() => $"{Method} {Path}";
        }

        private static string DocumentPath(string template) => Regex.Replace(template, @"\{(\w+):[^}]*\}", "{$1}");

        private IReadOnlyList<MappedAction> ControllerActions() =>
            _factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
                .OfType<RouteEndpoint>()
                .Where(e => e.Metadata.GetMetadata<ControllerActionDescriptor>() != null)
                .SelectMany(e => e.Metadata.GetMetadata<IHttpMethodMetadata>().HttpMethods.Select(m => new MappedAction(
                    m.ToUpperInvariant(),
                    DocumentPath("/" + (e.RoutePattern.RawText ?? string.Empty).TrimStart('/')),
                    e.Metadata.GetMetadata<IAllowAnonymous>() != null)))
                .ToList();

        private async Task<JsonObject> DocumentAsync()
        {
            using var client = _factory.CreateDefaultClient();
            using var response = await client.GetAsync(ApiOpenApi.DocumentPath);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadFromJsonAsync<JsonObject>();
        }

        private static IEnumerable<(string Method, string Path, JsonObject Operation)> Operations(JsonObject document) =>
            document["paths"]!.AsObject().SelectMany(path => path.Value!.AsObject()
                .Select(op => (op.Key.ToUpperInvariant(), path.Key, op.Value!.AsObject())));

        [Fact]
        public async Task TheDocument_IsServedAnonymously_InDevelopment_AsOpenApi3()
        {
            using var client = _factory.CreateDefaultClient(); // no sign-in, no anti-forgery cookie
            using var response = await client.GetAsync("/api/v1/openapi.json");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            var document = await response.Content.ReadFromJsonAsync<JsonObject>();
            Assert.StartsWith("3.", document["openapi"]!.GetValue<string>());
            Assert.Equal("QueryTree API", document["info"]!["title"]!.GetValue<string>());
            Assert.Equal("v1", document["info"]!["version"]!.GetValue<string>());
        }

        [Fact]
        public async Task TheDocument_ListsEveryV1ControllerRoute_AndNothingElse()
        {
            var document = await DocumentAsync();
            var documented = Operations(document).Select(o => $"{o.Method} {o.Path}").ToHashSet();
            var mapped = ControllerActions().Select(a => a.ToString()).ToHashSet();

            Assert.True(mapped.Count > 40, $"only {mapped.Count} controller routes found");
            var missing = mapped.Except(documented).OrderBy(r => r).ToList();
            var extra = documented.Except(mapped).OrderBy(r => r).ToList();
            Assert.True(missing.Count == 0, "Controller routes missing from the OpenAPI document:\n" + string.Join("\n", missing));
            Assert.True(extra.Count == 0, "OpenAPI operations no controller maps:\n" + string.Join("\n", extra));
        }

        [Fact]
        public async Task EveryOperation_DescribesItsSuccess_ErrorEnvelope_CookieAndAntiforgery()
        {
            var document = await DocumentAsync();
            var anonymous = ControllerActions().Where(a => a.Anonymous).Select(a => a.ToString()).ToHashSet();
            var problems = new List<string>();

            foreach (var (method, path, operation) in Operations(document))
            {
                string key = $"{method} {path}";
                var responses = operation["responses"]!.AsObject();

                if (!responses.Any(r => r.Key.StartsWith('2'))) problems.Add($"{key}: no success response");
                // Every 200/201 has a body, except this one: it answers an empty 200 (documented as such).
                foreach (var success in responses.Where(r => r.Key is "200" or "201" && key != "PUT /api/v1/organisation/members/{email}"))
                {
                    if (success.Value!["content"] is not JsonObject content || content.Count == 0 ||
                        content.Any(c => c.Value!["schema"] == null))
                        problems.Add($"{key}: {success.Key} has no response schema");
                }

                if (!responses.ContainsKey("500")) problems.Add($"{key}: no 500");
                foreach (var error in responses.Where(r => r.Key[0] is '4' or '5'))
                {
                    string schemaRef = error.Value!["content"]?["application/json"]?["schema"]?["$ref"]?.GetValue<string>();
                    if (schemaRef != "#/components/schemas/ErrorEnvelope")
                        problems.Add($"{key}: {error.Key} is not the error envelope ({schemaRef ?? "no JSON schema"})");
                }

                // JSON only: not MVC's text/plain and text/json alternatives.
                foreach (var content in responses.Select(r => r.Value!["content"]).OfType<JsonObject>()
                             .Append(operation["requestBody"]?["content"] as JsonObject).Where(c => c != null))
                {
                    var odd = content.Select(c => c.Key).Where(m => m.StartsWith("text/")).ToList();
                    if (odd.Count > 0) problems.Add($"{key}: lists {string.Join(", ", odd)}");
                }

                var schemes = (operation["security"] as JsonArray ?? new JsonArray())
                    .SelectMany(r => r!.AsObject().Select(s => s.Key)).ToHashSet();
                bool isAnonymous = anonymous.Contains(key);
                bool mutating = method is not ("GET" or "HEAD");
                if (isAnonymous == schemes.Contains("cookie"))
                    problems.Add($"{key}: cookie requirement is {schemes.Contains("cookie")}, the action is {(isAnonymous ? "" : "not ")}anonymous");
                if (mutating != schemes.Contains("antiforgery"))
                    problems.Add($"{key}: antiforgery requirement is {schemes.Contains("antiforgery")} on a {method}");
                if (!isAnonymous && !responses.ContainsKey("401")) problems.Add($"{key}: signed-in action without a 401");
                if (mutating && !responses.ContainsKey("400")) problems.Add($"{key}: mutation without a 400 (antiforgery)");
            }

            Assert.True(problems.Count == 0, string.Join("\n", problems));
        }

        [Fact]
        public async Task TheConventions_AreDescribed_ErrorEnvelopeAndSecuritySchemes()
        {
            var document = await DocumentAsync();
            var components = document["components"]!;

            var antiforgery = components["securitySchemes"]!["antiforgery"]!;
            Assert.Equal("apiKey", antiforgery["type"]!.GetValue<string>());
            Assert.Equal("header", antiforgery["in"]!.GetValue<string>());
            Assert.Equal("X-XSRF-TOKEN", antiforgery["name"]!.GetValue<string>());
            var cookie = components["securitySchemes"]!["cookie"]!;
            Assert.Equal("cookie", cookie["in"]!.GetValue<string>());
            Assert.Equal(ApiOpenApi.SignInCookieName, cookie["name"]!.GetValue<string>());

            var envelope = components["schemas"]!["ErrorEnvelope"]!;
            Assert.Equal("#/components/schemas/ErrorBody", envelope["properties"]!["error"]!["$ref"]!.GetValue<string>());
            var body = components["schemas"]!["ErrorBody"]!;
            Assert.Equal(new[] { "code", "details", "message" }, body["properties"]!.AsObject().Select(p => p.Key).OrderBy(k => k));

            // Every error code the API defines, and only those.
            var codes = typeof(ApiConventions).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.IsLiteral && f.FieldType == typeof(string))
                .Select(f => (string)f.GetRawConstantValue()).OrderBy(c => c);
            Assert.Equal(codes, body["properties"]!["code"]!["enum"]!.AsArray().Select(c => c!.GetValue<string>()).OrderBy(c => c));

            // camelCase properties; enumeration strings list their names.
            var connection = components["schemas"]!["ConnectionRequest"]!["properties"]!.AsObject();
            Assert.Contains("databaseName", connection.Select(p => p.Key));
            Assert.Contains("postgresql", connection["type"]!["enum"]!.AsArray().Select(v => v?.GetValue<string>()));
            var access = components["schemas"]!["ConnectionUserRequest"]!["properties"]!["accessType"]!["enum"]!.AsArray();
            Assert.Contains("reportViewer", access.Select(v => v?.GetValue<string>()));
        }

        [Fact]
        public async Task EveryStatusTheAuthorisationMatrixSees_IsDocumented()
        {
            var document = await DocumentAsync();
            var problems = new List<string>();

            foreach (var row in AuthorisationMatrixApiTests.Matrix)
            {
                var operation = document["paths"]?[DocumentPath(row.Template)]?[row.Method.ToLowerInvariant()];
                if (operation == null)
                {
                    if (row.Template != ApiOpenApi.DocumentPath) problems.Add($"{row.Key}: not in the document");
                    continue;
                }
                var responses = operation["responses"]!.AsObject();
                foreach (var persona in Enum.GetValues<Persona>())
                {
                    string status = row.Expect.For(persona).ToString();
                    if (!responses.ContainsKey(status)) problems.Add($"{row.Key}: answers {status} to {persona}, the document doesn't list it");
                }
            }

            Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
        }

        [Fact]
        public async Task TheDocument_IsNotServedOutsideDevelopment_UnlessEnabled()
        {
            _other = new QueryTreeFactory(b => b.UseEnvironment("Production"));
            Assert.DoesNotContain(SecurityHarness.DiscoverRoutes(_other.Services), r => r.Template == ApiOpenApi.DocumentPath);
            using (var client = _other.CreateDefaultClient())
            using (var response = await client.GetAsync(ApiOpenApi.DocumentPath))
            {
                // An unknown /api path: signed out, that's the standard 401.
                Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
                var error = (await response.Content.ReadFromJsonAsync<JsonObject>())["error"]!;
                Assert.Equal("unauthorized", error["code"]!.GetValue<string>());
            }
            _other.Dispose();

            _other = new QueryTreeFactory(b => b.UseEnvironment("Production").UseSetting("OpenApi:Enabled", "true"));
            using (var client = _other.CreateDefaultClient())
            using (var response = await client.GetAsync(ApiOpenApi.DocumentPath))
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }
    }
}
