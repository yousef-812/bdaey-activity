using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bdaey.Api.Migrations
{
    /// <inheritdoc />
    public partial class OneLockForBothSteps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "totp_failed_count",
                table: "platform_admins");

            migrationBuilder.DropColumn(
                name: "totp_locked_until",
                table: "platform_admins");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "totp_failed_count",
                table: "platform_admins",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "totp_locked_until",
                table: "platform_admins",
                type: "timestamp with time zone",
                nullable: true);
        }
    }
}
