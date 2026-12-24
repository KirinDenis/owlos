using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Owlos.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ThingLeft : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "left_at",
                table: "things",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "left_at",
                table: "things");
        }
    }
}
