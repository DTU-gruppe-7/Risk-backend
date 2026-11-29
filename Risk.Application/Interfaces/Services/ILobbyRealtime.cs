using Risk.Application.Games;

namespace Risk.Application.Interfaces.Services;

/// <summary>
/// Pushes changes to the game list to everyone in the lobby. Implemented in the API with SignalR.
/// The lobby shows the same list to every user, so there is no per-viewer filtering.
/// </summary>
public interface ILobbyRealtime
{
    /// <summary>A game was created, or its players, settings or state changed.</summary>
    Task SendGameChangedAsync(GameSummaryResponse game);

    /// <summary>A game no longer exists.</summary>
    Task SendGameRemovedAsync(Guid gameId);
}
