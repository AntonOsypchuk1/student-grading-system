using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SGS.DbContext.Migrations
{
    public partial class AddAtomicRubricVersions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AtomicRubricVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublishedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublishedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DefinitionFormat = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DefinitionJson = table.Column<string>(type: "text", nullable: false),
                    DefinitionSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AtomicRubricVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AtomicRubricVersions_Assignments_AssignmentId",
                        column: x => x.AssignmentId,
                        principalTable: "Assignments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AtomicRubricVersions_Users_PublishedByUserId",
                        column: x => x.PublishedByUserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AtomicRubricVersions_AssignmentId_PublishedAtUtc",
                table: "AtomicRubricVersions",
                columns: new[] { "AssignmentId", "PublishedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AtomicRubricVersions_PublishedByUserId",
                table: "AtomicRubricVersions",
                column: "PublishedByUserId");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AtomicRubricVersions");
        }
    }
}
