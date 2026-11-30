using System;
using System.Collections.Generic;
using System.Linq;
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
        /// organisation count as <see cref="UserDatabaseTypes.Admin"/> (legacy rule).
        /// </summary>
        public static bool Allows(UserDatabaseTypes role, DatabaseAccess need) => need switch
        {
            DatabaseAccess.View => true,
            DatabaseAccess.BuildReports => role == UserDatabaseTypes.Admin || role == UserDatabaseTypes.ReportBuilder,
            DatabaseAccess.Admin => role == UserDatabaseTypes.Admin,
            _ => false
        };

        public static List<UserDatabaseTypes> GetDatabasePermissions(DatabaseConnection database, IEnumerable<UserDatabaseConnection> userPermissions)
        {
            List<UserDatabaseTypes> results = new List<UserDatabaseTypes>();
            
            results = userPermissions
                .Where(p => p.DatabaseConnectionID == database.DatabaseConnectionID)
                .Select(p => p.Type)
                .ToList();
            
            return results;
        }

        private static readonly UserDatabaseTypes[] ViewQueryDatabaseTypes = new[]
        {
                UserDatabaseTypes.Admin,
                UserDatabaseTypes.ReportBuilder,
                UserDatabaseTypes.ReportViewer
        };

        private static readonly UserDatabaseTypes[] ModifyQueryDatabaseTypes = new[]
        {
                UserDatabaseTypes.Admin,
                UserDatabaseTypes.ReportBuilder
        };

        public static bool UserCanModifyQuery(IEnumerable<UserDatabaseConnection> userPermissions, DatabaseConnection database)
        {
            var permissions = GetDatabasePermissions(database, userPermissions);

            return permissions.Any(p => ModifyQueryDatabaseTypes.Contains(p));
        }

        public static bool UserCanViewQuery(IEnumerable<UserDatabaseConnection> userPermissions, DatabaseConnection database)
        {
            var permissions = GetDatabasePermissions(database, userPermissions);

            return permissions.Any(p => ViewQueryDatabaseTypes.Contains(p));
        }

        private static readonly UserDatabaseTypes[] ModifyDatabaseTypes = new[]
        {
            UserDatabaseTypes.Admin
        };

        private static readonly UserDatabaseTypes[] ViewDatabaseTypes = new[]
        {
            UserDatabaseTypes.Admin,
            UserDatabaseTypes.ReportBuilder,
            UserDatabaseTypes.ReportViewer
        };

        public static bool UserCanViewDatabase(IEnumerable<UserDatabaseConnection> userPermissions, DatabaseConnection database)
        {
            var permissions = GetDatabasePermissions(database, userPermissions);

            return permissions.Any(p => ViewDatabaseTypes.Contains(p));
        }        

        public static bool UserCanModifyDatabase(IEnumerable<UserDatabaseConnection> userPermissions, DatabaseConnection database)
        {
            var permissions = GetDatabasePermissions(database, userPermissions);

            return permissions.Any(p => ModifyDatabaseTypes.Contains(p));
        }


        private static readonly UserDatabaseTypes[] ManageDatabaseUserTypes = new[]
        {
            UserDatabaseTypes.Admin
        };

        public static bool UserCanManageDatabaseAccess(IEnumerable<UserDatabaseConnection> userPermissions, DatabaseConnection database)
        {
            var permissions = GetDatabasePermissions(database, userPermissions);

            return permissions.Any(p => ManageDatabaseUserTypes.Contains(p));
        }

        public static bool UserCanDeleteDatabase(IEnumerable<UserDatabaseConnection> userPermissions, DatabaseConnection database)
        {
            var permissions = GetDatabasePermissions(database, userPermissions);

            return permissions.Any(p => ModifyDatabaseTypes.Contains(p));
        }

    }
}