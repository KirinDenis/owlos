using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Owlos.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class FirmwareUpdates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "signer",
                table: "things",
                type: "character varying(22)",
                maxLength: 22,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "firmware_updates",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    thing_id = table.Column<Guid>(type: "uuid", nullable: false),
                    build_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    from_version = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    size = table.Column<long>(type: "bigint", nullable: false),
                    sent = table.Column<long>(type: "bigint", nullable: false),
                    words = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    created = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_firmware_updates", x => x.id);
                    table.CheckConstraint("firmware_updates_state", "state IN ('waiting', 'sending', 'written', 'running', 'went_back', 'refused', 'failed')");
                    table.ForeignKey(
                        name: "FK_firmware_updates_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "firmware_updates_thing",
                table: "firmware_updates",
                columns: new[] { "thing_id", "created" });

            migrationBuilder.CreateIndex(
                name: "IX_firmware_updates_owner_id",
                table: "firmware_updates",
                column: "owner_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "firmware_updates");

            migrationBuilder.DropColumn(
                name: "signer",
                table: "things");
        }
    }
}
