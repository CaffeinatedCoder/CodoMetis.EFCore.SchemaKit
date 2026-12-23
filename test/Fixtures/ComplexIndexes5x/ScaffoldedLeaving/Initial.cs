using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

#nullable disable

namespace Legacy5x.Migrations.Leaving
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");

            migrationBuilder.CreateSequence(
                name: "CrateSequence");

            migrationBuilder.CreateSequence(
                name: "LoanSequence");

            migrationBuilder.CreateSequence(
                name: "PalletSequence");

            migrationBuilder.CreateSequence(
                name: "RentalSequence");

            migrationBuilder.CreateTable(
                name: "bookings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    During = table.Column<NpgsqlRange<DateOnly>>(type: "daterange", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bookings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "crates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('\"CrateSequence\"')"),
                    DepotId = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "crates_that_were_sealed_by_customs_before_departure",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('\"CrateSequence\"')"),
                    DepotId = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crates_that_were_sealed_by_customs_before_departure", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "loans_of_tools_that_were_paid_for_in_advance",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('\"LoanSequence\"')"),
                    UnitId = table.Column<int>(type: "integer", nullable: false),
                    During = table.Column<NpgsqlRange<DateOnly>>(type: "daterange", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loans_of_tools_that_were_paid_for_in_advance", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "memos",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_memos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "orders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DepotId = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_orders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "pallets_that_were_built_of_wood_by_the_depot",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('\"PalletSequence\"')"),
                    DepotId = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pallets_that_were_built_of_wood_by_the_depot", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "parcels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Shelf = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parcels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "readings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ДатаПоследнегоИзмененияСостоянияЯ = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_readings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "rentals",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('\"RentalSequence\"')"),
                    UnitId = table.Column<int>(type: "integer", nullable: false),
                    During = table.Column<NpgsqlRange<DateOnly>>(type: "daterange", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rentals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "rentals_of_cars_that_were_booked_through_an_agency",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "nextval('\"RentalSequence\"')"),
                    UnitId = table.Column<int>(type: "integer", nullable: false),
                    During = table.Column<NpgsqlRange<DateOnly>>(type: "daterange", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rentals_of_cars_that_were_booked_through_an_agency", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "sheets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Content = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sheets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "slots",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    During = table.Column<NpgsqlRange<DateOnly>>(type: "daterange", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_slots", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "parcel_labels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    Label = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parcel_labels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_parcel_labels_parcels_Id",
                        column: x => x.Id,
                        principalTable: "parcels",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_crates_by_depot_for_the_inventory_of_the_whole_warehouse",
                table: "crates",
                column: "DepotId");

            migrationBuilder.CreateIndex(
                name: "IX_crates_DepotId_Label",
                table: "crates",
                columns: new[] { "DepotId", "Label" });

            migrationBuilder.CreateIndex(
                name: "ix_memo_text",
                table: "memos",
                column: "Text")
                .Annotation("Relational:Collation", new[] { "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc" });

            migrationBuilder.CreateIndex(
                name: "ix_order_open",
                table: "orders",
                column: "DepotId",
                filter: "\"Label\" IS NULL;");

            migrationBuilder.CreateIndex(
                name: "ix_parcel",
                table: "parcels",
                column: "Id",
                filter: "\"Id\" > 5");

            migrationBuilder.CreateIndex(
                name: "ix_reading_state",
                table: "readings",
                column: "ДатаПоследнегоИзмененияСостоянияЯ");

            migrationBuilder.CreateIndex(
                name: "ix_sheet_null",
                table: "sheets",
                columns: new[] { "CAST(\"Content\" #>> '{Counts,Null}' AS integer)", "__requires_UseNpgsqlComplexIndexes__" })
                .Annotation("CustomIndex:IndexParts", "[{\"e\":true,\"v\":\"CAST(\\u0022Content\\u0022 #\\u003E\\u003E \\u0027{Counts,Null}\\u0027 AS integer)\"}]");

            migrationBuilder.CreateIndex(
                name: "IX_crates_that_were_sealed_by_customs_before_departure_DepotId~",
                table: "crates_that_were_sealed_by_customs_before_departure",
                columns: new[] { "DepotId", "Label" });

            migrationBuilder.CreateIndex(
                name: "ix_crates_by_depot_for_the_inventory_of_the_whole_warehouse_cr~",
                table: "crates_that_were_sealed_by_customs_before_departure",
                column: "DepotId");

            migrationBuilder.CreateIndex(
                name: "ix_pallets_by_depot_for_the_inventory_pallets_that_were_built_~",
                table: "pallets_that_were_built_of_wood_by_the_depot",
                column: "DepotId");

            migrationBuilder.Sql("ALTER TABLE \"bookings\" DROP CONSTRAINT IF EXISTS \"ex_booking\";\nALTER TABLE \"bookings\" ADD CONSTRAINT \"ex_booking\" EXCLUDE USING gist (\"During\" WITH OPERATOR(pg_catalog.&&));");

            migrationBuilder.Sql("ALTER TABLE \"rentals\" DROP CONSTRAINT IF EXISTS \"ex_no_two_rentals_of_one_unit_at_the_same_time\";\nALTER TABLE \"rentals\" ADD CONSTRAINT \"ex_no_two_rentals_of_one_unit_at_the_same_time\" EXCLUDE USING gist (\"UnitId\" WITH =, \"During\" WITH &&);");

            migrationBuilder.Sql("ALTER TABLE \"slots\" DROP CONSTRAINT IF EXISTS \"ex_slot\";\nALTER TABLE \"slots\" ADD CONSTRAINT \"ex_slot\" EXCLUDE USING gist (\"During\" WITH  &&);");

            migrationBuilder.Sql("ALTER TABLE \"loans_of_tools_that_were_paid_for_in_advance\" DROP CONSTRAINT IF EXISTS \"ex_no_two_loans_of_one_unit_at_the_same_time_loans_of_tools_th~\";\nALTER TABLE \"loans_of_tools_that_were_paid_for_in_advance\" ADD CONSTRAINT \"ex_no_two_loans_of_one_unit_at_the_same_time_loans_of_tools_th~\" EXCLUDE USING gist (\"UnitId\" WITH =, \"During\" WITH &&);");

            migrationBuilder.Sql("ALTER TABLE \"rentals_of_cars_that_were_booked_through_an_agency\" DROP CONSTRAINT IF EXISTS \"ex_no_two_rentals_of_one_unit_at_the_same_time_rentals_of_cars~\";\nALTER TABLE \"rentals_of_cars_that_were_booked_through_an_agency\" ADD CONSTRAINT \"ex_no_two_rentals_of_one_unit_at_the_same_time_rentals_of_cars~\" EXCLUDE USING gist (\"UnitId\" WITH =, \"During\" WITH &&);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bookings");

            migrationBuilder.DropTable(
                name: "crates");

            migrationBuilder.DropTable(
                name: "crates_that_were_sealed_by_customs_before_departure");

            migrationBuilder.DropTable(
                name: "loans_of_tools_that_were_paid_for_in_advance");

            migrationBuilder.DropTable(
                name: "memos");

            migrationBuilder.DropTable(
                name: "orders");

            migrationBuilder.DropTable(
                name: "pallets_that_were_built_of_wood_by_the_depot");

            migrationBuilder.DropTable(
                name: "parcel_labels");

            migrationBuilder.DropTable(
                name: "readings");

            migrationBuilder.DropTable(
                name: "rentals");

            migrationBuilder.DropTable(
                name: "rentals_of_cars_that_were_booked_through_an_agency");

            migrationBuilder.DropTable(
                name: "sheets");

            migrationBuilder.DropTable(
                name: "slots");

            migrationBuilder.DropTable(
                name: "parcels");

            migrationBuilder.DropSequence(
                name: "CrateSequence");

            migrationBuilder.DropSequence(
                name: "LoanSequence");

            migrationBuilder.DropSequence(
                name: "PalletSequence");

            migrationBuilder.DropSequence(
                name: "RentalSequence");
        }
    }
}
