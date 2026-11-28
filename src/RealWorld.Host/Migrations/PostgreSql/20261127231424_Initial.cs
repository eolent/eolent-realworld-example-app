using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealWorld.Host.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateSequence(
                name: "conduit_comment_numbers");

            migrationBuilder.CreateTable(
                name: "conduit_accounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Username = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Bio = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Image = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    PasswordHash = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsModerator = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_accounts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "eolent_audit_entries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActorType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    OnBehalfOfId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Operation = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ResourceType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ResourceId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    TraceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Json = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eolent_audit_entries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "eolent_audit_host_entries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ActorType = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: true),
                    OnBehalfOfId = table.Column<Guid>(type: "uuid", nullable: true),
                    Kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Outcome = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Operation = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ResourceType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ResourceId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    TraceId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Json = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eolent_audit_host_entries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "eolent_idempotency",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Key = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Completed = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ContentType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Location = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ETag = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Body = table.Column<byte[]>(type: "bytea", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eolent_idempotency", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "eolent_outbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Type = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: true),
                    Json = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    DeliveredAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Dead = table.Column<bool>(type: "boolean", nullable: false),
                    LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eolent_outbox", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "eolent_sequences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Current = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_eolent_sequences", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "tenants_pending_administrators",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenants_pending_administrators", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "tenants_released_slugs",
                columns: table => new
                {
                    Slug = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReleasedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenants_released_slugs", x => x.Slug);
                });

            migrationBuilder.CreateTable(
                name: "tenants_tenants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "character varying(63)", maxLength: 63, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SuspendedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tenants_tenants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "conduit_articles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Slug = table.Column<string>(type: "character varying(360)", maxLength: 360, nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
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
                name: "conduit_follows",
                columns: table => new
                {
                    FollowerId = table.Column<Guid>(type: "uuid", nullable: false),
                    FolloweeId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_follows", x => new { x.FollowerId, x.FolloweeId });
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

            migrationBuilder.CreateTable(
                name: "conduit_article_tags",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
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
                    AccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ArticleId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_conduit_favorites", x => new { x.AccountId, x.ArticleId });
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
                name: "IX_conduit_accounts_TenantId",
                table: "conduit_accounts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_accounts_TenantId_CreatedAt",
                table: "conduit_accounts",
                columns: new[] { "TenantId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_accounts_TenantId_Email",
                table: "conduit_accounts",
                columns: new[] { "TenantId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_conduit_accounts_TenantId_IsModerator",
                table: "conduit_accounts",
                columns: new[] { "TenantId", "IsModerator" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_accounts_TenantId_Username",
                table: "conduit_accounts",
                columns: new[] { "TenantId", "Username" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_conduit_article_tags_ArticleId_Position",
                table: "conduit_article_tags",
                columns: new[] { "ArticleId", "Position" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_article_tags_TenantId",
                table: "conduit_article_tags",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_article_tags_TenantId_Name",
                table: "conduit_article_tags",
                columns: new[] { "TenantId", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_AuthorId_CreatedAt",
                table: "conduit_articles",
                columns: new[] { "AuthorId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_TenantId",
                table: "conduit_articles",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_TenantId_CreatedAt",
                table: "conduit_articles",
                columns: new[] { "TenantId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_articles_TenantId_Slug",
                table: "conduit_articles",
                columns: new[] { "TenantId", "Slug" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_ArticleId_CreatedAt",
                table: "conduit_comments",
                columns: new[] { "ArticleId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_AuthorId",
                table: "conduit_comments",
                column: "AuthorId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_Number",
                table: "conduit_comments",
                column: "Number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_TenantId",
                table: "conduit_comments",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_comments_TenantId_CreatedAt",
                table: "conduit_comments",
                columns: new[] { "TenantId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_conduit_favorites_ArticleId",
                table: "conduit_favorites",
                column: "ArticleId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_favorites_TenantId",
                table: "conduit_favorites",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_follows_FolloweeId",
                table: "conduit_follows",
                column: "FolloweeId");

            migrationBuilder.CreateIndex(
                name: "IX_conduit_follows_TenantId",
                table: "conduit_follows",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_entries_ActorId",
                table: "eolent_audit_entries",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_entries_OccurredAt",
                table: "eolent_audit_entries",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_entries_ResourceType_ResourceId",
                table: "eolent_audit_entries",
                columns: new[] { "ResourceType", "ResourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_entries_TenantId",
                table: "eolent_audit_entries",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_entries_TraceId",
                table: "eolent_audit_entries",
                column: "TraceId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_host_entries_ActorId",
                table: "eolent_audit_host_entries",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_host_entries_OccurredAt",
                table: "eolent_audit_host_entries",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_host_entries_ResourceType_ResourceId",
                table: "eolent_audit_host_entries",
                columns: new[] { "ResourceType", "ResourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_eolent_audit_host_entries_TraceId",
                table: "eolent_audit_host_entries",
                column: "TraceId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_idempotency_ExpiresAt",
                table: "eolent_idempotency",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_idempotency_TenantId",
                table: "eolent_idempotency",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_idempotency_TenantId_Subject_Key",
                table: "eolent_idempotency",
                columns: new[] { "TenantId", "Subject", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_eolent_outbox_Dead_DeliveredAt_DueAt",
                table: "eolent_outbox",
                columns: new[] { "Dead", "DeliveredAt", "DueAt" });

            migrationBuilder.CreateIndex(
                name: "IX_eolent_sequences_TenantId",
                table: "eolent_sequences",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_eolent_sequences_TenantId_Key",
                table: "eolent_sequences",
                columns: new[] { "TenantId", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tenants_pending_administrators_CreatedAt",
                table: "tenants_pending_administrators",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_tenants_tenants_CreatedAt",
                table: "tenants_tenants",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_tenants_tenants_Slug",
                table: "tenants_tenants",
                column: "Slug",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "conduit_article_tags");

            migrationBuilder.DropTable(
                name: "conduit_comments");

            migrationBuilder.DropTable(
                name: "conduit_favorites");

            migrationBuilder.DropTable(
                name: "conduit_follows");

            migrationBuilder.DropTable(
                name: "eolent_audit_entries");

            migrationBuilder.DropTable(
                name: "eolent_audit_host_entries");

            migrationBuilder.DropTable(
                name: "eolent_idempotency");

            migrationBuilder.DropTable(
                name: "eolent_outbox");

            migrationBuilder.DropTable(
                name: "eolent_sequences");

            migrationBuilder.DropTable(
                name: "tenants_pending_administrators");

            migrationBuilder.DropTable(
                name: "tenants_released_slugs");

            migrationBuilder.DropTable(
                name: "tenants_tenants");

            migrationBuilder.DropTable(
                name: "conduit_articles");

            migrationBuilder.DropTable(
                name: "conduit_accounts");

            migrationBuilder.DropSequence(
                name: "conduit_comment_numbers");
        }
    }
}
