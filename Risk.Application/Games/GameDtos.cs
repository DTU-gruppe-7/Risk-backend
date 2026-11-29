using Risk.Application.Territories;
using Risk.Domain.Entities;

namespace Risk.Application.Games;

/// <summary>Lightweight game summary for list views.</summary>
/// <param name="Id">Game ID.</param>
/// <param name="Version">Increases on every change to the game. The lobby ignores pushed summaries older than what it has.</param>
/// <param name="HostId">Domain user ID of the host.</param>
/// <param name="State">Current game state.</param>
/// <param name="WinnerId">Winning player ID, or null until a player wins (also when the host ended the game).</param>
/// <param name="PlayerCount">Number of players currently in the game.</param>
/// <param name="MaxPlayers">Maximum players allowed (from settings).</param>
/// <param name="HasFogOfWar">Whether fog-of-war is enabled. False if the game has no settings.</param>
/// <param name="VictoryMode">How the game is won. CompleteConquest if the game has no settings.</param>
/// <param name="BlizzardCount">Blizzard mode: territories made impassable at start. 0 = off, also if the game has no settings.</param>
/// <param name="TurnTimeLimit">Per-turn time limit in seconds. 0 = unlimited, also if the game has no settings.</param>
/// <param name="CreatedAt">When the game was created.</param>
/// <param name="EndedAt">When the game ended, or null until it is finished.</param>
/// <param name="Players">Players in the game, ordered by turn order. Lets the lobby show who has joined and which colors are taken.</param>
public sealed record GameSummaryResponse(
    Guid Id, long Version, Guid HostId, GameState State, Guid? WinnerId,
    int PlayerCount, int MaxPlayers, bool HasFogOfWar, GameVictoryMode VictoryMode, int BlizzardCount, int TurnTimeLimit,
    DateTimeOffset CreatedAt, DateTimeOffset? EndedAt,
    IReadOnlyList<LobbyPlayerResponse> Players)
{
    internal static GameSummaryResponse From(Game g) =>
        new(g.Id, g.Version, g.HostId, g.State, g.WinnerId, g.Players.Count, g.MaxPlayers, g.Settings?.HasFogOfWar ?? false, g.Settings?.VictoryMode ?? GameVictoryMode.CompleteConquest, g.Settings?.BlizzardCount ?? 0, g.Settings?.TurnTimeLimit ?? 0,
        g.CreatedAt, g.EndedAt,
            g.Players
                .OrderBy(p => p.TurnOrder)
                .Select(LobbyPlayerResponse.From)
                .ToList());
}

/// <summary>Full game details including settings and players.</summary>
/// <param name="Id">Game ID.</param>
/// <param name="Version">Increases on every change to the game. Clients can ignore updates older than what they have.</param>
/// <param name="HostId">Domain user ID of the host.</param>
/// <param name="State">Current game state.</param>
/// <param name="CurrentPlayerId">Player whose turn it is (null if not started).</param>
/// <param name="CurrentPhase">Current turn phase.</param>
/// <param name="Settings">Game settings snapshot.</param>
/// <param name="Players">Participating players.</param>
/// <param name="CreatedAt">When the game was created.</param>
/// <param name="StartedAt">When the game started (null if not yet started).</param>
/// <param name="EndedAt">When the game ended (null if not finished).</param>
/// <param name="TurnStartedAt">When the current player's turn started.</param>
/// <param name="Round">Current round, starting at 1 (0 in the Lobby). Secret missions cannot win the game in round 1.</param>
/// <param name="PendingConquest">A conquered territory waiting for troops to move in, or null when nothing is pending.</param>
/// <param name="CardSetsTraded">Card sets traded by all players so far.</param>
/// <param name="UpcomingTradeValues">
/// What the next three card trades give, the next one first, with <see cref="CardTradeMode.Progressive"/>.
/// Empty with <see cref="CardTradeMode.Fixed"/>, where the value depends on the cards.
/// </param>
public sealed record GameDetailResponse(
    Guid Id, long Version, Guid HostId, GameState State, Guid? WinnerId,
    Guid? CurrentPlayerId, GamePhase CurrentPhase,
    GameSettingResponse? Settings,
    IEnumerable<PlayerSummaryResponse> Players,
    DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? EndedAt,
    DateTimeOffset? TurnStartedAt, int Round,
    PendingConquestResponse? PendingConquest,
    int CardSetsTraded, IReadOnlyList<int> UpcomingTradeValues)
{
    private const int UpcomingTradeValuesShown = 3;

    /// <param name="g">The game.</param>
    /// <param name="visibleTerritories">
    /// The territories the receiver may see under fog of war, or null when the game has no fog.
    /// </param>
    /// <param name="currentPlayerHandSize">How many cards the player whose turn it is holds.</param>
    internal static GameDetailResponse From(Game g, IReadOnlySet<string>? visibleTerritories, int currentPlayerHandSize) =>
        new(g.Id, g.Version, g.HostId, g.State, g.WinnerId, g.CurrentPlayerId, g.CurrentPhase,
            g.Settings is null ? null : GameSettingResponse.From(g.Settings),
            g.Players.OrderBy(p => p.TurnOrder)
                .Select(p => PlayerSummaryResponse.From(p, g.MustTradeCards(p.Id, currentPlayerHandSize)))
                .ToList(),
            g.CreatedAt, g.StartedAt, g.EndedAt, g.TurnStartedAt, g.Round,
            PendingConquestResponse.For(g, visibleTerritories),
            g.BonusCardTradeCount, g.UpcomingCardTradeValues(UpcomingTradeValuesShown));
}

