namespace FileStorageService.Application.Contracts;

public interface ILinkGenerator
{
    string GenerateDownloadLink(Guid fileId, string filename, Guid ownerId);
    string GenerateUploadLink(Guid fileId, Guid ownerId);
}
