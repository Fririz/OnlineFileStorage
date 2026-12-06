namespace FileApiService.Application.Contracts;

public interface ILinkProvider
{
    Task<string> GetUploadLinkAsync(Guid fileId, Guid ownerId, CancellationToken ct);
    Task<string> GetDownloadLinkAsync(Guid fileId, string fileName, Guid ownerId, CancellationToken ct);
}