using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGS.DbContext.Migrations
{
    public partial class AddAssignmentGroups : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AssignmentGroups",
                columns: table => new
                {
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AssignmentGroups", x => new { x.AssignmentId, x.GroupId });
                    table.ForeignKey(
                        name: "FK_AssignmentGroups_Assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalTable: "Assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AssignmentGroups_StudentGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "StudentGroups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AssignmentGroups_GroupId",
                table: "AssignmentGroups",
                column: "GroupId");

            // One set-based statement avoids leaving old assignments without a group.
            migrationBuilder.Sql("""
                INSERT INTO "AssignmentGroups" ("AssignmentId", "GroupId")
                SELECT "Id", "GroupId" FROM "Assignments";
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Assignments_StudentGroups_GroupId",
                table: "Assignments");
            migrationBuilder.DropIndex(name: "IX_Assignments_GroupId", table: "Assignments");
            migrationBuilder.DropColumn(name: "GroupId", table: "Assignments");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The old schema cannot represent shared assignments. Reset a disposable DB instead.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (
                        SELECT a."Id" FROM "Assignments" a
                        LEFT JOIN "AssignmentGroups" g ON g."AssignmentId" = a."Id"
                        GROUP BY a."Id" HAVING COUNT(g."GroupId") <> 1
                    ) THEN
                        RAISE EXCEPTION 'Cannot downgrade assignments with zero or multiple groups.';
                    END IF;
                END $$;
                """);

            migrationBuilder.AddColumn<Guid>(
                name: "GroupId", table: "Assignments", type: "uuid", nullable: true);
            migrationBuilder.Sql("""
                UPDATE "Assignments" a SET "GroupId" = g."GroupId"
                FROM "AssignmentGroups" g WHERE g."AssignmentId" = a."Id";
                """);
            migrationBuilder.AlterColumn<Guid>(
                name: "GroupId", table: "Assignments", type: "uuid", nullable: false,
                oldClrType: typeof(Guid), oldType: "uuid", oldNullable: true);
            migrationBuilder.CreateIndex(name: "IX_Assignments_GroupId", table: "Assignments", column: "GroupId");
            migrationBuilder.AddForeignKey(
                name: "FK_Assignments_StudentGroups_GroupId",
                table: "Assignments", column: "GroupId", principalTable: "StudentGroups",
                principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            migrationBuilder.DropTable(name: "AssignmentGroups");
        }
    }
}
