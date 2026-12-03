using Microsoft.AspNetCore.Mvc;
using Restaurant.Api.Identity;
using Restaurant.Modules.Foundation.Application;

namespace Restaurant.Api.Controllers;

[ApiController]
[Route("api/v1/foundation")]
[ResponseCache(NoStore = true)]
public sealed class FoundationController(FoundationService foundation, FoundationIdentitySettings settings)
    : ControllerBase
{
    [HttpGet("status")]
    public async Task<ActionResult<FoundationStatus>> Status(CancellationToken cancellationToken)
    {
        if (!settings.HasDatabase || !await foundation.IsReadyAsync(cancellationToken))
        {
            return Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "Foundation unavailable");
        }

        return Ok(new FoundationStatus("ready", "v1"));
    }
}

public sealed record FoundationStatus(string Status, string ApiVersion);
