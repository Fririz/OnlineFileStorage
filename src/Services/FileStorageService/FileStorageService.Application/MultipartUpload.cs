namespace FileStorageService.Application;

public enum UploadState : short
{
    Open,
    Completed,
    Aborted,
    Deleted
}

public sealed record UploadedPart(int PartNumber, string ETag);

public sealed record CompleteMultipart(IReadOnlyList<UploadedPart> Parts, long TotalSize, string ContentType);

public sealed class MultipartUpload(Guid id, Guid fileId, Guid ownerId, long totalSize,
    string contentType, DateTime expiresAt)
{
    public const int PartSize = 5 * 1024 * 1024;

    public Guid Id { get; } = id;
    public Guid FileId { get; } = fileId;
    public Guid OwnerId { get; } = ownerId;
    public long TotalSize { get; } = totalSize;
    public string ContentType { get; } = contentType;
    public DateTime ExpiresAt { get; } = expiresAt;
    public string? S3UploadId { get; set; }
    public Dictionary<int, string> Parts { get; init; } = [];
    public UploadState State { get; set; }
    public bool Notified { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string ObjectKey => FileId.ToString("N");

    private int PartCount => Math.Max(1, (int)((TotalSize + PartSize - 1) / PartSize));

    public void RequireOpen(DateTime now)
    {
        if (State != UploadState.Open)
            throw new MultipartException(409, "The upload is closed.");
        if (ExpiresAt <= now)
            throw new MultipartException(410, "The upload has expired.");
    }

    public bool AcceptsPart(int number, long? length)
    {
        if (number < 1 || number > PartCount)
            return false;
        return length == Math.Min(PartSize, TotalSize - (number - 1L) * PartSize);
    }

    public bool Matches(CompleteMultipart request)
    {
        if (request.TotalSize != TotalSize ||
            !string.Equals(request.ContentType, ContentType, StringComparison.Ordinal) ||
            request.Parts is null || request.Parts.Count != PartCount || Parts.Count != PartCount)
            return false;

        for (var index = 0; index < request.Parts.Count; index++)
        {
            var part = request.Parts[index];
            if (part is null || part.PartNumber != index + 1 ||
                !Parts.TryGetValue(part.PartNumber, out var etag) || part.ETag != etag)
                return false;
        }

        return true;
    }

    public void Finish(UploadState state, DateTime now)
    {
        if (state != UploadState.Deleted &&
            (State != UploadState.Open || state is not (UploadState.Completed or UploadState.Aborted)))
            throw new InvalidOperationException("Invalid multipart state transition.");

        State = state;
        FinishedAt = now;
    }
}

public sealed class MultipartException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}
