using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace QueryTree.Models
{
    public class ApplicationDbContext : IdentityDbContext
    {
        public ApplicationDbContext(DbContextOptions options) : base(options)
        {
        }

        public DbSet<DatabaseConnection> DatabaseConnections { get; set; }
        public DbSet<SshKeyFile> SshKeyFiles { get; set; }
        public DbSet<Query> Queries { get; set; }
        public DbSet<UserDatabaseConnection> UserDatabaseConnections { get; set; }
        public DbSet<Organisation> Organisations { get; set; }
        public DbSet<OrganisationInvite> OrganisationInvites { get; set; }
        public DbSet<ScheduledReport> ScheduledReports { get; set; }
        public DbSet<ApplicationUser> ApplicationUsers { get; set; }
        public DbSet<Secret> Secrets { get; set; }

        /// <summary>
        /// The options for the SQL Server data store (<c>Customization:DataStore</c> =
        /// <c>MSSqlServer</c>). The migrations in <c>Web/Migrations</c> are generated against
        /// SQLite, so their model snapshot names SQLite column types (<c>TEXT</c>,
        /// <c>INTEGER</c>); under SQL Server, EF Core sees that as model changes no migration
        /// covers, and <c>Migrate()</c> stops with <c>PendingModelChangesWarning</c> before
        /// applying anything. That warning is not an error here (SQLite, where the migrations
        /// are made, still enforces it). See docs/upgrading.md.
        /// </summary>
        public static DbContextOptionsBuilder UseSqlServerDataStore(DbContextOptionsBuilder options, string connectionString) =>
            options.UseSqlServer(connectionString)
                .ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);
        }
    }
}
