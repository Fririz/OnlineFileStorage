using FileApiService.Application.Contracts;
using FileApiService.Application.Dto;
using FileApiService.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace FileApiService.API.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ItemsController : BaseApiController
{
    private readonly IItemService _itemService;
    private readonly IItemRepository _items;
    public ItemsController(IItemService itemService, IItemRepository items)
    {
        _itemService = itemService;
        _items = items;
        
    }
    
    //Search + get items from root
    [HttpGet]
    public async Task<ActionResult<List<ItemResponseDto>>> GetItems(
        [FromQuery] string? search, 
        CancellationToken cancellationToken)
    {

        if (!string.IsNullOrEmpty(search))
        {
            var result = await _itemService.FindItem(search, CurrentUserId, cancellationToken);
            return HandleResult(result);
        }

        var rootResult = await _itemService.GetRootItems(CurrentUserId);
        return HandleResult(rootResult);
    }
    /// <summary>
    /// Get parent of file
    /// </summary>
    /// <param name="itemId">fileId</param>
    /// <returns></returns>
    [HttpGet("{itemId:guid}/parent")]
    public async Task<ActionResult<Item>> GetParent(Guid itemId)
    {
        var item = await _items.GetByIdAsync(itemId);
        if (item is null || item.OwnerId != CurrentUserId || item.IsDeleted)
            return NotFound();

        var parent = await _itemService.GetParent(itemId);
        
        if (parent is null)
        {
            return NotFound();
        }

        return Ok(parent);
    }
    
}