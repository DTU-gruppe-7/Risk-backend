using Risk.Domain.Entities;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;

namespace Risk.Tests.Domain;

/// <summary>A won game is only finished once every player still in it has seen the result, or after a day.</summary>
public class GameConclusionTests
{
    private static readonly MapGraph Map = ClassicMap.Graph;

    private sealed record Setup(Game Game, Player Red, Player Blue, Player Green);

    /// <summary>Three players; Green is eliminated and Red has won.</summary>
    private static Setup CreateWon()
    {
        var game = new Game(Guid.NewGuid());
        var red = game.AddPlayer(Guid.NewGuid(), "red");
        var blue = game.AddPlayer(Guid.NewGuid(), "blue");
        var green = game.AddPlayer(Guid.NewGuid(), "green");
        game.StartInJoinOrder(Map);

        foreach (var territory in game.Territories.Where(t => t.OwnerId == green.Id).ToList())
            territory.TransferOwnership(red.Id, 1);
        game.EliminatePlayer(green.Id);
        game.DeclareWinner(red.Id);
        return new Setup(game, red, blue, green);
    }

    [Fact]
    public void A_won_game_waits_for_the_players_to_see_the_result()
    {
        var s = CreateWon();

        Assert.Equal(GameState.Concluding, s.Game.State);
        Assert.Equal(s.Red.Id, s.Game.WinnerId);
        Assert.Null(s.Game.CurrentPlayerId);
        Assert.NotNull(s.Game.EndedAt);
    }

    [Fact]
    public void The_game_is_finished_once_every_player_still_in_it_has_seen_the_result()
    {
        var s = CreateWon();

        s.Game.AcknowledgeResult(s.Red.Id);
        Assert.Equal(GameState.Concluding, s.Game.State);
        Assert.True(s.Red.HasSeenResult);

        // Green is eliminated, so the game does not wait for them.
        s.Game.AcknowledgeResult(s.Blue.Id);
        Assert.Equal(GameState.Finished, s.Game.State);
    }

    [Fact]
    public void An_eliminated_player_seeing_the_result_does_not_finish_the_game()
    {
        var s = CreateWon();

        s.Game.AcknowledgeResult(s.Green.Id);
        s.Game.AcknowledgeResult(s.Red.Id);

        Assert.True(s.Green.HasSeenResult);
        Assert.Equal(GameState.Concluding, s.Game.State);
    }

    [Fact]
    public void Seeing_the_result_again_changes_nothing()
    {
        var s = CreateWon();
        s.Game.AcknowledgeResult(s.Red.Id);
        var version = s.Game.Version;

        s.Game.AcknowledgeResult(s.Red.Id);
        Assert.Equal(version, s.Game.Version);

        s.Game.AcknowledgeResult(s.Blue.Id);
        s.Game.AcknowledgeResult(s.Blue.Id);
        Assert.Equal(GameState.Finished, s.Game.State);
    }

    [Fact]
    public void The_result_cannot_be_seen_before_the_game_is_won()
    {
        var game = new Game(Guid.NewGuid());
        var red = game.AddPlayer(Guid.NewGuid(), "red");
        game.AddPlayer(Guid.NewGuid(), "blue");
        game.StartInJoinOrder(Map);

        Assert.Throws<BusinessRuleException>(() => game.AcknowledgeResult(red.Id));
        Assert.False(red.HasSeenResult);
    }

    [Fact]
    public void A_won_game_is_finished_after_the_timeout_even_if_not_everyone_has_seen_it()
    {
        var s = CreateWon();
        var wonAt = s.Game.EndedAt!.Value;

        Assert.False(s.Game.FinishIfConclusionExpired(wonAt + Game.ConclusionTimeout - TimeSpan.FromSeconds(1)));
        Assert.Equal(GameState.Concluding, s.Game.State);

        Assert.True(s.Game.FinishIfConclusionExpired(wonAt + Game.ConclusionTimeout));
        Assert.Equal(GameState.Finished, s.Game.State);
        Assert.False(s.Game.FinishIfConclusionExpired(wonAt + Game.ConclusionTimeout * 2));
    }
}
