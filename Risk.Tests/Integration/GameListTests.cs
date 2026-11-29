using System.Net.Http.Json;
using System.Text.Json;

namespace Risk.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class GameListTests(ApiFixture api)
{
    [Fact]
    public async Task The_game_list_can_be_filtered_by_several_states()
    {
        var red = await api.RegisterAsync("red");
        var blue = await api.RegisterAsync("blue");
        var open = await CreateGameAsync(red, hostPlays: true);
        var finished = await CreateFinishedGameAsync(red, hostPlays: true, blue);

        var ids = await IdsAsync(red, "/api/games?state=Lobby&state=InProgress");

        Assert.Contains(open, ids);
        Assert.DoesNotContain(finished, ids);
    }

    [Fact]
    public async Task My_finished_games_are_the_finished_games_I_play_in_or_host()
    {
        var red = await api.RegisterAsync("red");
        var blue = await api.RegisterAsync("blue");
        var green = await api.RegisterAsync("green");

        var open = await CreateGameAsync(red, hostPlays: true);
        var played = await CreateFinishedGameAsync(red, hostPlays: true, blue);
        var hosted = await CreateFinishedGameAsync(red, hostPlays: false, blue, green);
        var joined = await CreateFinishedGameAsync(blue, hostPlays: true, red);
        var notMine = await CreateFinishedGameAsync(blue, hostPlays: true, green);

        var games = await red.Http.GetFromJsonAsync<JsonElement>("/api/users/me/games?state=Finished");
        var ids = games.EnumerateArray().Select(g => g.GetProperty("id").GetGuid()).ToList();

        // The most recently ended first.
        Assert.Equal([joined, hosted, played], ids);
        Assert.DoesNotContain(open, ids);
        Assert.DoesNotContain(notMine, ids);

        // The players' names, so the list can show who won and who it was against.
        var playedGame = games.EnumerateArray().Single(g => g.GetProperty("id").GetGuid() == played);
        Assert.Equal(
            new[] { red.UserName, blue.UserName }.Order(),
            playedGame.GetProperty("players").EnumerateArray().Select(p => p.GetProperty("userName").GetString()).Order());
        Assert.All(games.EnumerateArray(), g =>
        {
            Assert.Equal("Finished", g.GetProperty("state").GetString());
            Assert.Equal(JsonValueKind.String, g.GetProperty("endedAt").ValueKind);
        });

        var nobody = await api.RegisterAsync("nobody");
        Assert.Empty(await IdsAsync(nobody, "/api/users/me/games?state=Finished"));
    }

    private static async Task<Guid> CreateGameAsync(TestUser host, bool hostPlays)
    {
        var created = hostPlays
            ? await host.Http.PostAsJsonAsync("/api/games", new { color = "red" })
            : await host.Http.PostAsJsonAsync("/api/games", new { });
        created.EnsureSuccessStatusCode();
        return (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
    }

    /// <summary>A game the others join, the host starts and then ends.</summary>
    private static async Task<Guid> CreateFinishedGameAsync(TestUser host, bool hostPlays, params TestUser[] others)
    {
        var gameId = await CreateGameAsync(host, hostPlays);
        var colors = new Queue<string>(["blue", "green", "yellow"]);
        foreach (var player in others)
            (await player.Http.PostAsJsonAsync($"/api/games/{gameId}/players", new { color = colors.Dequeue() }))
                .EnsureSuccessStatusCode();

        (await host.Http.PutAsync($"/api/games/{gameId}/start", null)).EnsureSuccessStatusCode();
        (await host.Http.PutAsync($"/api/games/{gameId}/end", null)).EnsureSuccessStatusCode();
        return gameId;
    }

    private static async Task<List<Guid>> IdsAsync(TestUser user, string url) =>
        (await user.Http.GetFromJsonAsync<JsonElement>(url))
        .EnumerateArray().Select(g => g.GetProperty("id").GetGuid()).ToList();
}
