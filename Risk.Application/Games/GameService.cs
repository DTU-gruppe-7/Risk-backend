using Risk.Application.Common;
using Risk.Application.Exceptions;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Domain.Entities;

namespace Risk.Application.Games;

/// <summary>
/// Use cases for game sessions: listing, creating, settings, starting and ending them.
/// The moves of a running game live in <see cref="Gameplay.TurnService"/> and <see cref="Gameplay.CombatService"/>.
/// </summary>
public sealed class GameService(
    IGameRepository games,
    IMapRepository map,
    GameDeckSetup deckSetup,
    IUnitOfWork unitOfWork,
    ICurrentUser currentUser,
    GameAccess access,
    FogOfWar fogOfWar,
    GameResponses responses)
{
    /// <param name="states">Only games in these states. All games when empty.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<IReadOnlyList<GameSummaryResponse>> GetAllAsync(
        IReadOnlyCollection<GameState> states, CancellationToken ct = default)
    {
        var list = await games.ListAsync(states, ct);
        return list.Select(GameSummaryResponse.From).ToList();
    }

    /// <summary>The games the current user plays in or hosts. The most recently ended first, then the newest.</summary>
    /// <param name="states">Only games in these states. All of the user's games when empty.</param>
    /// <param name="ct">Cancellation token.</param>
    public async Task<IReadOnlyList<GameSummaryResponse>> GetMineAsync(
        IReadOnlyCollection<GameState> states, CancellationToken ct = default)
    {
        var list = await games.GetGamesByUserIdAsync(currentUser.UserId, states, ct);
        return list.Select(GameSummaryResponse.From).ToList();
    }

    public async Task<GameDetailResponse> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var game = await access.RequireGameWithDetailsAsync(id, ct);
        if (fogOfWar.IsActive(game) && !game.HasParticipant(currentUser.UserId))
            throw new ForbiddenException("You are not part of this game.");

        return await responses.DetailAsync(game, ct);
    }

    /// <summary>Creates a new game. The caller becomes host, and joins it too if a color is given.</summary>
    public async Task<GameDetailResponse> CreateAsync(CreateGameRequest request, CancellationToken ct = default)
    {
        var game = new Game(currentUser.UserId);
        game.ConfigureSettings(
            maxPlayers: request.MaxPlayers ?? GameSetting.DefaultMaxPlayers,
            turnTimeLimit: request.TurnTimeLimit ?? 0,
            hasFogOfWar: request.HasFogOfWar ?? false,
            hasMissions: request.HasMissions ?? false,
            blizzardCount: request.BlizzardCount ?? 0,
            victoryMode: request.VictoryMode,
            cardTradeMode: request.CardTradeMode);

        // Joining in the same save as the create: either both happen or neither does.
        if (!string.IsNullOrWhiteSpace(request.Color))
            game.AddPlayer(currentUser.UserId, request.Color);

        games.Add(game);
        await unitOfWork.SaveChangesAsync(ct);
        return await responses.DetailAsync(game, ct);
    }

    /// <summary>Starts the game, lays out the board and places blizzards if the mode is on.</summary>
    public async Task<GameDetailResponse> StartAsync(Guid id, CancellationToken ct = default)
    {
        var game = await access.RequireHostAsync(id, ct);
        var graph = await map.GetGraphAsync(ct);
        var mapTerritories = await map.GetTerritoriesAsync(ct);
        game.Start(graph, Random.Shared);
        await deckSetup.CreateAsync(game, mapTerritories, ct);

        await unitOfWork.SaveChangesAsync(ct);
        return await responses.DetailAsync(game, ct);
    }

    public async Task<GameDetailResponse> EndAsync(Guid id, CancellationToken ct = default)
    {
        var game = await access.RequireHostAsync(id, ct);
        game.End();

        await unitOfWork.SaveChangesAsync(ct);
        return await responses.DetailAsync(game, ct);
    }

    public async Task<GameSettingResponse> GetSettingsAsync(Guid id, CancellationToken ct = default)
    {
        var game = await access.RequireGameAsync(id, ct);
        var settings = game.Settings ?? throw new NotFoundException("Settings for game", id);
        return GameSettingResponse.From(settings);
    }

    public async Task<GameSettingResponse> UpdateSettingsAsync(Guid id, UpdateGameSettingRequest request, CancellationToken ct = default)
    {
        var game = await access.RequireHostAsync(id, ct);
        game.ConfigureSettings(request.MaxPlayers, request.TurnTimeLimit,
            request.HasFogOfWar, request.HasMissions, request.BlizzardCount, request.VictoryMode,
            request.CardTradeMode);

        await unitOfWork.SaveChangesAsync(ct);
        return GameSettingResponse.From(game.Settings!);
    }
}
