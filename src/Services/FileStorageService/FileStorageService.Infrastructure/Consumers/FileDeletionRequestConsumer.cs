using Contracts.Shared;
using FileStorageService.Infrastructure.Multipart;
using FileStorageService.Application.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace FileStorageService.Infrastructure.Consumers;

public class FileDeletionRequestConsumer : IConsumer<FileDeletionRequested>
{
    private readonly ILogger<FileDeletionRequestConsumer> _logger;
    private readonly MultipartService _multipart;
    private readonly IFileManager _fileManager;
    private readonly IPublishEndpoint _publishEndpoint;
    public FileDeletionRequestConsumer(ILogger<FileDeletionRequestConsumer> logger,
        IFileManager fileManager,
        IPublishEndpoint publishEndpoint, MultipartService multipart)
    {
        _logger = logger;
        _multipart = multipart;
        _fileManager = fileManager;
        _publishEndpoint = publishEndpoint;
    }
    
    public async Task Consume(ConsumeContext<FileDeletionRequested> context)
    {
        await _multipart.BeforeFileDeletion(context.Message.FileId, context.CancellationToken);
        var result = await _fileManager.DeleteFileCaseAsync(context.Message.FileId);
        if (result.IsFailed)
            throw new InvalidOperationException(result.Errors[0].Message);
        _logger.LogInformation("File {FileId} deleted and bus message sended", context.Message.FileId);

    }
}