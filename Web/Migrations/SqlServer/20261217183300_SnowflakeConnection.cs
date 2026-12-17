using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QueryTree.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class SnowflakeConnection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Account",
                table: "DatabaseConnections",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "DatabaseConnections",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SchemaName",
                table: "DatabaseConnections",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Warehouse",
                table: "DatabaseConnections",
                type: "nvarchar(max)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Account",
                table: "DatabaseConnections");

            migrationBuilder.DropColumn(
                name: "Role",
                table: "DatabaseConnections");

            migrationBuilder.DropColumn(
                name: "SchemaName",
                table: "DatabaseConnections");

            migrationBuilder.DropColumn(
                name: "Warehouse",
                table: "DatabaseConnections");
        }
    }
}
