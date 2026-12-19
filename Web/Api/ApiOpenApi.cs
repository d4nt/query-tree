using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using QueryTree.Enums;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// The OpenAPI 3.1 document for /api/v1, generated from the controllers by
    /// Microsoft.AspNetCore.OpenApi and served at <see cref="DocumentPath"/>.
    ///
    /// Success shapes come from each action's <c>[ProducesResponseType]</c>. The API conventions are
    /// added here, in one place, so no action has to repeat them:
    /// - every error response is the error envelope (<c>ErrorEnvelope</c> / <c>ErrorBody</c>), with
    ///   400, 401, 404, 429 and 500 added where the plumbing can answer them and other statuses
    ///   declared per action with <see cref="ApiErrorsAttribute"/>;
    /// - the sign-in cookie (<c>cookie</c>) on every signed-in action and the <c>X-XSRF-TOKEN</c>
    ///   header (<c>antiforgery</c>) on every mutation, as security requirements;
    /// - JSON is <c>application/json</c> only; enumeration strings list their accepted names
    ///   (<see cref="ApiEnumAttribute"/>).
    ///
    /// Served in Development, or anywhere with <c>OpenApi:Enabled=true</c> (docs/api.md).
    /// <c>ApiTests/OpenApiDocumentApiTests.cs</c> checks it against the routes the app maps.
    /// </summary>
    public static class ApiOpenApi
    {
        public const string DocumentName = "v1";
        public const string DocumentPath = "/api/v1/openapi.json";

        public const string CookieScheme = "cookie";
        public const string AntiforgeryScheme = "antiforgery";
        public const string ErrorEnvelopeSchema = "ErrorEnvelope";
        public const string ErrorBodySchema = "ErrorBody";

        /// <summary>The Identity application cookie (its default name: Program.cs doesn't change it).</summary>
        public const string SignInCookieName = ".AspNetCore.Identity.Application";

        private const string Json = "application/json";

        /// <summary>Whether the document is served: <c>OpenApi:Enabled</c>, by default only in Development.</summary>
        public static bool Enabled(IHostEnvironment environment, IConfiguration configuration)
            => configuration.GetValue<bool?>("OpenApi:Enabled") ?? environment.IsDevelopment();

        public static IServiceCollection AddQueryTreeOpenApi(this IServiceCollection services)
            => services.AddOpenApi(DocumentName, options =>
            {
                options.AddDocumentTransformer(DescribeDocumentAsync);
                options.AddOperationTransformer(DescribeOperationAsync);
                options.AddSchemaTransformer(DescribeSchemaAsync);
            });

        /// <summary>What each error status means, by the error codes it can carry.</summary>
        private static readonly IReadOnlyDictionary<int, string> ErrorDescriptions = new Dictionary<int, string>
        {
            [400] = $"`{ApiConventions.Validation}`: malformed body or invalid values (see `error.details`); on a mutation also `{ApiConventions.Antiforgery}`: missing or invalid `X-XSRF-TOKEN` header.",
            [401] = $"`{ApiConventions.Unauthorized}`: not signed in.",
            [404] = $"`{ApiConventions.NotFound}`: the resource doesn't exist **or** the caller has no access to it (the API never says which).",
            [422] = $"`{ApiConventions.InvalidDefinition}`: the saved report's definition is missing or unreadable.",
            [429] = $"`{ApiConventions.RateLimited}`: too many attempts from this address; retry after `Retry-After` seconds.",
            [500] = $"`{ApiConventions.Internal}`: unexpected server error, or a failure the message describes (e.g. the mail server).",
            [502] = $"`{ApiConventions.UpstreamError}`: the target database could not be reached or the query failed against it.",
        };

        // ------------------------------------------------------------------ document

        private static Task DescribeDocumentAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
        {
            document.Info = new OpenApiInfo
            {
                Title = "QueryTree API",
                Version = DocumentName,
                Description =
                    "The JSON API behind the QueryTree web app. Generated from the controllers; " +
                    "docs/api.md (in the repository) explains the flows.\n\n" +
                    "- **JSON**: `application/json`, camelCase property names, ISO-8601 dates.\n" +
                    "- **Enumerations** are strings, matched by member **name** only (case-insensitive); " +
                    "numbers and comma lists are a `400`.\n" +
                    "- **Errors**: every error, whatever its status, is `{ \"error\": { \"code\", \"message\", \"details\"? } }` " +
                    "(`ErrorEnvelope`); `details` is only set for validation errors (otherwise absent or null).\n" +
                    "- **Authentication**: the sign-in cookie set by `POST /api/v1/auth/login` (`cookie`). " +
                    "Operations without a `cookie` requirement are anonymous.\n" +
                    "- **Anti-forgery**: every POST, PUT and DELETE needs the token from `GET /api/v1/antiforgery` " +
                    "in the `X-XSRF-TOKEN` header (`antiforgery`), together with the `XSRF-TOKEN` cookie that call sets. " +
                    "Tokens are bound to the signed-in user: fetch a new one after signing in.",
            };

            document.Components ??= new OpenApiComponents();
            document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
            document.Components.SecuritySchemes[CookieScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Cookie,
                Name = SignInCookieName,
                Description = "The sign-in cookie, set by `POST /api/v1/auth/login`.",
            };
            document.Components.SecuritySchemes[AntiforgeryScheme] = new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = "X-XSRF-TOKEN",
                Description = "The anti-forgery token from `GET /api/v1/antiforgery` (`token`), sent on every mutation " +
                              "together with the `XSRF-TOKEN` cookie that call sets. A missing or invalid token is a 400 " +
                              $"with `error.code` `{ApiConventions.Antiforgery}`.",
            };

            document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
            document.Components.Schemas[ErrorBodySchema] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Required = new HashSet<string> { "code", "message" },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["code"] = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String,
                        Description = "Machine-readable error code.",
                        Enum = new[]
                        {
                            ApiConventions.Unauthorized, ApiConventions.Validation, ApiConventions.Antiforgery,
                            ApiConventions.RateLimited, ApiConventions.NotFound, ApiConventions.UpstreamError,
                            ApiConventions.InvalidDefinition, ApiConventions.Internal,
                        }.Select(c => (JsonNode)JsonValue.Create(c)).ToList(),
                    },
                    ["message"] = new OpenApiSchema { Type = JsonSchemaType.String, Description = "Human-readable message." },
                    ["details"] = new OpenApiSchema
                    {
                        // Absent from errors written by middleware, null in the ones actions return.
                        Type = JsonSchemaType.Object | JsonSchemaType.Null,
                        Description = "Validation errors only: the reasons, by field name. Otherwise absent or null.",
                        AdditionalProperties = new OpenApiSchema { Type = JsonSchemaType.Array, Items = new OpenApiSchema { Type = JsonSchemaType.String } },
                    },
                },
            };
            document.Components.Schemas[ErrorEnvelopeSchema] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object,
                Description = "The body of every error response.",
                Required = new HashSet<string> { "error" },
                Properties = new Dictionary<string, IOpenApiSchema>
                {
                    ["error"] = new OpenApiSchemaReference(ErrorBodySchema, document),
                },
            };

            return Task.CompletedTask;
        }

        // ------------------------------------------------------------------ operations

        private static Task DescribeOperationAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
        {
            var description = context.Description;
            var metadata = description.ActionDescriptor.EndpointMetadata;
            bool anonymous = metadata.OfType<IAllowAnonymous>().Any();
            bool mutating = description.HttpMethod is not ("GET" or "HEAD");
            bool rateLimited = metadata.OfType<EnableRateLimitingAttribute>().Any();
            bool hasPathParameters = description.ParameterDescriptions.Any(p => p.Source == BindingSource.Path);
            bool hasInput = description.ParameterDescriptions.Any(p => p.Source == BindingSource.Body || p.Source == BindingSource.Query);

            var upload = metadata.OfType<ApiFileUploadAttribute>().FirstOrDefault();
            if (upload != null)
            {
                operation.RequestBody = new OpenApiRequestBody
                {
                    Required = true,
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        ["multipart/form-data"] = new OpenApiMediaType
                        {
                            Schema = new OpenApiSchema
                            {
                                Type = JsonSchemaType.Object,
                                Required = new HashSet<string> { upload.Field },
                                Properties = new Dictionary<string, IOpenApiSchema>
                                {
                                    [upload.Field] = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" },
                                },
                            },
                        },
                    },
                };
            }

            // Errors the shared plumbing can give any action of this kind, plus the action's own.
            var errors = new SortedSet<int> { 500 };
            if (mutating || hasInput || upload != null) errors.Add(400);
            if (!anonymous) errors.Add(401);
            if (hasPathParameters) errors.Add(404);
            if (rateLimited) errors.Add(429);
            foreach (var declared in metadata.OfType<ApiErrorsAttribute>()) errors.UnionWith(declared.Statuses);

            operation.Responses ??= new OpenApiResponses();
            foreach (int status in errors)
            {
                var response = new OpenApiResponse
                {
                    Description = ErrorDescriptions.TryGetValue(status, out var text) ? text : "Error.",
                    Content = new Dictionary<string, OpenApiMediaType>
                    {
                        [Json] = new OpenApiMediaType { Schema = new OpenApiSchemaReference(ErrorEnvelopeSchema, context.Document) },
                    },
                };
                if (status == 429)
                {
                    response.Headers = new Dictionary<string, IOpenApiHeader>
                    {
                        ["Retry-After"] = new OpenApiHeader
                        {
                            Description = "Seconds to wait before trying again.",
                            Schema = new OpenApiSchema { Type = JsonSchemaType.Integer },
                        },
                    };
                }
                operation.Responses[status.ToString()] = response;
            }

            // MVC lists every output formatter's media type (text/plain, text/json, ...); the API speaks JSON.
            foreach (var response in operation.Responses.Values.OfType<OpenApiResponse>()) KeepJsonOnly(response.Content);
            if (operation.RequestBody is OpenApiRequestBody body) KeepJsonOnly(body.Content);

            var requirement = new OpenApiSecurityRequirement();
            if (!anonymous) requirement[new OpenApiSecuritySchemeReference(CookieScheme, context.Document)] = new List<string>();
            if (mutating) requirement[new OpenApiSecuritySchemeReference(AntiforgeryScheme, context.Document)] = new List<string>();
            // An empty list means "no authentication" (anonymous reads such as /settings).
            operation.Security = requirement.Count > 0 ? new List<OpenApiSecurityRequirement> { requirement } : new List<OpenApiSecurityRequirement>();

            return Task.CompletedTask;
        }

        private static void KeepJsonOnly(IDictionary<string, OpenApiMediaType> content)
        {
            if (content == null || !content.ContainsKey(Json)) return;
            foreach (var mediaType in content.Keys.Where(k => k != Json && k != "multipart/form-data").ToList()) content.Remove(mediaType);
        }

        // ------------------------------------------------------------------ schemas

        private static Task DescribeSchemaAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
        {
            // The JSON options also read numbers written as strings ("5"); the API writes numbers,
            // so the document describes plain numbers.
            if (schema.Type is JsonSchemaType type && type.HasFlag(JsonSchemaType.String) &&
                (type.HasFlag(JsonSchemaType.Integer) || type.HasFlag(JsonSchemaType.Number)))
            {
                schema.Type = type & ~JsonSchemaType.String;
                schema.Pattern = null;
            }

            // Request bodies are records, so every constructor parameter would be listed as required;
            // the API binds a missing property as null / default and validates it itself.
            if (context.JsonPropertyInfo == null && context.JsonTypeInfo.Type.Name.EndsWith("Request", StringComparison.Ordinal))
            {
                schema.Required = null;
            }

            var attribute = context.JsonPropertyInfo?.AttributeProvider?
                .GetCustomAttributes(typeof(ApiEnumAttribute), inherit: true)
                .OfType<ApiEnumAttribute>()
                .FirstOrDefault();
            if (attribute == null) return Task.CompletedTask;

            var values = attribute.Values.Select(v => (JsonNode)JsonValue.Create(v)).ToList();
            if (schema.Type.HasValue && schema.Type.Value.HasFlag(JsonSchemaType.Null)) values.Add(null);
            schema.Enum = values;
            string list = string.Join(", ", attribute.Values.Select(v => $"`{v}`"));
            schema.Description = string.IsNullOrEmpty(schema.Description)
                ? $"One of {list} (matched case-insensitively)."
                : $"{schema.Description} One of {list} (matched case-insensitively).";
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Error statuses an action can answer beyond the ones <see cref="ApiOpenApi"/> adds for every
    /// action of its kind (400 for input, 401 when signed in, 404 with path parameters, 429 when
    /// rate limited, 500). Documentation only.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
    public sealed class ApiErrorsAttribute : Attribute
    {
        public ApiErrorsAttribute(params int[] statuses) => Statuses = statuses;
        public IReadOnlyList<int> Statuses { get; }
    }

    /// <summary>
    /// The action reads one file from a <c>multipart/form-data</c> body (<see cref="Field"/>) itself,
    /// without model binding. Documentation only: it doesn't restrict the request's content type.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class ApiFileUploadAttribute : Attribute
    {
        public ApiFileUploadAttribute(string field) => Field = field;
        public string Field { get; }
    }

    /// <summary>
    /// A string property that carries an enumeration by name: the document lists its accepted values
    /// (the same spelling the API returns; input is matched case-insensitively, see
    /// <see cref="ApiConventions.TryParseApiEnum{T}"/>). Documentation only.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class ApiEnumAttribute : Attribute
    {
        public ApiEnumAttribute(Type enumType)
        {
            Values = Enum.GetValues(enumType).Cast<Enum>()
                .Select(v => v is UserDatabaseTypes access ? ApiAccess.ToApi(access) : ApiConventions.ToApiString(v))
                .ToList();
        }

        public IReadOnlyList<string> Values { get; }
    }
}
