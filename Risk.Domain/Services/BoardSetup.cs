using Risk.Domain.Common;
using Risk.Domain.Entities;
using Risk.Domain.Map;

namespace Risk.Domain.Services;

/// <summary>
/// How the board is laid out when a game starts: which territories are blizzards, who owns what and
/// where the starting troops stand. <see cref="Game.Start"/> decides when it happens; this decides how.
/// </summary>
public static class BoardSetup
{
    /// <summary>One territory state per map territory, with <paramref name="blizzardCount"/> of them turned into blizzards.</summary>
    /// <param name="minPlayable">Territories that must stay playable, so every player can get one.</param>
    public static List<Territory> CreateTerritories(
        Guid gameId, MapGraph map, int blizzardCount, int minPlayable, Random random)
    {
        var blizzards = BlizzardPlacement.Choose(map, blizzardCount, minPlayable, random);
        var territories = new List<Territory>(map.TerritoryIds.Count);
        foreach (var id in map.TerritoryIds)
        {
            var territory = new Territory(gameId, id);
            if (blizzards.Contains(id))
                territory.MakeBlizzard();
            territories.Add(territory);
        }

        return territories;
    }

    /// <summary>
    /// Shuffles the playable territories and deals them round-robin in turn order, then places the rest
    /// of each player's classic starting troops at random on their own territories.
    /// </summary>
    public static void Deal(IReadOnlyList<Territory> territories, IReadOnlyList<Player> playersInTurnOrder, Random random)
    {
        var playable = territories.Where(territory => !territory.IsBlizzard).ToList();
        Shuffling.Shuffle(playable, random);

        for (var i = 0; playersInTurnOrder.Count > 0 && i < playable.Count; i++)
            playable[i].Claim(playersInTurnOrder[i % playersInTurnOrder.Count].Id);

        var startingTroops = ReinforcementRules.StartingTroops(playersInTurnOrder.Count);
        foreach (var player in playersInTurnOrder)
        {
            var owned = playable.Where(territory => territory.OwnerId == player.Id).ToList();
            PlaceRandomly(owned, startingTroops - owned.Count, random);
        }
    }

    /// <summary>Adds <paramref name="troops"/> one at a time to randomly chosen territories.</summary>
    public static void PlaceRandomly(IReadOnlyList<Territory> territories, int troops, Random random)
    {
        for (var troop = 0; troop < troops; troop++)
            territories[random.Next(territories.Count)].AddTroops(1);
    }
}
