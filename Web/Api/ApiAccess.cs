using QueryTree.Models;

namespace QueryTree.Api
{
    /// <summary>
    /// Per-database access types as API strings: "admin", "reportBuilder", "reportViewer"
    /// (the same spelling is accepted on input and returned on output).
    /// </summary>
    public static class ApiAccess
    {
        public static string ToApi(UserDatabaseTypes type) => type switch
        {
            UserDatabaseTypes.Admin => "admin",
            UserDatabaseTypes.ReportBuilder => "reportBuilder",
            UserDatabaseTypes.ReportViewer => "reportViewer",
            _ => type.ToString()
        };

        public static bool TryParse(string? value, out UserDatabaseTypes type)
            => System.Enum.TryParse(value, ignoreCase: true, out type) && System.Enum.IsDefined(type);
    }
}
