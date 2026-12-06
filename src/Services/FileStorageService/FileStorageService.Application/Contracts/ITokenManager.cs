namespace FileStorageService.Application.Contracts;

public interface ITokenManager
{
    string GetToken(Guid fileId, Guid ownerId, string operation);
    bool ValidateToken(Guid fileId, Guid ownerId, string operation, string? token);
}
