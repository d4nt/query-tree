using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QueryTree.Migrations
{
    /// <inheritdoc />
    public partial class SshHostKeyFingerprint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The migrations are generated against SQLite; on SQL Server (a legacy database
            // upgraded by LegacySchemaUpgrade) TEXT would be the deprecated text type.
            migrationBuilder.AddColumn<string>(
                name: "SshHostKeyFingerprint",
                table: "DatabaseConnections",
                type: migrationBuilder.IsSqlServer() ? "nvarchar(max)" : "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SshHostKeyFingerprint",
                table: "DatabaseConnections");
        }
    }
}
