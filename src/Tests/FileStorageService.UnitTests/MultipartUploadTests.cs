using FileStorageService.Application;

namespace FileStorageService.UnitTests;

public sealed class MultipartUploadTests
{
    private static readonly DateTime Now = new(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc);
    private const string ContentType = "application/octet-stream";

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(MultipartUpload.PartSize, 1, MultipartUpload.PartSize)]
    [InlineData(MultipartUpload.PartSize + 1, 1, MultipartUpload.PartSize)]
    [InlineData(MultipartUpload.PartSize + 1, 2, 1)]
    public void AcceptsOnlyTheExpectedPartLength(long size, int part, int length)
    {
        var upload = NewUpload(size);
        Assert.True(upload.AcceptsPart(part, length));
        Assert.False(upload.AcceptsPart(part, length + 1));
        Assert.False(upload.AcceptsPart(part, null));
        Assert.False(upload.AcceptsPart(0, length));
    }

    [Fact]
    public void RetryReplacesThePartEtagAndCompletionMustMatchInOrder()
    {
        var upload = NewUpload(MultipartUpload.PartSize + 1L);
        var original = new UploadedPart(1, "first");
        var retry = new UploadedPart(1, "replacement");
        var tail = new UploadedPart(2, "last");

        upload.Parts[1] = original.ETag;
        Assert.False(upload.Matches(new([original], upload.TotalSize, ContentType)));

        upload.Parts[2] = tail.ETag;
        upload.Parts[1] = retry.ETag;
        Assert.False(upload.Matches(new([original, tail], upload.TotalSize, ContentType)));
        Assert.False(upload.Matches(new([tail, retry], upload.TotalSize, ContentType)));
        Assert.False(upload.Matches(new([retry, tail], upload.TotalSize - 1, ContentType)));
        Assert.False(upload.Matches(new([retry, tail], upload.TotalSize, "text/plain")));

        var completion = new CompleteMultipart([retry, tail], upload.TotalSize, ContentType);
        Assert.True(upload.Matches(completion));
        upload.Finish(UploadState.Completed, Now);
        Assert.True(upload.Matches(completion));
        Assert.Equal(Now, upload.FinishedAt);
        Assert.Equal(409, Assert.Throws<MultipartException>(() => upload.RequireOpen(Now)).StatusCode);
    }

    [Fact]
    public void ExpiredUploadRejectsPartsAndCanBeAborted()
    {
        var upload = NewUpload(1);
        upload.RequireOpen(Now);
        Assert.Equal(410, Assert.Throws<MultipartException>(() => upload.RequireOpen(upload.ExpiresAt)).StatusCode);

        upload.Finish(UploadState.Aborted, upload.ExpiresAt);
        Assert.Equal(UploadState.Aborted, upload.State);
        Assert.Equal(409, Assert.Throws<MultipartException>(() => upload.RequireOpen(upload.ExpiresAt)).StatusCode);
        Assert.False(upload.Notified);
    }

    private static MultipartUpload NewUpload(long size) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), size, ContentType, Now.AddHours(1));
}
