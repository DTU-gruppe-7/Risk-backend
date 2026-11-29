using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Risk.Application.Gameplay;
using Risk.Application.Games;
using Risk.Domain.Entities;

namespace Risk.Api.Controllers;

/// <summary>Manages Risk game sessions and their settings.</summary>
[ApiController]
[Route("api/games")]
[Authorize]
public sealed class GamesController(GameService games, TurnService turns) : ControllerBase
{
    /// <summary>Lists games, newest first, optionally filtered by state.</summary>
    /// <param name="state">Optional filter: Lobby | InProgress | Concluding | Finished. Repeat it for several states.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <response code="200">List of games returned.</response>
    [HttpGet]
    [ProducesResponseType<IEnumerable<GameSummaryResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<GameSummaryResponse>>> GetAll([FromQuery] GameState[]? state, CancellationToken ct)
        => Ok(await games.GetAllAsync(state ?? [], ct));

    /// <summary>Creates a new game with default settings. The caller becomes host.</summary>
    /// <response code="201">Game created.</response>
    /// <response code="400">Invalid settings.</response>
    [HttpPost]
    [ProducesResponseType<GameDetailResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<GameDetailResponse>> Create([FromBody] CreateGameRequest request, CancellationToken ct)
    {
        var game = await games.CreateAsync(request, ct);
        return CreatedAtAction(nameof(GetById), new { id = game.Id }, game);
    }

    /// <summary>Returns full details for a game including settings and player list.</summary>
    /// <response code="200">Game found.</response>
    /// <response code="404">Game not found.</response>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<GameDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<GameDetailResponse>> GetById(Guid id, CancellationToken ct)
        => Ok(await games.GetByIdAsync(id, ct));

    /// <summary>Starts the game (Lobby → InProgress). Only the host may do this.</summary>
    /// <response code="200">Game started.</response>
    /// <response code="403">Caller is not the host.</response>
    /// <response code="404">Game not found.</response>
    /// <response code="409">Game is not in Lobby state.</response>
    [HttpPut("{id:guid}/start")]
    [ProducesResponseType<GameDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GameDetailResponse>> Start(Guid id, CancellationToken ct)
        => Ok(await games.StartAsync(id, ct));

    /// <summary>
    /// The caller has seen the result of the won game. The game is finished once every player still
    /// in it has seen the result, or 24 hours after it was won. Calling it again changes nothing.
    /// </summary>
    /// <response code="204">Noted. Nothing changes for a host who only watches.</response>
    /// <response code="403">Caller is not part of the game.</response>
    /// <response code="404">Game not found.</response>
    /// <response code="409">The game has not been won.</response>
    [HttpPost("{id:guid}/result-seen")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AcknowledgeResult(Guid id, CancellationToken ct)
    {
        await games.AcknowledgeResultAsync(id, ct);
        return NoContent();
    }

    /// <summary>Ends the current phase and advances to the next phase or player turn.</summary>
    /// <response code="200">Phase updated.</response>
    /// <response code="403">Caller is not part of the game.</response>
    /// <response code="404">Game not found.</response>
    /// <response code="409">Game is not in progress.</response>
    [HttpPut("{id:guid}/phase")]
    [ProducesResponseType<GameDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GameDetailResponse>> SetPhase(Guid id, [FromBody] SetPhaseRequest request, CancellationToken ct)
        => Ok(await turns.CompletePhaseAsync(id, request, ct));

    /// <summary>Moves troops along a connected path during Fortify and ends the turn.</summary>
    /// <response code="200">Troops moved and the next player's Deployment phase started.</response>
    /// <response code="404">Game or territory not found.</response>
    /// <response code="409">Fortification is not allowed in the current game state.</response>
    [HttpPut("{id:guid}/fortify")]
    [ProducesResponseType<GameDetailResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<GameDetailResponse>> Fortify(Guid id, [FromBody] FortifyRequest request, CancellationToken ct)
        => Ok(await turns.FortifyAsync(id, request, ct));
}
