namespace QueryTree.Managers
{
    /// <summary>
    /// Email addresses are compared case-insensitively. Invitation emails are stored
    /// normalised (trimmed, lower case) so lookups behave the same on every data store
    /// (SQLite compares case-sensitively, SQL Server usually doesn't). Rows written before
    /// this was done may be mixed case, so queries compare against <c>InviteEmail.ToLower()</c>.
    /// </summary>
    public static class Emails
    {
        public static string Normalize(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();
    }
}
