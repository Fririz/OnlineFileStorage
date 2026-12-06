using System.ComponentModel.DataAnnotations;
using System.Net.Http.Headers;
using FileApiService.Domain.Entities;
using FileApiService.Domain.Enums;
using FileApiService.Infrastructure.Persistence;
using Grpc.Core;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineFileStorage.Grpc.Shared.Storage;

namespace FileApiService.API.Controllers;

[Route("api/files/multipart")]
public sealed class MultipartController(
    Context db,
    StorageService.StorageServiceClient storage,
    IConfiguration configuration,
    ILogger<MultipartController> logger) : BaseApiController
{
    [HttpPost]
    public async Task<IActionResult> Start(StartMultipart request, CancellationToken ct)
    {
        var ownerId = CurrentUserId;
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) || name.IndexOfAny(['/', '\\']) >= 0
            || name is "." or ".." || !MediaTypeHeaderValue.TryParse(request.ContentType, out _))
            return BadRequest("Invalid file name or content type.");

        var file = Item.CreateFile(ownerId, name, request.ParentId, isMultipart: true);
        var uploadId = Guid.NewGuid();
        var lifetime = configuration.GetValue("Multipart:LifetimeSeconds", 3600);
        var expiresAt = DateTime.UtcNow.AddSeconds(lifetime);

        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            if (request.ParentId is Guid parentId &&
                !await db.Items.AnyAsync(item => item.Id == parentId && item.OwnerId == ownerId
                    && item.Type == TypeOfItem.Folder, ct))
                return NotFound("Parent folder was not found.");

            var lockKey = $"{ownerId:N}/{request.ParentId:N}/{name}";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
            if (await db.Items.AnyAsync(item => item.OwnerId == ownerId &&
                item.ParentId == request.ParentId && item.Name == name, ct))
                return Conflict("An item with this name already exists.");

            db.Items.Add(file);
            try
            {
                await db.SaveChangesAsync(ct);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO multipart_uploads (id, file_id, owner_id, total_size, content_type, expires_at)
                    VALUES ({uploadId}, {file.Id}, {ownerId}, {request.TotalSize}, {request.ContentType}, {expiresAt})
                    """, ct);
                await transaction.CommitAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return Conflict("An item with this name already exists.");
            }
        }

        try
        {
            var response = await storage.OpenMultipartAsync(new OpenMultipartRequest
            {
                UploadId = uploadId.ToString(),
                OwnerId = ownerId.ToString()
            }, deadline: DateTime.UtcNow.AddSeconds(30));
            return Ok(new { fileId = file.Id, uploadId, response.PartSize });
        }
        catch (RpcException ex)
        {
            logger.LogWarning(ex, "Could not open multipart upload {UploadId}", uploadId);
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE multipart_uploads SET expires_at = now() WHERE id = {uploadId} AND state = 0");
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Could not start the upload.");
        }
    }
}

public sealed record StartMultipart(
    [Required, StringLength(255)] string Name,
    Guid? ParentId,
    [Range(0L, 5368709120L)] long TotalSize,
    [Required, StringLength(255)] string ContentType);
