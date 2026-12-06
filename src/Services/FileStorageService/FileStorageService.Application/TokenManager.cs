using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FileStorageService.Application.Contracts;
using Microsoft.Extensions.Configuration;

namespace FileStorageService.Application;

public sealed class TokenManager(IConfiguration configuration) : ITokenManager
{
    private readonly byte[] _key = Encoding.UTF8.GetBytes(configuration["StorageLinkKey"] ??
        throw new InvalidOperationException("StorageLinkKey is not configured."));

    public string GetToken(Guid fileId, Guid ownerId, string operation)
    {
        var expires = DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds();
        return FormattableString.Invariant(
            $"{expires}.{Convert.ToHexString(Sign(fileId, ownerId, operation, expires))}");
    }

    public bool ValidateToken(Guid fileId, Guid ownerId, string operation, string? token)
    {
        if (token is null || token.Length > 90)
            return false;
        var segments = token.Split('.');
        if (segments.Length != 2 || segments[1].Length != 64 ||
            !long.TryParse(segments[0], NumberStyles.None, CultureInfo.InvariantCulture, out var expires) ||
            expires <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            return false;

        Span<byte> signature = stackalloc byte[32];
        var conversion = Convert.FromHexString(segments[1], signature, out _, out _);
        return conversion == System.Buffers.OperationStatus.Done &&
            CryptographicOperations.FixedTimeEquals(signature, Sign(fileId, ownerId, operation, expires));
    }

    private byte[] Sign(Guid fileId, Guid ownerId, string operation, long expires)
    {
        var data = FormattableString.Invariant($"{operation}:{fileId:N}:{ownerId:N}:{expires}");
        return HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(data));
    }
}
