using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Owlos.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class Boards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "board_wiring_crc",
                table: "things",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<string>(
                name: "chip",
                table: "things",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<byte[]>(
                name: "declared",
                table: "things",
                type: "bytea",
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<long>(
                name: "declared_crc",
                table: "things",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "hello_boot",
                table: "things",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "hello_count",
                table: "things",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<byte[]>(
                name: "key_box",
                table: "things",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "last_reset",
                table: "things",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "mac",
                table: "things",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "wiring",
                table: "things",
                type: "jsonb",
                nullable: false,
                defaultValueSql: "'[]'::jsonb");

            migrationBuilder.AddColumn<long>(
                name: "wiring_crc",
                table: "things",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "dashboards",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    columns = table.Column<int>(type: "integer", nullable: false),
                    tiles = table.Column<string>(type: "jsonb", nullable: false),
                    created = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dashboards", x => x.id);
                    table.ForeignKey(
                        name: "FK_dashboards_users_owner_id",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "thing_links",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    thing_id = table.Column<Guid>(type: "uuid", nullable: false),
                    began = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_heard = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "text", nullable: false),
                    boot = table.Column<long>(type: "bigint", nullable: false),
                    restarted = table.Column<bool>(type: "boolean", nullable: false),
                    reset = table.Column<string>(type: "text", nullable: false),
                    firmware = table.Column<string>(type: "text", nullable: false),
                    gateway_id = table.Column<Guid>(type: "uuid", nullable: true),
                    ssid = table.Column<string>(type: "text", nullable: false),
                    bssid = table.Column<string>(type: "text", nullable: false),
                    channel = table.Column<int>(type: "integer", nullable: false),
                    ip = table.Column<string>(type: "text", nullable: false),
                    rssi = table.Column<int>(type: "integer", nullable: false),
                    packets = table.Column<long>(type: "bigint", nullable: false),
                    retries = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_thing_links", x => x.id);
                    table.CheckConstraint("thing_links_end_reason", "end_reason IN ('', 'silent', 'bye', 'restarted', 'rejoined', 'server_stopped', 'key_changed', 'dropped')");
                    table.ForeignKey(
                        name: "FK_thing_links_things_gateway_id",
                        column: x => x.gateway_id,
                        principalTable: "things",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_thing_links_things_thing_id",
                        column: x => x.thing_id,
                        principalTable: "things",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "screens",
                columns: table => new
                {
                    thing_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<string>(type: "text", nullable: false),
                    dashboard_id = table.Column<Guid>(type: "uuid", nullable: true),
                    updated = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_screens", x => new { x.thing_id, x.device_id });
                    table.ForeignKey(
                        name: "FK_screens_dashboards_dashboard_id",
                        column: x => x.dashboard_id,
                        principalTable: "dashboards",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_screens_things_thing_id",
                        column: x => x.thing_id,
                        principalTable: "things",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "dashboards_owner",
                table: "dashboards",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "screens_dashboard",
                table: "screens",
                column: "dashboard_id");

            migrationBuilder.CreateIndex(
                name: "IX_thing_links_gateway_id",
                table: "thing_links",
                column: "gateway_id");

            migrationBuilder.CreateIndex(
                name: "thing_links_ended",
                table: "thing_links",
                column: "ended");

            migrationBuilder.CreateIndex(
                name: "thing_links_open",
                table: "thing_links",
                column: "thing_id",
                filter: "ended IS NULL");

            migrationBuilder.CreateIndex(
                name: "thing_links_thing_began",
                table: "thing_links",
                columns: new[] { "thing_id", "began" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "screens");

            migrationBuilder.DropTable(
                name: "thing_links");

            migrationBuilder.DropTable(
                name: "dashboards");

            migrationBuilder.DropColumn(
                name: "board_wiring_crc",
                table: "things");

            migrationBuilder.DropColumn(
                name: "chip",
                table: "things");

            migrationBuilder.DropColumn(
                name: "declared",
                table: "things");

            migrationBuilder.DropColumn(
                name: "declared_crc",
                table: "things");

            migrationBuilder.DropColumn(
                name: "hello_boot",
                table: "things");

            migrationBuilder.DropColumn(
                name: "hello_count",
                table: "things");

            migrationBuilder.DropColumn(
                name: "key_box",
                table: "things");

            migrationBuilder.DropColumn(
                name: "last_reset",
                table: "things");

            migrationBuilder.DropColumn(
                name: "mac",
                table: "things");

            migrationBuilder.DropColumn(
                name: "wiring",
                table: "things");

            migrationBuilder.DropColumn(
                name: "wiring_crc",
                table: "things");
        }
    }
}
