using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealWorld.Host.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class CommentsAndFavorites : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "conduit_comment_numbers");

            migrationBuilder.CreateTable(
                name: "conduit_comments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "nextval('conduit_comment_numbers')"),
                    ArticleId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Body = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_comments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_conduit_comments_conduit_accounts_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "conduit_accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_conduit_comments_conduit_articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "conduit_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "conduit_favorites",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_favorites", x => x.Id);
                    table.ForeignKey(
                        name: "FK_conduit_favorites_conduit_accounts_AccountId",
                        column: x => x.AccountId,
                        principalTable: "conduit_accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_conduit_favorites_conduit_articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "conduit_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_ArticleId",
                table: "conduit_comments",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_AuthorId",
                table: "conduit_comments",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_TenantId",
                table: "conduit_comments",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_TenantId_ArticleId_CreatedAt",
                table: "conduit_comments",
                columns: new[] { "TenantId", "ArticleId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_TenantId_CreatedAt",
                table: "conduit_comments",
                columns: new[] { "TenantId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ux_conduit_comments_number",
                table: "conduit_comments",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_conduit_favorites_AccountId",
                table: "conduit_favorites",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_favorites_ArticleId",
                table: "conduit_favorites",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_favorites_TenantId",
                table: "conduit_favorites",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_favorites_TenantId_AccountId",
                table: "conduit_favorites",
                columns: new[] { "TenantId", "AccountId" });

            migrationBuilder.CreateIndex(
                name: "ux_conduit_favorites_pair",
                table: "conduit_favorites",
                columns: new[] { "TenantId", "ArticleId", "AccountId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conduit_comments");

            migrationBuilder.DropTable(
                name: "conduit_favorites");

            migrationBuilder.DropSequence(
                name: "conduit_comment_numbers");
        }
    }
}
