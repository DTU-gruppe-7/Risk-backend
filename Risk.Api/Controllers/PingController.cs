using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Risk.Api.Controllers;

/// <summary>A simple endpoint to check that the API and type generation work.</summary>
[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
public sealed class PingController : ControllerBase
{
    /// <summary>Returns the server time and status.</summary>
    [HttpGet]
    [ProducesResponseType<PingResponse>(StatusCodes.Status200OK)]
    public ActionResult<PingResponse> Get()
        => Ok(new PingResponse("ok", DateTimeOffset.UtcNow));
}

public sealed record PingResponse(string Status, DateTimeOffset ServerTime);
