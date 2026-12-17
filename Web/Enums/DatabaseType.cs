using System;
using System.ComponentModel.DataAnnotations;

namespace QueryTree.Enums
{
    public enum DatabaseType 
    { 
        MySQL = 0, 
        [Display(Name = "SQL Server")]
        SQLServer = 1,
        PostgreSQL = 3,
        // 2 is unused (never renumber: stored connections and the Engine's DatabaseType share these values).
        Snowflake = 4
    }
}