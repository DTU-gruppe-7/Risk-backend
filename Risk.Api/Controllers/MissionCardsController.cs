using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Risk.Application.Cards;

namespace Risk.Api.Controllers;

/// <summary>Manages secret mission cards in a game.</summary>
[ApiController]
[Route("api/games/{gameId:guid}/mission-cards")]
[Authorize]
public sealed class MissionCardsController(MissionCardService cards) : ControllerBase
{
    /// <summary>
    /// Returns the caller's own mission card(s) in the game. Missions are secret,
    /// so other players' cards are never returned.
    /// </summary>
    /// <response code="200">Mission cards returned.</response>
    /// <response code="403">Caller is not part of the game.</response>
    /// <response code="404">Game not found.</response>
    [HttpGet]
    [ProducesResponseType<IEnumerable<MissionCardResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IEnumerable<MissionCardResponse>>> GetMine(Guid gameId, CancellationToken ct)
        => Ok(await cards.GetMineAsync(gameId, ct));
}
