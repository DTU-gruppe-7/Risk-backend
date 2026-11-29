using Microsoft.AspNetCore.SignalR;
using Risk.Application.Games;
using Risk.Application.Interfaces.Services;

namespace Risk.Api.Realtime.Lobby;

/// <summary>Delivers lobby changes through <see cref="LobbyHub"/>. Works outside hub calls too (requests, background work).</summary>
public sealed class SignalRLobbyRealtime(IHubContext<LobbyHub, ILobbyClient> hub) : ILobbyRealtime
{
    public Task SendGameChangedAsync(GameSummaryResponse game) =>
        hub.Clients.Group(RealtimeGroups.Lobby).GameChanged(game);

    public Task SendGameRemovedAsync(Guid gameId) =>
        hub.Clients.Group(RealtimeGroups.Lobby).GameRemoved(gameId);
}
