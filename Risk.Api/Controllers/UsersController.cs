using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Risk.Application.Games;
using Risk.Domain.Entities;

namespace Risk.Api.Controllers;

/// <summary>The authenticated user's own games.</summary>
[ApiController]
[Route("api/users")]
[Authorize]
public sealed class UsersController(GameService games) : ControllerBase
{
    /// <summary>Lists the games the authenticated user plays in or hosts. The most recently ended first, then the newest.</summary>
    /// <param name="state">Optional filter: Lobby | InProgress | Concluding | Finished. Repeat it for several states.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <response code="200">List of games returned.</response>
    [HttpGet("me/games")]
    [ProducesResponseType<IEnumerable<GameSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<GameSummaryResponse>>> GetMyGames([FromQuery] GameState[]? state, CancellationToken ct)
        => Ok(await games.GetMineAsync(state ?? [], ct));
}
