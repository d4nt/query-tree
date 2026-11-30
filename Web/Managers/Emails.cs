using System.Text.RegularExpressions;

namespace QueryTree.Managers
{
    /// <summary>
    /// Email address rules shared by every endpoint (and mirrored by the SPA's EMAIL_RE in
    /// Web/Client/src/lib/util.ts, so the browser and the server agree).
    ///
    /// Addresses are compared case-insensitively. Invitation emails are stored normalised
    /// (trimmed, lower case) so lookups behave the same on every data store (SQLite compares
    /// case-sensitively, SQL Server usually doesn't). Rows written before this was done may
    /// be mixed case, so queries compare against <c>InviteEmail.ToLower()</c>.
    /// </summary>
    public static class Emails
    {
        private static readonly Regex Shape = new(@"^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.Compiled);

        public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

        /// <summary>Deliberately loose: something@something.tld, no spaces. Delivery is the real test.</summary>
        public static bool IsValid(string? email) => email != null && Shape.IsMatch(email.Trim());
    }
}
