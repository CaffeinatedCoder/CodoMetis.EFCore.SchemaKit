using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Legacy5xSqlServer.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "fin");

            migrationBuilder.CreateSequence(
                name: "VehicleSequence");

            migrationBuilder.CreateTable(
                name: "accounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Email = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Nick = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    GranteeId = table.Column<int>(type: "int", nullable: false),
                    Rank = table.Column<int>(type: "int", nullable: false),
                    Score = table.Column<int>(type: "int", nullable: true),
                    DeletedOn = table.Column<DateOnly>(type: "date", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Contact_City = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Contact_Fax = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    Contact_Phone = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_accounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "boats",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false, defaultValueSql: "NEXT VALUE FOR [VehicleSequence]"),
                    Plate = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Vin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    OwnerId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_boats", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "cars",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false, defaultValueSql: "NEXT VALUE FOR [VehicleSequence]"),
                    Plate = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Vin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    OwnerId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cars", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ledgers",
                schema: "fin",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BookedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Number = table.Column<int>(type: "int", nullable: true),
                    Memo = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ledgers", x => x.Id)
                        .Annotation("SqlServer:Clustered", false);
                });

            migrationBuilder.CreateTable(
                name: "members",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Handle = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Badge = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    TeamId = table.Column<int>(type: "int", nullable: false),
                    LeftOn = table.Column<DateOnly>(type: "date", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_members", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "vehicles",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false, defaultValueSql: "NEXT VALUE FOR [VehicleSequence]"),
                    Plate = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Vin = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    OwnerId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_vehicles", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_accounts_Contact_City",
                table: "accounts",
                column: "Contact_City");

            migrationBuilder.CreateIndex(
                name: "ux_account_fax",
                table: "accounts",
                column: "Contact_Fax",
                unique: true,
                filter: "[Contact_Fax] IS NOT NULL")
                .Annotation("SqlServer:DataCompression", DataCompressionType.Row)
                .Annotation("SqlServer:FillFactor", 80)
                .Annotation("SqlServer:Include", new[] { "Rank" })
                .Annotation("SqlServer:Online", true)
                .Annotation("SqlServer:SortInTempDb", true);

            migrationBuilder.CreateIndex(
                name: "ux_account_phone",
                table: "accounts",
                column: "Contact_Phone",
                unique: true,
                filter: "[DeletedOn] IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_account_email_active",
                table: "accounts",
                column: "Email",
                unique: true,
                filter: "[DeletedOn] IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_account_email_all",
                table: "accounts",
                column: "Email");

            migrationBuilder.CreateIndex(
                name: "IX_accounts_GranteeId_Kind",
                table: "accounts",
                columns: new[] { "GranteeId", "Kind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_accounts_Kind_Rank",
                table: "accounts",
                columns: new[] { "Kind", "Rank" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_account_nick",
                table: "accounts",
                column: "Nick",
                unique: true,
                filter: "[Nick] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_accounts_Kind_Nick_Score",
                table: "accounts",
                columns: new[] { "Kind", "Nick", "Score" },
                unique: true,
                filter: "[Nick] IS NOT NULL AND [Score] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_account_score_ranked",
                table: "accounts",
                column: "Score",
                unique: true,
                filter: "[Rank] > 0");

            migrationBuilder.CreateIndex(
                name: "IX_accounts_Title_Nick",
                table: "accounts",
                columns: new[] { "Title", "Nick" })
                .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
                .Annotation("SqlServer:FillFactor", 70)
                .Annotation("SqlServer:Include", new[] { "Rank", "Contact_City", "Contact_Phone" })
                .Annotation("SqlServer:Online", true)
                .Annotation("SqlServer:SortInTempDb", true);

            migrationBuilder.CreateIndex(
                name: "ix_account_rank",
                table: "accounts",
                column: "Rank")
                .Annotation("SqlServer:Clustered", false)
                .Annotation("SqlServer:DataCompression", DataCompressionType.None);

            migrationBuilder.CreateIndex(
                name: "ix_account_federated",
                table: "accounts",
                columns: new[] { "GranteeId", "Rank" },
                filter: "[DeletedOn] IS NOT NULL AND [Kind] = 'federated'");

            migrationBuilder.CreateIndex(
                name: "IX_accounts_CreatedAt",
                table: "accounts",
                column: "CreatedAt",
                descending: new[] { true },
                filter: "[Score] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "cx_ledger",
                schema: "fin",
                table: "ledgers",
                columns: new[] { "BookedAt", "Number" },
                unique: true,
                descending: new[] { false, true })
                .Annotation("SqlServer:Clustered", true)
                .Annotation("SqlServer:DataCompression", DataCompressionType.Page)
                .Annotation("SqlServer:FillFactor", 90)
                .Annotation("SqlServer:SortInTempDb", true);

            migrationBuilder.CreateIndex(
                name: "IX_ledgers_Memo",
                schema: "fin",
                table: "ledgers",
                column: "Memo");

            migrationBuilder.CreateIndex(
                name: "IX_members_Handle",
                table: "members",
                column: "Handle",
                unique: true,
                filter: "[LeftOn] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_members_Badge",
                table: "members",
                column: "Badge",
                unique: true,
                filter: "[LeftOn] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_members_TeamId_Handle",
                table: "members",
                columns: new[] { "TeamId", "Handle" },
                unique: true,
                filter: "([TeamId] > 0) AND ([LeftOn] IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_members_TeamId",
                table: "members",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "ux_vehicle_plate",
                table: "vehicles",
                column: "Plate",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_vehicle_plate",
                table: "boats",
                column: "Plate",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_vehicle_plate",
                table: "cars",
                column: "Plate",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_Vin",
                table: "vehicles",
                column: "Vin",
                unique: true,
                filter: "[Vin] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_boats_Vin",
                table: "boats",
                column: "Vin",
                unique: true,
                filter: "[Vin] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_cars_Vin",
                table: "cars",
                column: "Vin",
                unique: true,
                filter: "[Vin] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_vehicles_OwnerId",
                table: "vehicles",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_boats_OwnerId",
                table: "boats",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_cars_OwnerId",
                table: "cars",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "accounts");

            migrationBuilder.DropTable(
                name: "boats");

            migrationBuilder.DropTable(
                name: "cars");

            migrationBuilder.DropTable(
                name: "ledgers",
                schema: "fin");

            migrationBuilder.DropTable(
                name: "members");

            migrationBuilder.DropTable(
                name: "vehicles");

            migrationBuilder.DropSequence(
                name: "VehicleSequence");
        }
    }
}
