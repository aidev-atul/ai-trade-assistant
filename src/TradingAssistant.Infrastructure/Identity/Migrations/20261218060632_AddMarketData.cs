using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TradingAssistant.Infrastructure.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddMarketData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "market_candles",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    CanonicalSymbol = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Interval = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    OpenTime = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CloseTime = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FirstTickAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastTickAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Open = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    High = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    Low = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    Close = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    Volume = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    TickCount = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_market_candles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "market_data_providers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Transport = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    EncryptedCredentials = table.Column<string>(type: "text", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastConnectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastTickAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_market_data_providers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "market_data_service_logs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Level = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    Event = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_market_data_service_logs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "market_instruments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CanonicalSymbol = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ProviderSymbol = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ProviderInstrumentId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_market_instruments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "market_ticks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CanonicalSymbol = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ProviderInstrumentId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ObservedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReceivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Price = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: true),
                    CumulativeVolume = table.Column<decimal>(type: "numeric(24,10)", precision: 24, scale: 10, nullable: true),
                    ExternalId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    IsAggregated = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_market_ticks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_market_candles_CanonicalSymbol_Interval_OpenTime",
                table: "market_candles",
                columns: new[] { "CanonicalSymbol", "Interval", "OpenTime" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_market_data_providers_Provider",
                table: "market_data_providers",
                column: "Provider",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_market_data_service_logs_OccurredAt",
                table: "market_data_service_logs",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_market_instruments_CanonicalSymbol",
                table: "market_instruments",
                column: "CanonicalSymbol");

            migrationBuilder.CreateIndex(
                name: "IX_market_instruments_Provider_ProviderInstrumentId",
                table: "market_instruments",
                columns: new[] { "Provider", "ProviderInstrumentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_market_ticks_CanonicalSymbol_ObservedAt",
                table: "market_ticks",
                columns: new[] { "CanonicalSymbol", "ObservedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_market_ticks_IsAggregated_Id",
                table: "market_ticks",
                columns: new[] { "IsAggregated", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_market_ticks_Provider_ProviderInstrumentId_ExternalId",
                table: "market_ticks",
                columns: new[] { "Provider", "ProviderInstrumentId", "ExternalId" },
                unique: true,
                filter: "\"ExternalId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_market_ticks_ReceivedAt",
                table: "market_ticks",
                column: "ReceivedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "market_candles");

            migrationBuilder.DropTable(
                name: "market_data_providers");

            migrationBuilder.DropTable(
                name: "market_data_service_logs");

            migrationBuilder.DropTable(
                name: "market_instruments");

            migrationBuilder.DropTable(
                name: "market_ticks");
        }
    }
}
