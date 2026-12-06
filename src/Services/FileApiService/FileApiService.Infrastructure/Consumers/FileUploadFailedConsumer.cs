using Contracts.Shared;
using FileApiService.Domain.Enums;
using FileApiService.Application.Contracts;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace FileApiService.Infrastructure.Consumers;

public class FileUploadFailedConsumer : IConsumer<FileUploadFailed>
{
    private readonly ILogger<FileUploadCompletedConsumer> _logger;
    private readonly IItemRepository _itemRepository;
    public FileUploadFailedConsumer(ILogger<FileUploadCompletedConsumer> logger,
        IItemRepository itemRepository)
    {
        _logger = logger;
        _itemRepository = itemRepository;
    }
    //TODO: move consumers and rabbitmq logic to another layer
    public async Task Consume(ConsumeContext<FileUploadFailed> context)
    {
        var message = context.Message;
        var item = await _itemRepository.GetByIdAsync(message.FileId);
        if (item == null || item.IsDeleted || item.Status != UploadStatus.Pending)
            return;
        if (item.IsMultipart)
        {
            await _itemRepository.DeleteAsync(item);
            return;
        }

        item.MarkUploadAsFailed();
        await _itemRepository.UpdateAsync(item);
    }
}