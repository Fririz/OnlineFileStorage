using Amazon.S3;
using Contracts.Shared;
using FileStorageService.Application;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace FileStorageService.Infrastructure.Multipart;

public sealed class MultipartService(MultipartStore sessions, MultipartObjectStore objects,
    IPublishEndpoint publisher, ILogger<MultipartService> logger)
{
    public Task<int> Open(Guid id, Guid owner, CancellationToken ct) =>
        sessions.WithLock(id, owner, async (upload, token) =>
        {
            upload.RequireOpen(DateTime.UtcNow);
            upload.S3UploadId ??= await objects.Open(upload, token);
            return MultipartUpload.PartSize;
        }, ct);

    public Task<string> UploadPart(Guid id, Guid owner, int number, long? length,
        Stream input, CancellationToken ct) =>
        sessions.WithLock(id, owner, async (upload, token) =>
        {
            upload.RequireOpen(DateTime.UtcNow);
            RequireS3Session(upload);
            if (!upload.AcceptsPart(number, length))
                throw new MultipartException(400, "Invalid part number or length.");

            using var buffer = new MemoryStream((int)length!.Value);
            await input.CopyToAsync(buffer, token);
            if (buffer.Length != length)
                throw new MultipartException(400, "Incomplete part body.");
            buffer.Position = 0;
            var etag = await objects.PutPart(upload, number, buffer, buffer.Length, token);
            upload.Parts[number] = etag;
            logger.LogInformation("Stored part {PartNumber} of upload {UploadId} for file {FileId}",
                number, upload.Id, upload.FileId);
            return etag;
        }, ct);

    public Task<Guid> Complete(Guid id, Guid owner, CompleteMultipart request, CancellationToken ct) =>
        sessions.WithLock(id, owner, async (upload, token) =>
        {
            if (upload.State != UploadState.Completed)
                upload.RequireOpen(DateTime.UtcNow);

            if (!upload.Matches(request))
                throw new MultipartException(400, "The part list, ETags, size or content type do not match.");

            if (upload.State == UploadState.Completed)
                return upload.FileId;

            RequireS3Session(upload);
            try
            {
                await objects.Complete(upload, request.Parts, token);
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchUpload")
            {
                if (!await objects.IsCommitted(upload, token))
                    throw new MultipartException(409, "MinIO no longer has this upload.");
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode is "InvalidPart" or "InvalidPartOrder" or "EntityTooSmall")
            {
                throw new MultipartException(400, "MinIO rejected the part list.");
            }
            upload.Finish(UploadState.Completed, DateTime.UtcNow);
            logger.LogInformation("Completed upload {UploadId} for file {FileId}", upload.Id, upload.FileId);
            return upload.FileId;
        }, ct);

    public async Task Cancel(Guid id, Guid owner, CancellationToken ct)
    {
        var state = await sessions.WithLock(id, owner, async (upload, token) =>
        {
            if (upload.State == UploadState.Open)
                await Close(upload, token);
            return upload.State;
        }, ct);
        if (state == UploadState.Completed)
            throw new MultipartException(409, "The file is already complete. Use file deletion.");
    }

    public async Task BeforeFileDeletion(Guid fileId, CancellationToken ct)
    {
        if (await sessions.FindByFile(fileId, ct) is not Guid id)
            return;

        try
        {
            await sessions.WithLock(id, null, async (upload, token) =>
            {
                if (upload.State == UploadState.Open)
                    await objects.Abort(upload, token);
                upload.Finish(UploadState.Deleted, DateTime.UtcNow);
                upload.Parts.Clear();
                return true;
            }, ct);
        }
        catch (MultipartException ex) when (ex.StatusCode == 404)
        {
        }
    }

    public Task Maintain(Guid id, CancellationToken ct) =>
        sessions.WithLock(id, null, async (upload, token) =>
        {
            if (upload.State == UploadState.Open && upload.ExpiresAt <= DateTime.UtcNow)
                await Close(upload, token);

            if (!upload.Notified && upload.State == UploadState.Completed)
            {
                await publisher.Publish(new FileUploadComplete
                {
                    FileId = upload.FileId, FileSize = upload.TotalSize, MimeType = upload.ContentType
                }, token);
                upload.Notified = true;
            }
            else if (!upload.Notified && upload.State == UploadState.Aborted)
            {
                await publisher.Publish(new FileUploadFailed { FileId = upload.FileId }, token);
                upload.Notified = true;
            }
            return true;
        }, ct);

    private async Task Close(MultipartUpload upload, CancellationToken ct)
    {
        await objects.Abort(upload, ct);
        var committed = await objects.IsCommitted(upload, ct);
        upload.Finish(committed ? UploadState.Completed : UploadState.Aborted, DateTime.UtcNow);
        if (!committed)
            upload.Parts.Clear();
    }

    private static void RequireS3Session(MultipartUpload upload)
    {
        if (upload.S3UploadId is null)
            throw new MultipartException(409, "The upload is still opening.");
    }
}
