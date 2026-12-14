using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGS.DbContext.Migrations
{
    public partial class AddAtomicEvaluationJobs : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AtomicEvaluationJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExtractionPayload = table.Column<byte[]>(type: "bytea", nullable: true),
                    ExtractionSnapshotId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FailureCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FinishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    MaxTokens = table.Column<int>(type: "integer", nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Provider = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ResponsePayload = table.Column<byte[]>(type: "bytea", nullable: true),
                    ReviewBudget = table.Column<int>(type: "integer", nullable: false),
                    RubricVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    StorageId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AtomicEvaluationJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AtomicEvaluationJobs_Assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalTable: "Assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicEvaluationJobs_Documents_DocumentId",
                        column: x => x.DocumentId,
                        principalTable: "Documents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicEvaluationJobs_Users_RequestedByUserId",
                        column: x => x.RequestedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicEvaluationJobs_AtomicRubricVersions_RubricVersionId",
                        column: x => x.RubricVersionId,
                        principalTable: "AtomicRubricVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_AssignmentId",
                table: "AtomicEvaluationJobs",
                column: "AssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_DocumentId",
                table: "AtomicEvaluationJobs",
                column: "DocumentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_RequestedByUserId",
                table: "AtomicEvaluationJobs",
                column: "RequestedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_RubricVersionId",
                table: "AtomicEvaluationJobs",
                column: "RubricVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_Status_CreatedAtUtc",
                table: "AtomicEvaluationJobs",
                columns: new[] { "Status", "CreatedAtUtc" });
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AtomicEvaluationJobs");
        }
    }
}
