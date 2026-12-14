using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace QueryTree.Models
{
    // How `dotnet ef` builds each data store's context (docs/dev.md, "Database migrations"),
    // without starting the app. Adding a migration opens no connection.
    //
    // Both are needed: IDesignTimeDbContextFactory<out TContext> is covariant, so with only the
    // SQL Server factory, `--context ApplicationDbContext` would be served by it and SQLite
    // migrations would be generated against SQL Server.

    /// <summary><c>dotnet ef ... --context ApplicationDbContext</c>: SQLite, migrations in <c>Web/Migrations</c>.</summary>
    public class SqliteDesignTimeDbContextFactory : IDesignTimeDbContextFactory<ApplicationDbContext>
    {
        public ApplicationDbContext CreateDbContext(string[] args) =>
            new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite("Filename=querytree.db;").Options);
    }

    /// <summary><c>dotnet ef ... --context SqlServerApplicationDbContext</c>: SQL Server, migrations in <c>Web/Migrations/SqlServer</c>.</summary>
    public class SqlServerDesignTimeDbContextFactory : IDesignTimeDbContextFactory<SqlServerApplicationDbContext>
    {
        public SqlServerApplicationDbContext CreateDbContext(string[] args) =>
            SqlServerApplicationDbContext.Create("Server=localhost;Database=QueryTree;Integrated Security=true;TrustServerCertificate=true");
    }
}