/// <summary>
/// A conquered territory waiting for the attacker to move troops in (<c>POST …/gameplay/conquest</c>).
/// Ids are territory state ids (<see cref="TerritoryResponse.Id"/>).
/// </summary>
/// <param name="FromTerritoryId">The territory that attacked.</param>
/// <param name="ToTerritoryId">The conquered territory, waiting for troops.</param>
/// <param name="MinTroops">The fewest troops that must move in.</param>
/// <param name="MaxTroops">The most troops that may move in.</param>
public sealed record PendingConquestResponse(Guid FromTerritoryId, Guid ToTerritoryId, int MinTroops, int MaxTroops)
{
    /// <summary>Null when nothing is pending, or under fog of war when the receiver cannot see both territories.</summary>
    internal static PendingConquestResponse? For(Game game, IReadOnlySet<string>? visibleTerritories)
    {
        if (game.FindPendingConquest() is not { } pending)
            return null;
        if (visibleTerritories is not null &&
            !(visibleTerritories.Contains(pending.From.Identifier) && visibleTerritories.Contains(pending.To.Identifier)))
            return null;

        return new PendingConquestResponse(pending.From.Id, pending.To.Id, pending.MinTroops, pending.MaxTroops);
    }
}

/// <summary>
/// Pushed to clients over the game hub after every change: the same shapes as
/// <c>GET /api/games/{id}</c> and <c>GET /api/games/{id}/territories</c>, filtered for the receiver.
/// </summary>
/// <param name="Game">The game as the receiver may see it.</param>
/// <param name="Territories">The territories the receiver may see, ordered by identifier.</param>
public sealed record GameUpdateMessage(GameDetailResponse Game, IReadOnlyList<TerritoryResponse> Territories);

/// <summary>
/// The territories the current player has picked, sent over the game hub as a visual hint for the
/// other players. Ids are territory state ids (<see cref="TerritoryResponse.Id"/>). Both null clears the selection.
/// </summary>
public sealed record SelectTerritoriesRequest(Guid? SourceTerritoryId, Guid? TargetTerritoryId);

/// <summary>
/// Pushed over the game hub when the current player's selection changes. Under fog of war a territory
/// the receiver cannot see is sent as null.
/// </summary>
/// <param name="PlayerId">The selecting player's id (<see cref="PlayerSummaryResponse.Id"/>), not the user id.</param>
public sealed record TerritorySelectionDto(
    Guid GameId, Guid PlayerId, Guid? SourceTerritoryId, Guid? TargetTerritoryId);

