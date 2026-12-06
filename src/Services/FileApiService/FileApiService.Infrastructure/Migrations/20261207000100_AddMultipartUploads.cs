using FileApiService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace FileApiService.Infrastructure.Migrations;

[DbContext(typeof(Context))]
[Migration("20261207000100_AddMultipartUploads")]
public sealed class AddMultipartUploads : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>("IsMultipart", "Item", nullable: false, defaultValue: false);

        migrationBuilder.Sql("""
            CREATE TABLE multipart_uploads (
                id uuid PRIMARY KEY,
                file_id uuid NOT NULL UNIQUE,
                owner_id uuid NOT NULL,
                total_size bigint NOT NULL CHECK (total_size BETWEEN 0 AND 5368709120),
                content_type text NOT NULL,
                expires_at timestamptz NOT NULL,
                s3_upload_id text,
                parts jsonb NOT NULL DEFAULT '{}',
                state smallint NOT NULL DEFAULT 0 CHECK (state BETWEEN 0 AND 3),
                notified boolean NOT NULL DEFAULT false,
                finished_at timestamptz
            );
            CREATE INDEX multipart_expiration ON multipart_uploads (expires_at) WHERE state = 0;
            CREATE INDEX multipart_notifications ON multipart_uploads (finished_at)
                WHERE state IN (1, 2) AND NOT notified;
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TABLE multipart_uploads;");
        migrationBuilder.DropColumn("IsMultipart", "Item");
    }
}
