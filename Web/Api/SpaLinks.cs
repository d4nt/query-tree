using System;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;

namespace QueryTree.Api
{
    /// <summary>
    /// Builds links to pages of the React SPA (served from wwwroot) for emails and redirects.
    /// Keeping the routes in one place means emails stay in step with the client router
    /// (Web/Client/src/App.tsx).
    /// </summary>
    public static class SpaLinks
    {
        public static string Report(int queryId) => $"/reports/{queryId}";
        public static string Connection(int connectionId) => $"/databases/{connectionId}";
        public static string Invitations() => "/invitations";
        public static string Register(string email) => $"/register?email={Uri.EscapeDataString(email)}";

        public static string ResetPassword(string email, string code) =>
            $"/reset-password?email={Uri.EscapeDataString(email)}&code={Uri.EscapeDataString(code)}";

        public static string ConfirmEmail(string userId, string code) =>
            $"/confirm-email?userId={Uri.EscapeDataString(userId)}&code={Uri.EscapeDataString(code)}";

        private static readonly Regex LegacyReportLink = new Regex(
            @"/Queries/Details/(\d{1,9})/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Rewrites a report link made by the legacy UI (<c>.../Queries/Details/5</c>, stored in
        /// the Hangfire jobs of schedules saved before the upgrade) to the SPA's report page,
        /// keeping the scheme, host and any sub-folder. Other links are returned unchanged.
        /// </summary>
        public static string UpgradeLegacyLink(string url) =>
            url == null ? null : LegacyReportLink.Replace(url, m => Report(int.Parse(m.Groups[1].Value)), 1);

        public static string Absolute(HttpRequest request, string pathAndQuery)
        {
            if (!pathAndQuery.StartsWith('/')) pathAndQuery = "/" + pathAndQuery;
            return $"{request.Scheme}://{request.Host}{request.PathBase}{pathAndQuery}";
        }
    }
}
