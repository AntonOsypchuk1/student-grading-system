using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGS.DbContext.Migrations
{
    public partial class RemoveLegacyGradingPersistence : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "GradingCriteria");
            migrationBuilder.DropTable(name: "AnalysisResults");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Recreates the old schema, not the deleted historical data.
            migrationBuilder.CreateTable(
                name: "AnalysisResults",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AreasForImprovement = table.Column<List<string>>(type: "text[]", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    GeneratedSummary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    GradeId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsApproved = table.Column<bool>(type: "boolean", nullable: false),
                    Strengths = table.Column<List<string>>(type: "text[]", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AnalysisResults", x => x.Id);
                    table.ForeignKey("FK_AnalysisResults_Documents_DocumentId", x => x.DocumentId,
                        principalTable: "Documents", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                    table.ForeignKey("FK_AnalysisResults_Grades_GradeId", x => x.GradeId,
                        principalTable: "Grades", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GradingCriteria",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AnalysisResultsId = table.Column<Guid>(type: "uuid", nullable: true),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Description = table.Column<string>(type: "text", nullable: false),
                    MaxGrade = table.Column<double>(type: "double precision", nullable: false),
                    Title = table.Column<string>(type: "text", nullable: false),
                    Weight = table.Column<double>(type: "double precision", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GradingCriteria", x => x.Id);
                    table.ForeignKey("FK_GradingCriteria_AnalysisResults_AnalysisResultsId", x => x.AnalysisResultsId,
                        principalTable: "AnalysisResults", principalColumn: "Id");
                    table.ForeignKey("FK_GradingCriteria_Assignments_AssignmentId", x => x.AssignmentId,
                        principalTable: "Assignments", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex("IX_AnalysisResults_DocumentId", "AnalysisResults", "DocumentId");
            migrationBuilder.CreateIndex("IX_AnalysisResults_GradeId", "AnalysisResults", "GradeId");
            migrationBuilder.CreateIndex("IX_GradingCriteria_AnalysisResultsId", "GradingCriteria", "AnalysisResultsId");
            migrationBuilder.CreateIndex("IX_GradingCriteria_AssignmentId", "GradingCriteria", "AssignmentId");
        }
    }
}
