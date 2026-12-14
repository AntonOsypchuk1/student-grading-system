using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGS.DbContext.Migrations
{
    public partial class AddAtomicEvaluationBatches : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AtomicEvaluationBatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EntriesJson = table.Column<string>(type: "text", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    RubricVersionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AtomicEvaluationBatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AtomicEvaluationBatches_Assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalTable: "Assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicEvaluationBatches_AtomicRubricVersions_RubricVersionId",
                        column: x => x.RubricVersionId,
                        principalTable: "AtomicRubricVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicEvaluationBatches_Users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationBatches_AssignmentId_CreatedAtUtc",
                table: "AtomicEvaluationBatches",
                columns: new[] { "AssignmentId", "CreatedAtUtc" });
            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationBatches_RequestedByUserId",
                table: "AtomicEvaluationBatches",
                column: "RequestedByUserId");
            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationBatches_RubricVersionId",
                table: "AtomicEvaluationBatches",
                column: "RubricVersionId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Do not silently destroy durable admission receipts/idempotency keys on rollback.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "AtomicEvaluationBatches") THEN
                        RAISE EXCEPTION 'Cannot drop non-empty atomic evaluation batch history.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(name: "AtomicEvaluationBatches");
        }
    }
}
