using FileStorageService.Application.Contracts;

namespace FileStorageService.Application;

public sealed class LinkGenerator(ITokenManager tokens) : ILinkGenerator
{
    public string GenerateDownloadLink(Guid fileId, string filename, Guid ownerId)
    {
        var token = tokens.GetToken(fileId, ownerId, "download");
        return $"/api/storage/files/{fileId}/{Uri.EscapeDataString(filename)}/{token}";
    }

    public string GenerateUploadLink(Guid fileId, Guid ownerId)
    {
        var token = tokens.GetToken(fileId, ownerId, "upload");
        return $"/api/storage/files/{fileId}?token={token}";
    }
}
