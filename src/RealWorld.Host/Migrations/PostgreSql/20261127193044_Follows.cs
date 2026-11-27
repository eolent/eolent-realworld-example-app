using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealWorld.Host.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class Follows : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conduit_follows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    FollowerId = table.Column<Guid>(type: "uuid", nullable: false),
                    FolloweeId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_follows", x => x.Id);
                    table.CheckConstraint("ck_conduit_follows_not_self", "\"FollowerId\" <> \"FolloweeId\"");
                    table.ForeignKey(
                        name: "FK_conduit_follows_conduit_accounts_FolloweeId",
                        column: x => x.FolloweeId,
                        principalTable: "conduit_accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_conduit_follows_conduit_accounts_FollowerId",
                        column: x => x.FollowerId,
                        principalTable: "conduit_accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_follows_FolloweeId",
                table: "conduit_follows",
                column: "FolloweeId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_follows_FollowerId",
                table: "conduit_follows",
                column: "FollowerId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_follows_TenantId",
                table: "conduit_follows",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_follows_TenantId_FolloweeId",
                table: "conduit_follows",
                columns: new[] { "TenantId", "FolloweeId" });

            migrationBuilder.CreateIndex(
                name: "ux_conduit_follows_pair",
                table: "conduit_follows",
                columns: new[] { "TenantId", "FollowerId", "FolloweeId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conduit_follows");
        }
    }
}
