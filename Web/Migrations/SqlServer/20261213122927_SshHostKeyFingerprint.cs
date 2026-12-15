using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QueryTree.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class SshHostKeyFingerprint : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SshHostKeyFingerprint",
                table: "DatabaseConnections",
                type: "nvarchar(max)",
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
