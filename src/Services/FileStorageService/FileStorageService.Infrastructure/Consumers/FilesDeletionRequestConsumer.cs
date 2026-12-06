using Contracts.Shared;
using FileStorageService.Infrastructure.Multipart;
using FileStorageService.Application.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace FileStorageService.Infrastructure.Consumers;

public class FilesDeletionRequestConsumer : IConsumer<FilesDeletionRequest>
{
    private readonly MultipartService _multipart;
    private readonly IFileManager _fileManager;
    private readonly IPublishEndpoint _publishEndpoint;
    private readonly ILogger<FilesDeletionRequestConsumer> _logger;
    public FilesDeletionRequestConsumer(ILogger<FilesDeletionRequestConsumer> logger,
        IFileManager fileManager,
        IPublishEndpoint publishEndpoint, MultipartService multipart)
    {
        _logger = logger;
        _multipart = multipart;
        _fileManager = fileManager;
        _publishEndpoint = publishEndpoint;
    }
    
    public async Task Consume(ConsumeContext<FilesDeletionRequest> context)
    {
        foreach (var id in context.Message.IdsToDelete)
            await _multipart.BeforeFileDeletion(id, context.CancellationToken);
        var result = await _fileManager.DeleteFilesCaseAsync(context.Message.IdsToDelete);
        if (result.IsFailed)
            throw new InvalidOperationException(result.Errors[0].Message);
    }
}