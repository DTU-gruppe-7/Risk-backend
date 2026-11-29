using Risk.Application.Games;
using Risk.Application.Interfaces.Repository;
using Risk.Application.Interfaces.Services;

namespace Risk.Application.Realtime;

/// <summary>
/// Tells the lobby about games whose summary changed. Called by the unit of work only for changes
/// the lobby shows (players, settings, state), so moves in a running game never reach the lobby.
/// </summary>
public sealed class LobbyUpdatePublisher(IGameRepository games, ILobbyRealtime realtime)
{
    public async Task PublishAsync(IReadOnlyCollection<Guid> gameIds, CancellationToken cancellationToken = default)
    {
        foreach (var gameId in gameIds)
        {
            if (await games.GetAsync(gameId, cancellationToken) is { } game)
                await realtime.SendGameChangedAsync(GameSummaryResponse.From(game));
            else
                await realtime.SendGameRemovedAsync(gameId);
        }
    }
}
