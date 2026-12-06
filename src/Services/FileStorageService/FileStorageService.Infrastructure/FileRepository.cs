using Amazon.S3;
using Amazon.S3.Model;
using FileStorageService.Application.Contracts;
using FileStorageService.Application.Dto;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Minio;
using Minio.DataModel.Args;

namespace FileStorageService.Infrastructure;

public class FileRepository : IFileRepository
{
    private readonly IMinioClient _minioClient;
    private readonly IAmazonS3 _s3;
    private readonly ILogger<FileRepository> _logger;
    private readonly string _bucketName;


    public FileRepository(
        IMinioClient minioClient,
        IAmazonS3 s3,
        IConfiguration configuration,
        ILogger<FileRepository> logger)
    {
        _minioClient = minioClient;
        _s3 = s3;
        _logger = logger;

        var minioSection = configuration.GetSection("Minio");
        _bucketName = (minioSection["BucketName"] ?? "files").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(_bucketName))
        {
            throw new InvalidOperationException("MinIO bucket name is not configured.");
        }
    }

    public async Task DeleteFileAsync(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            RemoveObjectArgs deletingArgs = new RemoveObjectArgs()
                .WithBucket(_bucketName)
                .WithObject(id.ToString("N"));

            await _minioClient.RemoveObjectAsync(deletingArgs, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error deleting object {Object} from bucket {Bucket}.", id, _bucketName);
            throw;
        }
    }
    public async Task DeleteFilesAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        var deleteTasks = ids.Select(id => DeleteFileAsync(id, cancellationToken));

        try
        {
            await Task.WhenAll(deleteTasks);
        
            _logger.LogInformation("Successfully deleted objects from bucket {Bucket}.", _bucketName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "At least one error occurred during parallel delete from bucket {Bucket}. Some files may not be deleted.", _bucketName);
            throw;  
        }
    }
    public async Task UploadFileAsync(Stream stream, long size, string contentType, Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var putObjectArgs = new PutObjectArgs()
                .WithBucket(_bucketName)
                .WithObject(id.ToString("N"))
                .WithStreamData(stream)       
                .WithObjectSize(size)        
                .WithContentType(contentType);
            await _minioClient.PutObjectAsync(putObjectArgs, cancellationToken).ConfigureAwait(false);
        
            _logger.LogInformation("Uploaded object {Object} to bucket {Bucket}, size {Size} bytes.", id, _bucketName, size);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error uploading object {Object} to bucket {Bucket}.", id, _bucketName);
            throw;
        }
    }

    public async Task<FileInfoDto> GetInfoAboutFile(Guid id, CancellationToken cancellationToken = default)
    {
        try
        {
            var statArgs = new StatObjectArgs()
                .WithBucket(_bucketName)
                .WithObject(id.ToString("N"));
            var stat = await _minioClient.StatObjectAsync(statArgs, cancellationToken).ConfigureAwait(false);


            return new FileInfoDto
            {
                FileId = id,
                FileSize = stat.Size,
                MimeType = stat.ContentType
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error getting info about object {Object} from bucket {Bucket}.", id, _bucketName);
            throw;
        }
    }

    public async Task<Stream?> DownloadFileAsync(Guid objectId, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await _s3.GetObjectAsync(new GetObjectRequest
            {
                BucketName = _bucketName,
                Key = objectId.ToString("N")
            }, cancellationToken);
            return response.ResponseStream;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task EnsureBucketExistsAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_bucketName))
        {
            _logger.LogCritical("MinIO bucket name is not configured.");
            throw new InvalidOperationException("MinIO bucket name is not configured.");
        }
        var bucket = _bucketName.Trim().ToLowerInvariant();

        try
        {
            var beArgs = new BucketExistsArgs().WithBucket(bucket);
            var found = await _minioClient.BucketExistsAsync(beArgs, cancellationToken).ConfigureAwait(false);
            if (!found)
            {
                _logger.LogWarning("Bucket not found, creating: {Bucket}", bucket);
                var mbArgs = new MakeBucketArgs().WithBucket(bucket);
                await _minioClient.MakeBucketAsync(mbArgs, cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Bucket {Bucket} created successfully.", bucket);
            }
            else
            {
                _logger.LogInformation("Bucket {Bucket} already exists.", bucket);
            }
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Critical error creating/ensuring bucket: {Bucket}", bucket);
            throw;
        }
    }
}