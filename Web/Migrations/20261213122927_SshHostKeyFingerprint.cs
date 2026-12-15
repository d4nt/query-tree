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
            // SQLite only: SQL Server has its own copy of this migration (Migrations/SqlServer).
            migrationBuilder.AddColumn<string>(
                name: "SshHostKeyFingerprint",
                table: "DatabaseConnections",
                type: "TEXT",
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
