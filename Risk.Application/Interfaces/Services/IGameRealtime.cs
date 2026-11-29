using Risk.Application.Cards;
using Risk.Application.Gameplay;
using Risk.Application.Games;
using Risk.Application.Realtime;

namespace Risk.Application.Interfaces.Services;

/// <summary>
/// Pushes game state to the clients watching a game. Implemented in the API with SignalR,
/// so Application decides what each viewer may see without knowing how it is delivered.
/// </summary>
public interface IGameRealtime
{
    /// <summary>Sends the same update to every connection watching the game.</summary>
    Task SendToGameAsync(Guid gameId, GameUpdateMessage update);

    /// <summary>Sends an update only to the given user's connections watching the game.</summary>
    Task SendToUserInGameAsync(Guid gameId, Guid userId, GameUpdateMessage update);

    /// <summary>Sends a territory selection only to the given user's connections watching the game.</summary>
    Task SendSelectionToUserInGameAsync(Guid gameId, Guid userId, TerritorySelectionDto selection);

    /// <summary>Tells the given user, and only them, which cards they just got.</summary>
    Task SendCardsReceivedToUserInGameAsync(Guid gameId, Guid userId, CardsReceivedMessage received);

    /// <summary>Shows the given user an attack roll another player made.</summary>
    Task SendAttackRolledToUserInGameAsync(Guid gameId, Guid userId, AttackRolledMessage roll);
}
