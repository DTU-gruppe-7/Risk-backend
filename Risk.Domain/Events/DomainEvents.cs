using Risk.Domain.Entities;

namespace Risk.Domain.Events;

/// <summary>Something that happened in the domain, which others may react to once the change is saved.</summary>
public interface IDomainEvent;

/// <summary>Anything about the game changed: its state, players, territories or cards.</summary>
public sealed record GameChanged(Guid GameId) : IDomainEvent;

/// <summary>
/// What the game list shows changed: the game was created, players joined or left, the settings
/// changed or the game started or ended. Moves in a running game do not raise it.
/// </summary>
public sealed record GameSummaryChanged(Guid GameId) : IDomainEvent;

/// <summary>A bonus card got a new holder.</summary>
/// <param name="PreviousPlayerId">Who held the card before, or null when it came from the draw pile.</param>
public sealed record BonusCardHandedOver(BonusCard Card, Guid? PreviousPlayerId) : IDomainEvent;
