using FileStorageService.Application;
using FileStorageService.Application.Contracts;
using FileStorageService.Infrastructure.Multipart;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using OnlineFileStorage.Grpc.Shared.Storage;

namespace FileStorageService.Infrastructure.Grpc;

public class GrpcLinkService : StorageService.StorageServiceBase
{
    private readonly MultipartService _multipart;
    private readonly ILinkGenerator _linkGenerator;
    private readonly ILogger<GrpcLinkService> _logger;

    public GrpcLinkService(ILinkGenerator linkGenerator, ILogger<GrpcLinkService> logger, MultipartService multipart)
    {
        _multipart = multipart;
        _linkGenerator = linkGenerator;
        _logger = logger;
    }
    
    public override async Task<OpenMultipartResponse> OpenMultipart(OpenMultipartRequest request,
        ServerCallContext context)
    {
        if (!Guid.TryParse(request.UploadId, out var id) || !Guid.TryParse(request.OwnerId, out var owner))
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid upload or owner ID."));

        try
        {
            var partSize = await _multipart.Open(id, owner, context.CancellationToken);
            return new OpenMultipartResponse { PartSize = partSize };
        }
        catch (MultipartException ex)
        {
            throw new RpcException(new Status(StatusCode.FailedPrecondition, ex.Message));
        }
    }

    public override Task<LinkResponse> GetDownloadLink(DownloadLinkRequest request, ServerCallContext context)
    {
        if (!Guid.TryParse(request.FileId, out var guid) || !Guid.TryParse(request.OwnerId, out var owner))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid Guid format"));
        }
        
        var url = _linkGenerator.GenerateDownloadLink(guid, request.FileName, owner);

        return Task.FromResult(new LinkResponse { Url = url });
    }
    public override Task<LinkResponse> GetUploadLink(UploadLinkRequest request, ServerCallContext context)
    {
        if (!Guid.TryParse(request.FileId, out var guid) || !Guid.TryParse(request.OwnerId, out var owner))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Invalid Guid format"));
        }

        var url = _linkGenerator.GenerateUploadLink(guid, owner);

        return Task.FromResult(new LinkResponse { Url = url });
    }
}