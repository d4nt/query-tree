using System;
using QueryTree.Models;

namespace QueryTree.Managers
{
    /// <summary>What an action needs to be allowed to do on a database.</summary>
    public enum DatabaseAccess
    {
        /// <summary>See the database and run its reports (any role).</summary>
        View,
        /// <summary>Create, edit and schedule reports (Admin or Report Builder).</summary>
        BuildReports,
        /// <summary>Edit or delete the connection and manage who has access (Admin).</summary>
        Admin
    }

    public class PermissionMgr
    {
        /// <summary>
        /// Whether a role allows <paramref name="need"/>. Members of the database's own
        /// organisation count as <see cref="UserDatabaseTypes.Admin"/> (a long-standing rule).
        /// </summary>
        public static bool Allows(UserDatabaseTypes role, DatabaseAccess need) => need switch
        {
            DatabaseAccess.View => true,
            DatabaseAccess.BuildReports => role == UserDatabaseTypes.Admin || role == UserDatabaseTypes.ReportBuilder,
            DatabaseAccess.Admin => role == UserDatabaseTypes.Admin,
            _ => false
        };
    }
}