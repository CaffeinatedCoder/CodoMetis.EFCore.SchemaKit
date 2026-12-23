using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legacy5x.Migrations.ForeignKey
{
    /// <inheritdoc />
    public partial class Removed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Visit_Opening_RoomId_During",
                table: "Visit");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE \"Visit\" ADD CONSTRAINT \"FK_Visit_Opening_RoomId_During\" FOREIGN KEY (\"RoomId\", PERIOD \"During\") REFERENCES \"Opening\" (\"RoomId\", PERIOD \"Open\");");
        }
    }
}
