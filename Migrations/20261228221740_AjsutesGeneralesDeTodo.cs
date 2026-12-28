using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace IglesiaBackend.Migrations
{
    /// <inheritdoc />
    public partial class AjsutesGeneralesDeTodo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    v_constraint_name text;
                BEGIN
                    SELECT tc.constraint_name
                    INTO v_constraint_name
                    FROM information_schema.table_constraints tc
                    JOIN information_schema.key_column_usage kcu
                    ON tc.constraint_name = kcu.constraint_name
                    AND tc.table_schema = kcu.table_schema
                    WHERE tc.table_schema = 'public'
                    AND tc.table_name = 'organization_members'
                    AND tc.constraint_type = 'FOREIGN KEY'
                    AND kcu.column_name = 'member_id'
                    LIMIT 1;

                    IF v_constraint_name IS NOT NULL THEN
                        EXECUTE format('ALTER TABLE public.organization_members DROP CONSTRAINT %I', v_constraint_name);
                    END IF;
                END $$;
            """);

            migrationBuilder.Sql("DROP INDEX IF EXISTS ix_registry_events_event_id;");
            
            migrationBuilder.AddColumn<bool>(
                name: "must_change_password",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_no_meeting",
                table: "registry_events",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "no_meeting_reason",
                table: "registry_events",
                type: "character varying(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "organization_structure_id",
                table: "registry_events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "is_church_root",
                table: "organization_types",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "module_helps",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    module_key = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    steps_json = table.Column<JsonDocument>(type: "jsonb", nullable: false),
                    faq_json = table.Column<JsonDocument>(type: "jsonb", nullable: true),
                    video_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    create_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    id_user_create_at = table.Column<int>(type: "integer", nullable: true),
                    update_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    id_user_update_at = table.Column<int>(type: "integer", nullable: true),
                    is_deleted = table.Column<bool>(type: "boolean", nullable: false),
                    deleted_at = table.Column<DateTime>(type: "timestamp without time zone", nullable: true),
                    id_user_deleted_at = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_module_helps", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_users_username_unique",
                table: "users",
                column: "username",
                unique: true,
                filter: "is_deleted = false");

            migrationBuilder.CreateIndex(
                name: "ix_registry_events_organization_structure_id",
                table: "registry_events",
                column: "organization_structure_id");

            migrationBuilder.CreateIndex(
                name: "ix_registry_events_submission_lookup",
                table: "registry_events",
                columns: new[] { "event_id", "record_type_id", "leader_id", "registry_date" });
            
            migrationBuilder.Sql("""
                UPDATE members
                SET document = NULL
                WHERE document IS NOT NULL AND TRIM(document) = '';
            """);

            migrationBuilder.CreateIndex(
                name: "ix_members_document_unique",
                table: "members",
                column: "document",
                unique: true,
                filter: "document IS NOT NULL AND is_deleted = false");

            migrationBuilder.CreateIndex(
                name: "ix_members_full_name",
                table: "members",
                columns: new[] { "first_name", "last_name" });

            migrationBuilder.CreateIndex(
                name: "ix_module_helps_module_key_unique",
                table: "module_helps",
                column: "module_key",
                unique: true,
                filter: "is_deleted = false");

            migrationBuilder.AddForeignKey(
                name: "fk_organization_members_members_member_id",
                table: "organization_members",
                column: "member_id",
                principalTable: "members",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_registry_events_organization_structures_organization_struct",
                table: "registry_events",
                column: "organization_structure_id",
                principalTable: "organization_structures",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_organization_members_members_member_id",
                table: "organization_members");

            migrationBuilder.DropForeignKey(
                name: "fk_registry_events_organization_structures_organization_struct",
                table: "registry_events");

            migrationBuilder.DropTable(
                name: "module_helps");

            migrationBuilder.DropIndex(
                name: "ix_users_username_unique",
                table: "users");

            migrationBuilder.DropIndex(
                name: "ix_registry_events_organization_structure_id",
                table: "registry_events");

            migrationBuilder.DropIndex(
                name: "ix_registry_events_submission_lookup",
                table: "registry_events");

            migrationBuilder.DropIndex(
                name: "ix_members_document_unique",
                table: "members");

            migrationBuilder.DropIndex(
                name: "ix_members_full_name",
                table: "members");

            migrationBuilder.DropColumn(
                name: "must_change_password",
                table: "users");

            migrationBuilder.DropColumn(
                name: "is_no_meeting",
                table: "registry_events");

            migrationBuilder.DropColumn(
                name: "no_meeting_reason",
                table: "registry_events");

            migrationBuilder.DropColumn(
                name: "organization_structure_id",
                table: "registry_events");

            migrationBuilder.DropColumn(
                name: "is_church_root",
                table: "organization_types");

            migrationBuilder.CreateIndex(
                name: "ix_registry_events_event_id",
                table: "registry_events",
                column: "event_id");

            migrationBuilder.AddForeignKey(
                name: "fk_organization_members_members_member_id",
                table: "organization_members",
                column: "member_id",
                principalTable: "members",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
