using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Owlos.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReadingsThingAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "readings_thing_at",
                table: "readings",
                columns: new[] { "thing_id", "at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "readings_thing_at",
                table: "readings");
        }
    }
}
