using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGS.DbContext.Migrations
{
    /// <inheritdoc />
    public partial class AddAtomicEvaluationReruns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AtomicEvaluationJobs_DocumentId",
                table: "AtomicEvaluationJobs");

            migrationBuilder.AddColumn<Guid>(
                name: "PreviousJobId",
                table: "AtomicEvaluationJobs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_DocumentId",
                table: "AtomicEvaluationJobs",
                column: "DocumentId");

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_InitialDocument",
                table: "AtomicEvaluationJobs",
                column: "DocumentId",
                unique: true,
                filter: "\"PreviousJobId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_PreviousJobId",
                table: "AtomicEvaluationJobs",
                column: "PreviousJobId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AtomicEvaluationJobs_AtomicEvaluationJobs_PreviousJobId",
                table: "AtomicEvaluationJobs",
                column: "PreviousJobId",
                principalTable: "AtomicEvaluationJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AtomicEvaluationJobs_AtomicEvaluationJobs_PreviousJobId",
                table: "AtomicEvaluationJobs");

            migrationBuilder.DropIndex(
                name: "IX_AtomicEvaluationJobs_DocumentId",
                table: "AtomicEvaluationJobs");

            migrationBuilder.DropIndex(
                name: "IX_AtomicEvaluationJobs_InitialDocument",
                table: "AtomicEvaluationJobs");

            migrationBuilder.DropIndex(
                name: "IX_AtomicEvaluationJobs_PreviousJobId",
                table: "AtomicEvaluationJobs");

            migrationBuilder.DropColumn(
                name: "PreviousJobId",
                table: "AtomicEvaluationJobs");

            migrationBuilder.CreateIndex(
                name: "IX_AtomicEvaluationJobs_DocumentId",
                table: "AtomicEvaluationJobs",
                column: "DocumentId",
                unique: true);
        }
    }
}
