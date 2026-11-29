using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Risk.Application.Games;
using Risk.Application.Users;
using Risk.Domain.Entities;

namespace Risk.Api.Controllers;

/// <summary>Manages the authenticated user's own profile and lists their games.</summary>
[ApiController]
[Route("api/users")]
[Authorize]
public sealed class UsersController(UserService users, GameService games) : ControllerBase
{
    /// <summary>Returns the authenticated user's profile.</summary>
    /// <response code="200">Profile returned.</response>
    /// <response code="404">User not found.</response>
    [HttpGet("me")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserResponse>> GetMe(CancellationToken ct)
        => Ok(await users.GetMeAsync(ct));

    /// <summary>Updates the authenticated user's name.</summary>
    /// <response code="200">Profile updated.</response>
    /// <response code="400">Name is empty.</response>
    /// <response code="404">User not found.</response>
    [HttpPut("me")]
    [ProducesResponseType<UserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserResponse>> UpdateMe([FromBody] UpdateUserRequest request, CancellationToken ct)
        => Ok(await users.UpdateMeAsync(request, ct));

    /// <summary>Lists the games the authenticated user plays in or hosts. The most recently ended first, then the newest.</summary>
    /// <param name="state">Optional filter: Lobby | InProgress | Finished. Repeat it for several states.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <response code="200">List of games returned.</response>
    [HttpGet("me/games")]
    [ProducesResponseType<IEnumerable<GameSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<GameSummaryResponse>>> GetMyGames([FromQuery] GameState[]? state, CancellationToken ct)
        => Ok(await games.GetMineAsync(state ?? [], ct));
}
