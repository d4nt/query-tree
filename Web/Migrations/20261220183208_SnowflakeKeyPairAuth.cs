using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QueryTree.Migrations
{
    /// <inheritdoc />
    public partial class SnowflakeKeyPairAuth : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AuthMethod",
                table: "DatabaseConnections",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AuthMethod",
                table: "DatabaseConnections");
        }
    }
}
