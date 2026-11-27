using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealWorld.Host.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class Articles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "conduit_articles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "character varying(129)", maxLength: 129, nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Body = table.Column<string>(type: "character varying(100000)", maxLength: 100000, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_articles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_conduit_articles_conduit_accounts_AuthorId",
                        column: x => x.AuthorId,
                        principalTable: "conduit_accounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "conduit_article_tags",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Tag = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_article_tags", x => x.Id);
                    table.ForeignKey(
                        name: "FK_conduit_article_tags_conduit_articles_ArticleId",
                        column: x => x.ArticleId,
                        principalTable: "conduit_articles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_article_tags_ArticleId",
                table: "conduit_article_tags",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_article_tags_TenantId",
                table: "conduit_article_tags",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_article_tags_TenantId_Tag",
                table: "conduit_article_tags",
                columns: new[] { "TenantId", "Tag" });

            migrationBuilder.CreateIndex(
                name: "ux_conduit_article_tags_pair",
                table: "conduit_article_tags",
                columns: new[] { "TenantId", "ArticleId", "Tag" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_AuthorId",
                table: "conduit_articles",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_TenantId",
                table: "conduit_articles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_TenantId_AuthorId_CreatedAt",
                table: "conduit_articles",
                columns: new[] { "TenantId", "AuthorId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_TenantId_CreatedAt",
                table: "conduit_articles",
                columns: new[] { "TenantId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "ux_conduit_articles_slug",
                table: "conduit_articles",
                columns: new[] { "TenantId", "Slug" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conduit_article_tags");

            migrationBuilder.DropTable(
                name: "conduit_articles");
        }
    }
}
