using Risk.Application.Cards;
using Risk.Application.Common;
using Risk.Application.Gameplay;
using Risk.Application.Games;
using Risk.Application.Interfaces.Services;
using Risk.Application.Realtime;
using Risk.Domain.Entities;
using Risk.Domain.Events;
using Risk.Domain.Map;
using Risk.Tests.Domain;

namespace Risk.Tests.Application;

/// <summary>
/// The domain events that replace the unit of work's change tracking, and how they turn into realtime pushes.
/// </summary>
public class DomainEventTests
{
    private static readonly MapGraph Map = ClassicMap.Graph;

    private static Game StartedGame(out Player red, out Player blue)
    {
        var game = new Game(Guid.NewGuid());
        red = game.AddPlayer(Guid.NewGuid(), "red");
        blue = game.AddPlayer(Guid.NewGuid(), "blue");
        game.StartInJoinOrder(Map);
        game.TakeDomainEvents();
        return game;
    }

    // ---- Raised by the domain ------------------------------------------------

    [Fact]
    public void A_new_game_is_announced_to_its_watchers_and_the_lobby()
    {
        var game = new Game(Guid.NewGuid());

        Assert.Equal([new GameChanged(game.Id), new GameSummaryChanged(game.Id)], game.TakeDomainEvents());
        Assert.Empty(game.TakeDomainEvents());
    }

    [Fact]
    public void Joining_changes_what_the_lobby_shows()
    {
        var game = new Game(Guid.NewGuid());
        game.TakeDomainEvents();

        game.AddPlayer(Guid.NewGuid(), "red");

        Assert.Contains(new GameSummaryChanged(game.Id), game.TakeDomainEvents());
    }

    [Fact]
    public void A_move_in_a_running_game_does_not_reach_the_lobby()
    {
        var game = StartedGame(out var red, out _);
        var territory = game.Territories.First(t => t.OwnerId == red.Id);

        game.DeployTroops(red.Id, territory, 1);

        var events = game.TakeDomainEvents();
        Assert.Contains(new GameChanged(game.Id), events);
        Assert.DoesNotContain(events, e => e is GameSummaryChanged);
    }

    [Fact]
    public void Winning_the_game_changes_what_the_lobby_shows()
    {
        var game = StartedGame(out var red, out _);

        game.FinishWithWinner(red.Id);

        Assert.Contains(new GameSummaryChanged(game.Id), game.TakeDomainEvents());
    }

    [Fact]
    public void A_card_that_changes_hands_says_who_held_it_before()
    {
        var card = new BonusCard(Guid.NewGuid(), BonusCardType.Infantry, "alaska");
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        card.AssignToPlayer(first);
        card.AssignToPlayer(first);
        card.AssignToPlayer(second);

        Assert.Equal(
            [new BonusCardHandedOver(card, null), new BonusCardHandedOver(card, first)],
            card.TakeDomainEvents());
    }

    // ---- Turned into realtime changes ----------------------------------------

    [Fact]
    public void Changes_name_every_game_once_and_cards_count_as_a_change_to_their_game()
    {
        var gameId = Guid.NewGuid();
        var otherGameId = Guid.NewGuid();
        var card = new BonusCard(otherGameId, BonusCardType.Cavalry);
        card.AssignToPlayer(Guid.NewGuid());

        var changes = RealtimeChanges.From(
            [new GameChanged(gameId), new GameChanged(gameId), new GameSummaryChanged(gameId), .. card.TakeDomainEvents()]);

        Assert.Equal([gameId, otherGameId], changes.GameIds);
        Assert.Equal([gameId], changes.LobbyGameIds);
    }

    [Fact]
    public void A_card_passed_on_twice_in_one_change_is_announced_once_to_its_last_holder()
    {
        var card = new BonusCard(Guid.NewGuid(), BonusCardType.Artillery);
        var first = Guid.NewGuid();
        card.AssignToPlayer(first);
        card.TakeDomainEvents();

        card.AssignToPlayer(Guid.NewGuid());
        var last = Guid.NewGuid();
        card.AssignToPlayer(last);

        var handover = Assert.Single(RealtimeChanges.From(card.TakeDomainEvents()).CardHandovers);
        Assert.Equal(first, handover.PreviousPlayerId);
        Assert.Equal(last, handover.Card.PlayerId);
    }

    [Fact]
    public void A_card_back_with_its_first_holder_by_the_end_is_not_announced()
    {
        var card = new BonusCard(Guid.NewGuid(), BonusCardType.Wild);
        var holder = Guid.NewGuid();
        card.AssignToPlayer(holder);
        card.TakeDomainEvents();

        card.AssignToPlayer(Guid.NewGuid());
        card.AssignToPlayer(holder);

        Assert.Empty(RealtimeChanges.From(card.TakeDomainEvents()).CardHandovers);
    }

    // ---- Dispatched to the hubs ----------------------------------------------

    [Fact]
    public async Task A_failed_game_push_does_not_hold_back_the_lobby_and_is_reported()
    {
        var game = new Game(Guid.NewGuid());
        var games = new FakeGameRepository();
        games.Add(game);
        var lobby = new RecordingLobbyRealtime();
        var dispatcher = new RealtimeEventDispatcher(
            new GameUpdatePublisher(games, new FakeMapRepository(), new ThrowingGameRealtime(),
                new ForcedCardTradeGuard(new FakeBonusCardRepository()), new AttackRollFeed()),
            new LobbyUpdatePublisher(games, lobby));

        var failure = await Assert.ThrowsAsync<AggregateException>(() => dispatcher.DispatchAsync(game.TakeDomainEvents()));

        Assert.Single(failure.InnerExceptions);
        Assert.Equal([game.Id], lobby.Changed);
    }

    private sealed class RecordingLobbyRealtime : ILobbyRealtime
    {
        public List<Guid> Changed { get; } = [];

        public Task SendGameChangedAsync(GameSummaryResponse game)
        {
            Changed.Add(game.Id);
            return Task.CompletedTask;
        }

        public Task SendGameRemovedAsync(Guid gameId) => Task.CompletedTask;
    }

    private sealed class ThrowingGameRealtime : IGameRealtime
    {
        private static Task Fail() => throw new InvalidOperationException("The hub is down.");

        public Task SendToGameAsync(Guid gameId, GameUpdateMessage update) => Fail();
        public Task SendToUserInGameAsync(Guid gameId, Guid userId, GameUpdateMessage update) => Fail();
        public Task SendSelectionToUserInGameAsync(Guid gameId, Guid userId, TerritorySelectionDto selection) => Fail();
        public Task SendCardsReceivedToUserInGameAsync(Guid gameId, Guid userId, CardsReceivedMessage received) => Fail();
        public Task SendAttackRolledToUserInGameAsync(Guid gameId, Guid userId, AttackRolledMessage roll) => Fail();
    }
}
