using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legacy5xSqlServer.Migrations.Leaving
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "batch_lines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DepotId = table.Column<int>(type: "int", nullable: false),
                    Tag = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_batch_lines", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "broken_strings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DepotId = table.Column<int>(type: "int", nullable: false),
                    Tag = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_broken_strings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "continued_lines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DepotId = table.Column<int>(type: "int", nullable: false),
                    Tag = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_continued_lines", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "terminated",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DepotId = table.Column<int>(type: "int", nullable: false),
                    Tag = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_terminated", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "words_of_a_drop",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DepotId = table.Column<int>(type: "int", nullable: false),
                    Tag = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_words_of_a_drop", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_batch_line",
                table: "batch_lines",
                column: "DepotId",
                filter: "[DepotId] > 1 /*\nGO\n*/ AND [DepotId] < 9");

            migrationBuilder.CreateIndex(
                name: "ix_broken_string",
                table: "broken_strings",
                column: "DepotId",
                filter: "[Tag] <> N'a\nb'");

            migrationBuilder.CreateIndex(
                name: "ix_continued_line",
                table: "continued_lines",
                column: "DepotId",
                filter: "[DepotId] > 1 /* \\\n */ AND [DepotId] < 9");

            migrationBuilder.CreateIndex(
                name: "ix_terminated",
                table: "terminated",
                column: "DepotId",
                filter: "[Tag] IS NULL;");

            migrationBuilder.CreateIndex(
                name: "ix_words_of_a_drop",
                table: "words_of_a_drop",
                column: "DepotId",
                filter: "[DepotId] > 1 /* drop if exists */");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "batch_lines");

            migrationBuilder.DropTable(
                name: "broken_strings");

            migrationBuilder.DropTable(
                name: "continued_lines");

            migrationBuilder.DropTable(
                name: "terminated");

            migrationBuilder.DropTable(
                name: "words_of_a_drop");
        }
    }
}
