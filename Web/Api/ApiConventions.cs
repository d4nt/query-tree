using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using QueryTree.Enums;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Conventions shared by the versioned JSON API (/api/v1).
    /// - JSON is camelCase with ISO-8601 dates (ASP.NET Core web defaults).
    /// - Enumerations are exposed as lowercase strings (e.g. "daily", "mysql") for readability.
    /// - Errors always use the shape: { "error": { "code", "message", "details"? } }
    /// </summary>
    public static class ApiConventions
    {
        // Error codes
        public const string Unauthorized = "unauthorized";
        public const string NotFound = "not_found";
        public const string Validation = "validation";
        public const string Internal = "internal";
        public const string UpstreamError = "upstream_error";
        /// <summary>A saved report definition that can't be run (422).</summary>
        public const string InvalidDefinition = "invalid_definition";
        /// <summary>A mutation without a valid X-XSRF-TOKEN header (400).</summary>
        public const string Antiforgery = "antiforgery";
        /// <summary>Too many sign-in attempts from one client (429, with Retry-After; see AuthRateLimiting).</summary>
        public const string RateLimited = "rate_limited";

        private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        public sealed record ErrorBody(string Code, string Message, Dictionary<string, string[]>? Details = null);

        /// <summary>Envelope: all API errors are serialised as { "error": { code, message, details? } }.</summary>
        public sealed record ErrorEnvelope(ErrorBody Error);

        public static string ErrorJson(string code, string message, Dictionary<string, string[]>? details = null)
        {
            return JsonSerializer.Serialize(new ErrorEnvelope(new ErrorBody(code, message, details)), JsonOpts);
        }

        public static ErrorEnvelope Envelope(string code, string message, Dictionary<string, string[]>? details = null)
            => new(new ErrorBody(code, message, details));

        /// <summary>Enum values are exposed as their (lowercased) name, e.g. "sqlserver", "daily".</summary>
        public static string ToApiString(Enum value) => value.ToString().ToLowerInvariant();

        /// <summary>
        /// Parses an API string into an enum by name (case-insensitive), returning false when
        /// unmatched. Only member names are accepted: <see cref="Enum.TryParse{TEnum}(string?, bool, out TEnum)"/>
        /// on its own also takes numbers ("99") and comma lists ("1,2"), which would store
        /// values the enum doesn't define.
        /// </summary>
        public static bool TryParseApiEnum<T>(string? value, out T result) where T : struct, Enum
        {
            result = default;
            if (string.IsNullOrWhiteSpace(value)) return false;
            foreach (var name in Enum.GetNames<T>())
            {
                if (string.Equals(name, value.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    result = Enum.Parse<T>(name);
                    return true;
                }
            }
            return false;
        }
    }
}
