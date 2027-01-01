#nullable enable
using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// The optional privacy/terms link on the sign-in and register pages
    /// (<c>Customization:PrivacyLinkUrl</c> and <c>PrivacyLinkText</c>, see docs/customizing.md).
    /// </summary>
    public static class PrivacyLink
    {
        public const string DefaultText = "Privacy policy";

        private static readonly Regex Scheme = new("^[a-z][a-z0-9+.-]*:", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The configured address, or null when it's unset or isn't an http(s) or relative URL
        /// (so a <c>javascript:</c> address, say, never reaches the page).
        /// </summary>
        public static string? Url(CustomizationConfiguration? customization)
        {
            var url = customization?.PrivacyLinkUrl?.Trim();
            if (string.IsNullOrEmpty(url)) return null;

            // Browsers drop tabs and line breaks inside a URL, so "java\tscript:" has a scheme after
            // all, and read a backslash as a slash.
            if (url.Any(c => char.IsControl(c) || c == '\\')) return null;

            // "//host/path" is protocol-relative: it leaves the site, so it isn't a path in the app.
            if (url.StartsWith("//", StringComparison.Ordinal)) return null;

            // Not Uri.TryCreate alone: on Linux it reads "/privacy" as an absolute file: address.
            if (!Scheme.IsMatch(url)) return url;
            return Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
                ? url
                : null;
        }

        /// <summary>The link's text (<see cref="DefaultText"/> when unset), or null when there is no link.</summary>
        public static string? Text(CustomizationConfiguration? customization)
        {
            if (Url(customization) == null) return null;
            var text = customization?.PrivacyLinkText?.Trim();
            return string.IsNullOrEmpty(text) ? DefaultText : text;
        }

        /// <summary>Tells the operator, at startup, why a configured link isn't shown.</summary>
        public static void WarnIfRejected(CustomizationConfiguration? customization, ILogger? logger)
        {
            if (!string.IsNullOrWhiteSpace(customization?.PrivacyLinkUrl) && Url(customization) == null)
            {
                logger?.LogWarning("Customization:PrivacyLinkUrl is ignored: it must be an http(s) address or a path inside the app.");
            }
        }
    }
}
