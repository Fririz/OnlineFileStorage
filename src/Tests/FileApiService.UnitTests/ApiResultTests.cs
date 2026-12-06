using FileApiService.API.Controllers;
using FileApiService.Application.Exceptions.FluentResultsErrors;
using FluentResults;
using Microsoft.AspNetCore.Mvc;

namespace FileApiService.UnitTests;

public class ApiResultTests
{
    [Fact]
    public void TypedFailureReturnsItsHttpStatus()
    {
        var controller = new TestController();

        Assert.IsType<NotFoundObjectResult>(
            controller.Convert(Result.Fail<string>(new FileNotFoundError("File is not ready"))));
        Assert.IsType<UnauthorizedObjectResult>(
            controller.Convert(Result.Fail<string>(new UnauthorizedAccessError("Access denied"))));
    }

    private sealed class TestController : BaseApiController
    {
        public ActionResult Convert(Result<string> result) => HandleResult(result);
    }
}
