using FileStorageService.Application;
using FileStorageService.Infrastructure.Multipart;
using Microsoft.AspNetCore.Mvc;

namespace FileStorageService.API.Controllers;

[ApiController]
[Route("api/storage/uploads")]
public sealed class UploadsController(MultipartService multipart) : ControllerBase
{
    [HttpPut("{uploadId:guid}/parts/{partNumber:int}")]
    [RequestSizeLimit(MultipartUpload.PartSize)]
    public Task<IActionResult> UploadPart(Guid uploadId, int partNumber, CancellationToken ct) =>
        WithOwner(async owner =>
        {
            var etag = await multipart.UploadPart(uploadId, owner, partNumber, Request.ContentLength, Request.Body, ct);
            Response.Headers.ETag = etag;
            return Ok(new { etag });
        });

    [HttpPost("{uploadId:guid}/complete")]
    [RequestSizeLimit(1024 * 1024)]
    public Task<IActionResult> Complete(Guid uploadId, CompleteMultipart request) =>
        WithOwner(async owner =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var fileId = await multipart.Complete(uploadId, owner, request, timeout.Token);
            return Ok(new { fileId });
        });

    [HttpDelete("{uploadId:guid}")]
    public Task<IActionResult> Cancel(Guid uploadId) =>
        WithOwner(async owner =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await multipart.Cancel(uploadId, owner, timeout.Token);
            return NoContent();
        });

    private async Task<IActionResult> WithOwner(Func<Guid, Task<IActionResult>> action)
    {
        if (!Guid.TryParse(Request.Headers["Id"], out var owner))
            return Unauthorized();

        try
        {
            return await action(owner);
        }
        catch (MultipartException ex)
        {
            return Problem(title: ex.Message, statusCode: ex.StatusCode);
        }
    }
}
