using Risk.Domain.Entities;
using Risk.Domain.Exceptions;
using Risk.Domain.Map;

namespace Risk.Tests.Domain;

public class TerritoryTests
{
    private static Territory NewTerritory() => new(Guid.NewGuid(), " North-Africa ");

    [Fact]
    public void Identifier_is_normalised()
    {
        Assert.Equal("north-africa", NewTerritory().Identifier);
    }

    [Fact]
    public void Constructor_requires_a_game()
    {
        Assert.Throws<DomainValidationException>(() => new Territory(Guid.Empty, "alaska"));
    }

    [Fact]
    public void Claim_sets_owner_and_troops_and_cannot_be_repeated()
    {
        var territory = NewTerritory();
        var player = Guid.NewGuid();

        territory.Claim(player, 3);

        Assert.Equal(player, territory.OwnerId);
        Assert.Equal(3, territory.TroopCount);
        Assert.Throws<BusinessRuleException>(() => territory.Claim(Guid.NewGuid()));
    }

    [Fact]
    public void Blizzard_cannot_be_claimed_reinforced_or_conquered()
    {
        var territory = NewTerritory();

        territory.MakeBlizzard();

        Assert.True(territory.IsBlizzard);
        Assert.Throws<BusinessRuleException>(() => territory.Claim(Guid.NewGuid()));
        Assert.Throws<BusinessRuleException>(() => territory.AddTroops(1));
        Assert.Throws<BusinessRuleException>(() => territory.TransferOwnership(Guid.NewGuid(), 1));
    }

    [Fact]
    public void Occupied_territory_cannot_become_a_blizzard()
    {
        var territory = NewTerritory();
        territory.Claim(Guid.NewGuid());

        Assert.Throws<BusinessRuleException>(territory.MakeBlizzard);
    }
}

public class CardTests
{
    [Fact]
    public void Used_bonus_card_cannot_be_assigned_or_used_again()
    {
        var card = new BonusCard(Guid.NewGuid(), BonusCardType.Cavalry, "Alaska");
        card.AssignToPlayer(Guid.NewGuid());

        card.MarkAsUsed();

        Assert.Null(card.PlayerId);
        Assert.Throws<BusinessRuleException>(card.MarkAsUsed);
        Assert.Throws<BusinessRuleException>(() => card.AssignToPlayer(Guid.NewGuid()));
    }

    [Fact]
    public void Mission_must_be_assigned_before_it_can_be_completed()
    {
        var game = new Game(Guid.NewGuid());
        var player = game.AddPlayer(Guid.NewGuid(), "red");
        var opponent = game.AddPlayer(Guid.NewGuid(), "blue");
        game.StartInJoinOrder(ClassicMap.Graph);
        var mission = new MissionCard(
            game.Id, "Conquer the world", "Hold every territory.",
            MissionObjectiveType.ControlAllTerritories);

        Assert.Throws<BusinessRuleException>(() =>
            mission.Complete(game, ClassicMap.Graph));

        mission.AssignToPlayer(player.Id);
        game.PlayTurn(player);
        game.PlayTurn(opponent);
        foreach (var territory in game.Territories.Where(t => t.OwnerId == opponent.Id).ToList())
            territory.TransferOwnership(player.Id, 1);

        mission.Complete(game, ClassicMap.Graph);
        Assert.True(mission.IsCompleted);
        Assert.Throws<BusinessRuleException>(() =>
            mission.Complete(game, ClassicMap.Graph));
    }

    [Fact]
    public void Mission_cannot_be_completed_in_the_first_round_even_when_its_objective_is_met()
    {
        var game = new Game(Guid.NewGuid());
        var player = game.AddPlayer(Guid.NewGuid(), "red");
        var opponent = game.AddPlayer(Guid.NewGuid(), "blue");
        game.StartInJoinOrder(ClassicMap.Graph);
        var mission = new MissionCard(
            game.Id, "Conquer the world", "Hold every territory.",
            MissionObjectiveType.ControlAllTerritories);
        mission.AssignToPlayer(player.Id);
        foreach (var territory in game.Territories.Where(t => t.OwnerId == opponent.Id).ToList())
            territory.TransferOwnership(player.Id, 1);

        Assert.False(mission.CanBeCompleted(game, ClassicMap.Graph));
        Assert.Throws<BusinessRuleException>(() => mission.Complete(game, ClassicMap.Graph));
        Assert.False(mission.IsCompleted);
    }
}
