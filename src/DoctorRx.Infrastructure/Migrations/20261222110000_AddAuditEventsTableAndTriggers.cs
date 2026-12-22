using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DoctorRx.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditEventsTableAndTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UtcTimestamp = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EventType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    EntityType = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    EntityId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Outcome = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    AppVersion = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Actor = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEvents", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_UtcTimestamp",
                table: "AuditEvents",
                column: "UtcTimestamp");

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_EventType_UtcTimestamp",
                table: "AuditEvents",
                columns: new[] { "EventType", "UtcTimestamp" });

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_prevent_audit_event_update;");
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_prevent_audit_event_update
BEFORE UPDATE ON AuditEvents
FOR EACH ROW
BEGIN
    SELECT RAISE(ABORT, 'AuditEvents are immutable and cannot be modified.');
END;
");

            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_prevent_audit_event_delete;");
            migrationBuilder.Sql(@"
CREATE TRIGGER trg_prevent_audit_event_delete
BEFORE DELETE ON AuditEvents
FOR EACH ROW
BEGIN
    SELECT RAISE(ABORT, 'AuditEvents are immutable and cannot be deleted.');
END;
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_prevent_audit_event_delete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_prevent_audit_event_update;");
            migrationBuilder.DropTable(name: "AuditEvents");
        }
    }
}
