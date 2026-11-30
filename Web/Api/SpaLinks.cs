using System;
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

        public static string Absolute(HttpRequest request, string pathAndQuery)
        {
            if (!pathAndQuery.StartsWith('/')) pathAndQuery = "/" + pathAndQuery;
            return $"{request.Scheme}://{request.Host}{request.PathBase}{pathAndQuery}";
        }
    }
}
