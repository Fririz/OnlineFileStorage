using System.Text.Json;
using FileStorageService.Application;
using Npgsql;
using NpgsqlTypes;

namespace FileStorageService.Infrastructure.Multipart;

public sealed class MultipartStore(NpgsqlDataSource dataSource)
{
    public async Task<T> WithLock<T>(Guid id, Guid? ownerId,
        Func<MultipartUpload, CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        await using var connection = await dataSource.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var select = new NpgsqlCommand("""
            SELECT id, file_id, owner_id, total_size, content_type, expires_at, s3_upload_id,
                   parts, state, notified, finished_at
            FROM multipart_uploads WHERE id = @id FOR UPDATE
            """, connection, transaction);
        select.Parameters.AddWithValue("id", id);

        MultipartUpload upload;
        await using (var reader = await select.ExecuteReaderAsync(ct))
        {
            if (!await reader.ReadAsync(ct) || (ownerId.HasValue && reader.GetGuid(2) != ownerId))
                throw new MultipartException(404, "Upload was not found.");

            upload = new MultipartUpload(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2),
                reader.GetInt64(3), reader.GetString(4), reader.GetDateTime(5))
            {
                S3UploadId = reader.IsDBNull(6) ? null : reader.GetString(6),
                Parts = JsonSerializer.Deserialize<Dictionary<int, string>>(reader.GetString(7))!,
                State = (UploadState)reader.GetInt16(8),
                Notified = reader.GetBoolean(9),
                FinishedAt = reader.IsDBNull(10) ? null : reader.GetDateTime(10)
            };
        }

        var result = await operation(upload, ct);
        await using var update = new NpgsqlCommand("""
            UPDATE multipart_uploads SET s3_upload_id = @s3, parts = @parts,
                state = @state, notified = @notified, finished_at = @finished
            WHERE id = @id
            """, connection, transaction);
        update.Parameters.AddWithValue("id", id);
        update.Parameters.AddWithValue("s3", NpgsqlDbType.Text, (object?)upload.S3UploadId ?? DBNull.Value);
        update.Parameters.AddWithValue("parts", NpgsqlDbType.Jsonb, JsonSerializer.Serialize(upload.Parts));
        update.Parameters.AddWithValue("state", (short)upload.State);
        update.Parameters.AddWithValue("notified", upload.Notified);
        update.Parameters.AddWithValue("finished", NpgsqlDbType.TimestampTz, (object?)upload.FinishedAt ?? DBNull.Value);
        await update.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    public async Task<Guid?> FindByFile(Guid fileId, CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("SELECT id FROM multipart_uploads WHERE file_id = @id");
        command.Parameters.AddWithValue("id", fileId);
        return await command.ExecuteScalarAsync(ct) as Guid?;
    }

    public async Task<List<Guid>> FindWork(CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            SELECT id FROM multipart_uploads
            WHERE (state = 0 AND expires_at <= now()) OR (state IN (1,2) AND NOT notified)
            ORDER BY COALESCE(finished_at, expires_at) LIMIT 100
            """);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var ids = new List<Guid>();
        while (await reader.ReadAsync(ct))
            ids.Add(reader.GetGuid(0));
        return ids;
    }

    public async Task Prune(CancellationToken ct)
    {
        await using var command = dataSource.CreateCommand("""
            DELETE FROM multipart_uploads
            WHERE (notified OR state = 3) AND finished_at < now() - interval '7 days'
            """);
        await command.ExecuteNonQueryAsync(ct);
    }
}
