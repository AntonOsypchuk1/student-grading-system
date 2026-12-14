using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGS.DbContext.Migrations
{
    public partial class AddAtomicGradeReviews : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AtomicGradeReviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApprovedScore = table.Column<double>(type: "double precision", nullable: false),
                    CandidateScore = table.Column<double>(type: "double precision", nullable: false),
                    DecisionsJson = table.Column<string>(type: "text", nullable: false),
                    GradeId = table.Column<Guid>(type: "uuid", nullable: false),
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaxScore = table.Column<double>(type: "double precision", nullable: false),
                    Note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    PublishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PublishedGrade = table.Column<int>(type: "integer", nullable: false),
                    ReviewedByUserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AtomicGradeReviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AtomicGradeReviews_Grades_GradeId",
                        column: x => x.GradeId,
                        principalTable: "Grades",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicGradeReviews_AtomicEvaluationJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "AtomicEvaluationJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicGradeReviews_Users_ReviewedByUserId",
                        column: x => x.ReviewedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AtomicGradeReviews_GradeId",
                table: "AtomicGradeReviews",
                column: "GradeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AtomicGradeReviews_JobId",
                table: "AtomicGradeReviews",
                column: "JobId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AtomicGradeReviews_ReviewedByUserId",
                table: "AtomicGradeReviews",
                column: "ReviewedByUserId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Do not silently detach published grades from their teacher review audit records.
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM "AtomicGradeReviews") THEN
                        RAISE EXCEPTION 'Cannot remove atomic grade review history while published reviews exist.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(name: "AtomicGradeReviews");
        }
    }
}