/// <summary>Game configuration snapshot.</summary>
/// <param name="BlizzardCount">Blizzard mode: territories made impassable at start. 0 = off.</param>
/// <param name="CardTradeMode">How traded bonus card sets are valued: Progressive or Fixed.</param>
public sealed record GameSettingResponse(
    Guid Id, Guid GameId, int MaxPlayers,
    int TurnTimeLimit, bool HasFogOfWar, bool HasMissions, GameVictoryMode VictoryMode,
    int BlizzardCount, CardTradeMode CardTradeMode)
{
    internal static GameSettingResponse From(GameSetting s) =>
        new(s.Id, s.GameId, s.MaxPlayers, s.TurnTimeLimit, s.HasFogOfWar,
            s.HasMissions, s.VictoryMode, s.BlizzardCount, s.CardTradeMode);
}

/// <summary>Lightweight player summary embedded in game responses.</summary>
/// <param name="UserName">The player's public in-game name. Requires <see cref="Player.User"/> to be loaded.</param>
/// <param name="MustTradeCards">
/// It is this player's turn and they hold so many cards that they must trade before going on.
/// </param>
public sealed record PlayerSummaryResponse(
    Guid Id, Guid UserId, string UserName, string Color, int TurnOrder, int ReinforcementTroops, bool IsEliminated,
    bool MustTradeCards)
{
    internal static PlayerSummaryResponse From(Player p, bool mustTradeCards) =>
        new(p.Id, p.UserId, PlayerNames.Of(p), p.Color, p.TurnOrder, p.ReinforcementTroops, p.IsEliminated, mustTradeCards);
}

internal static class PlayerNames
{
    // Every repository query that builds game responses includes the user. The fallback only
    // matters for in-memory games in tests, which have no users.
    public static string Of(Player p) => p.User?.Username ?? string.Empty;
}

/// <summary>Payload to create a new game. All fields are optional; defaults apply.</summary>
/// <param name="MaxPlayers">2–6. Default: 6.</param>
/// <param name="TurnTimeLimit">Per-turn time limit in seconds. 0 = unlimited.</param>
/// <param name="HasFogOfWar">Enable fog-of-war. Default: false.</param>
/// <param name="HasMissions">Enable secret mission cards. Default: false.</param>
/// <param name="BlizzardCount">Blizzard mode: territories made impassable at start. Default: 0 (off).</param>
/// <param name="VictoryMode">How the game is won. Overrides HasMissions when set.</param>
/// <param name="Color">When set, the host joins the game with this color in the same save,
/// so a game is never left behind without its host. Default: the host is not a player yet.</param>
/// <param name="CardTradeMode">How traded bonus card sets are valued. Default: Progressive.</param>
public sealed record CreateGameRequest(
    int? MaxPlayers = null, int? TurnTimeLimit = null,
    bool? HasFogOfWar = null, bool? HasMissions = null, int? BlizzardCount = null,
    GameVictoryMode? VictoryMode = null,
    string? Color = null, CardTradeMode? CardTradeMode = null);

/// <summary>Payload to fully replace game settings.</summary>
/// <param name="BlizzardCount">Blizzard mode: territories made impassable at start. 0 = off.</param>
/// <param name="CardTradeMode">How traded bonus card sets are valued. Default: Progressive.</param>
public sealed record UpdateGameSettingRequest(
    int MaxPlayers, int TurnTimeLimit,
    bool HasFogOfWar, bool HasMissions, int BlizzardCount = 0,
    GameVictoryMode? VictoryMode = null,
    CardTradeMode? CardTradeMode = null);

/// <summary>Payload to change the current game phase.</summary>
/// <param name="Phase">New phase.</param>
public sealed record SetPhaseRequest(GamePhase Phase);

/// <summary>Payload to move troops during the current player's Fortify phase.</summary>
public sealed record FortifyRequest(Guid FromTerritoryId, Guid ToTerritoryId, int Troops);

/// <summary>Minimal player info embedded in the game list.</summary>
/// <param name="Id">Player ID.</param>
/// <param name="UserId">Domain user ID of the player.</param>
/// <param name="UserName">The player's user name, so lists can show who plays (and who won).</param>
/// <param name="Color">The player's color.</param>
public sealed record LobbyPlayerResponse(Guid Id, Guid UserId, string UserName, string Color)
{
    internal static LobbyPlayerResponse From(Player p) =>
        new(p.Id, p.UserId, PlayerNames.Of(p), p.Color);
}
