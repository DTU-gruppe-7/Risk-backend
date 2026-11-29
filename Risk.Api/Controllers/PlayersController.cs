using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Risk.Application.Players;

namespace Risk.Api.Controllers;

/// <summary>Joining and leaving a game in the lobby.</summary>
[ApiController]
[Route("api/games/{gameId:guid}/players")]
[Authorize]
public sealed class PlayersController(PlayerService players) : ControllerBase
{
    /// <summary>Joins the game as the authenticated user. Only allowed in Lobby state.</summary>
    /// <response code="201">Player joined.</response>
    /// <response code="400">Invalid colour.</response>
    /// <response code="404">Game not found.</response>
    /// <response code="409">Game has started, is full, or the caller is already in it.</response>
    [HttpPost]
    [ProducesResponseType<PlayerDetailResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<PlayerDetailResponse>> Join(Guid gameId, [FromBody] JoinGameRequest request, CancellationToken ct)
    {
        var player = await players.JoinAsync(gameId, request, ct);
        // There is no endpoint for a single player, so the response has no Location header.
        return StatusCode(StatusCodes.Status201Created, player);
    }

    /// <summary>Removes the player from the game. Only allowed in Lobby state and by the player themselves.</summary>
    /// <response code="204">Player removed.</response>
    /// <response code="403">Caller is not this player.</response>
    /// <response code="404">Player not found.</response>
    /// <response code="409">Game has already started.</response>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Leave(Guid gameId, Guid id, CancellationToken ct)
    {
        await players.LeaveAsync(gameId, id, ct);
        return NoContent();
    }
}
