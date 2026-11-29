using Risk.Domain.Entities;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;
using Risk.Domain.Services;

namespace Risk.Tests.Domain;

public class BoardSetupAndTurnRulesTests
{
    private static readonly MapGraph Map = ClassicMap.Graph;

    [Fact]
    public void Create_territories_makes_one_state_per_map_territory_with_the_asked_blizzards()
    {
        var territories = BoardSetup.CreateTerritories(Guid.NewGuid(), Map, blizzardCount: 3, minPlayable: 2, new Random(7));

        Assert.Equal(Map.TerritoryIds.Count, territories.Count);
        Assert.Equal(3, territories.Count(territory => territory.IsBlizzard));
        Assert.All(territories, territory => Assert.Null(territory.OwnerId));
    }

    [Fact]
    public void Deal_gives_every_playable_territory_an_owner_and_every_player_the_classic_starting_troops()
    {
        var game = new Game(Guid.NewGuid());
        var players = new[] { game.AddPlayer(Guid.NewGuid(), "red"), game.AddPlayer(Guid.NewGuid(), "blue"), game.AddPlayer(Guid.NewGuid(), "green") };
        var territories = BoardSetup.CreateTerritories(game.Id, Map, blizzardCount: 2, minPlayable: players.Length, new Random(3));

        BoardSetup.Deal(territories, players, new Random(3));

        Assert.All(territories.Where(t => !t.IsBlizzard), territory => Assert.NotNull(territory.OwnerId));
        Assert.All(territories.Where(t => t.IsBlizzard), territory => Assert.Null(territory.OwnerId));
        foreach (var player in players)
            Assert.Equal(ReinforcementRules.StartingTroops(players.Length),
                territories.Where(t => t.OwnerId == player.Id).Sum(t => t.TroopCount));
    }

    [Theory]
    [InlineData(GamePhase.Deployment, GamePhase.Attack)]
    [InlineData(GamePhase.Attack, GamePhase.Fortify)]
    [InlineData(GamePhase.Fortify, GamePhase.Deployment)]
    public void Phases_follow_each_other_in_a_cycle(GamePhase current, GamePhase next) =>
        Assert.Equal(next, TurnRules.NextPhase(current));

    [Fact]
    public void The_next_player_follows_the_turn_order_and_wrapping_around_starts_a_new_round()
    {
        var game = new Game(Guid.NewGuid());
        var first = game.AddPlayer(Guid.NewGuid(), "red");
        var second = game.AddPlayer(Guid.NewGuid(), "blue");

        Assert.Equal((first, true), TurnRules.NextPlayer(game.Players, currentPlayerId: null));
        Assert.Equal((second, false), TurnRules.NextPlayer(game.Players, first.Id));
        Assert.Equal((first, true), TurnRules.NextPlayer(game.Players, second.Id));
    }

    [Fact]
    public void There_is_no_next_player_without_players() =>
        Assert.Throws<BusinessRuleException>(() => TurnRules.NextPlayer([], currentPlayerId: null));

    [Fact]
    public void Random_seats_hand_out_each_seat_once()
    {
        var seats = TurnRules.RandomSeats(5, new Random(11));

        Assert.Equal([1, 2, 3, 4, 5], seats.Order());
    }
}
