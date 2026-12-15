using Microsoft.EntityFrameworkCore;

namespace QueryTree.Models
{
    /// <summary>
    /// <see cref="ApplicationDbContext"/> on the SQL Server data store (<c>Customization:DataStore</c>
    /// = <c>MSSqlServer</c>). Same model; a type of its own only so that it has its own EF
    /// migrations, generated against SQL Server (<c>Web/Migrations/SqlServer</c>, EF Core's
    /// "multiple context types" approach to migrations for several providers). The migrations in
    /// <c>Web/Migrations</c> are SQLite's. Each SQL Server migration keeps the id of its SQLite
    /// twin, so a database bridged from the legacy QueryTree (<see cref="LegacySchemaUpgrade"/>)
    /// before the two sets were split already has them recorded. Registered as the
    /// <see cref="ApplicationDbContext"/> service (Program.cs); see docs/dev.md for adding migrations.
    /// </summary>
    public class SqlServerApplicationDbContext : ApplicationDbContext
    {
        public SqlServerApplicationDbContext(DbContextOptions<SqlServerApplicationDbContext> options) : base(options)
        {
        }

        /// <summary>The data store's options for <paramref name="connectionString"/>.</summary>
        public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, string connectionString) =>
            options.UseSqlServer(connectionString);

        /// <summary>A context on <paramref name="connectionString"/> (outside dependency injection).</summary>
        public static SqlServerApplicationDbContext Create(string connectionString) =>
            new SqlServerApplicationDbContext((DbContextOptions<SqlServerApplicationDbContext>)
                Configure(new DbContextOptionsBuilder<SqlServerApplicationDbContext>(), connectionString).Options);
    }
}
