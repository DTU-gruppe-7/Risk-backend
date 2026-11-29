using Risk.Application.Games;

namespace Risk.Api.Realtime.Lobby;

/// <summary>What the lobby hub can call on the client. Method names must match the frontend's <c>LobbyHubEvents</c>.</summary>
public interface ILobbyClient
{
    /// <summary>A game was created, or its players, settings or state changed.</summary>
    Task GameChanged(GameSummaryResponse game);

    /// <summary>A game no longer exists.</summary>
    Task GameRemoved(Guid gameId);
}

/// <summary>
/// Live changes to the game list at <c>/hubs/lobby</c>. Every logged-in user may watch, like
/// <c>GET /api/games</c>. Changes are sent by <see cref="SignalRLobbyRealtime"/> after every saved change.
/// </summary>
public sealed class LobbyHub : RealtimeHub<ILobbyClient>
{
    /// <summary>
    /// Starts receiving changes. The client fetches the list itself after joining, so nothing
    /// that happened before the join is missed.
    /// </summary>
    public Task JoinLobby() => AddToGroupsAsync(RealtimeGroups.Lobby);

    public Task LeaveLobby() => RemoveFromGroupsAsync(RealtimeGroups.Lobby);
}
