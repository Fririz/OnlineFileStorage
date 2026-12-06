using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using FileStorageService.Application;
using MultipartUpload = FileStorageService.Application.MultipartUpload;
using Microsoft.Extensions.Configuration;

namespace FileStorageService.Infrastructure.Multipart;

public sealed class MultipartObjectStore(IAmazonS3 s3, IConfiguration configuration)
{
    private readonly string _bucket = (configuration["Minio:BucketName"] ?? "files").Trim().ToLowerInvariant();
    private const string UploadMetadata = "x-amz-meta-upload-session";

    public async Task<string> Open(MultipartUpload upload, CancellationToken ct)
    {
        var request = new InitiateMultipartUploadRequest
        {
            BucketName = _bucket, Key = upload.ObjectKey, ContentType = upload.ContentType
        };
        request.Metadata.Add(UploadMetadata, upload.Id.ToString("N"));
        return (await s3.InitiateMultipartUploadAsync(request, ct)).UploadId;
    }

    public async Task<string> PutPart(MultipartUpload upload, int number, Stream stream, long length,
        CancellationToken ct)
    {
        var response = await s3.UploadPartAsync(new UploadPartRequest
        {
            BucketName = _bucket, Key = upload.ObjectKey, UploadId = upload.S3UploadId,
            PartNumber = number, InputStream = stream, PartSize = length, UseChunkEncoding = false
        }, ct);
        return response.ETag;
    }

    public async Task Complete(MultipartUpload upload, IReadOnlyList<UploadedPart> parts, CancellationToken ct)
    {
        await s3.CompleteMultipartUploadAsync(new CompleteMultipartUploadRequest
        {
            BucketName = _bucket, Key = upload.ObjectKey, UploadId = upload.S3UploadId,
            PartETags = parts.Select(part => new PartETag(part.PartNumber, part.ETag)).ToList()
        }, ct);
    }

    public async Task<bool> IsCommitted(MultipartUpload upload, CancellationToken ct)
    {
        try
        {
            var response = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = _bucket, Key = upload.ObjectKey
            }, ct);
            if (response.ContentLength != upload.TotalSize ||
                response.Metadata[UploadMetadata] != upload.Id.ToString("N"))
                throw new InvalidOperationException("The stored object does not match its upload session.");
            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task Abort(MultipartUpload upload, CancellationToken ct)
    {
        if (upload.S3UploadId is { } s3UploadId)
        {
            await AbortById(upload.ObjectKey, s3UploadId, ct);
            return;
        }

        var request = new ListMultipartUploadsRequest { BucketName = _bucket, Prefix = upload.ObjectKey };
        ListMultipartUploadsResponse page;
        do
        {
            page = await s3.ListMultipartUploadsAsync(request, ct);
            foreach (var pending in page.MultipartUploads ?? [])
            {
                if (pending.Key == upload.ObjectKey)
                    await AbortById(pending.Key, pending.UploadId, ct);
            }
            request.KeyMarker = page.NextKeyMarker;
            request.UploadIdMarker = page.NextUploadIdMarker;
        } while (page.IsTruncated == true);
    }

    private async Task AbortById(string key, string uploadId, CancellationToken ct)
    {
        try
        {
            await s3.AbortMultipartUploadAsync(new AbortMultipartUploadRequest
            {
                BucketName = _bucket, Key = key, UploadId = uploadId
            }, ct);
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "NoSuchUpload")
        {
        }
    }
}
