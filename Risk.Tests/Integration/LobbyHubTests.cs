using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;

namespace Risk.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class LobbyHubTests(ApiFixture api)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task The_lobby_receives_created_joined_left_and_started_games()
    {
        var red = await api.RegisterAsync("red");
        var blue = await api.RegisterAsync("blue");
        var watcher = await api.RegisterAsync("watcher");

        await using var hub = await api.ConnectLobbyHubAsync(watcher);
        var changes = Collect(hub);
        await hub.InvokeAsync("JoinLobby");

        var created = await red.Http.PostAsJsonAsync("/api/games", new { color = "red" });
        created.EnsureSuccessStatusCode();
        var gameId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var first = await NextAsync(changes, gameId, g => g.GetProperty("playerCount").GetInt32() == 1);
        Assert.Equal("Lobby", first.GetProperty("state").GetString());
        Assert.Equal(red.Id, first.GetProperty("hostId").GetGuid());
        Assert.Equal(red.UserName, first.GetProperty("players")[0].GetProperty("userName").GetString());

        var joinResponse = await blue.Http.PostAsJsonAsync($"/api/games/{gameId}/players", new { color = "blue" });
        joinResponse.EnsureSuccessStatusCode();
        var joined = await NextAsync(changes, gameId, g => g.GetProperty("playerCount").GetInt32() == 2);
        Assert.True(joined.GetProperty("version").GetInt64() > first.GetProperty("version").GetInt64());

        var bluePlayerId = (await joinResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await blue.Http.DeleteAsync($"/api/games/{gameId}/players/{bluePlayerId}")).EnsureSuccessStatusCode();
        await NextAsync(changes, gameId, g => g.GetProperty("playerCount").GetInt32() == 1);

        (await blue.Http.PostAsJsonAsync($"/api/games/{gameId}/players", new { color = "blue" })).EnsureSuccessStatusCode();
        await NextAsync(changes, gameId, g => g.GetProperty("playerCount").GetInt32() == 2);

        (await red.Http.PutAsync($"/api/games/{gameId}/start", null)).EnsureSuccessStatusCode();
        await NextAsync(changes, gameId, g => g.GetProperty("state").GetString() == "InProgress");
    }

    [Fact]
    public async Task Moves_in_a_running_game_are_not_sent_to_the_lobby()
    {
        var red = await api.RegisterAsync("red");
        var blue = await api.RegisterAsync("blue");
        var created = await red.Http.PostAsJsonAsync("/api/games", new { color = "red" });
        var gameId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        (await blue.Http.PostAsJsonAsync($"/api/games/{gameId}/players", new { color = "blue" })).EnsureSuccessStatusCode();
        (await red.Http.PutAsync($"/api/games/{gameId}/start", null)).EnsureSuccessStatusCode();

        await using var hub = await api.ConnectLobbyHubAsync(red);
        var changes = Collect(hub);
        await hub.InvokeAsync("JoinLobby");

        // Deploying a troop is a move: it changes the game, but nothing the lobby shows.
        var game = await red.Http.GetFromJsonAsync<JsonElement>($"/api/games/{gameId}");
        var currentPlayerId = game.GetProperty("currentPlayerId").GetString();
        var currentUserId = game.GetProperty("players").EnumerateArray()
            .Single(p => p.GetProperty("id").GetString() == currentPlayerId).GetProperty("userId").GetGuid();
        var mover = currentUserId == red.Id ? red : blue;
        var territories = await mover.Http.GetFromJsonAsync<JsonElement>($"/api/games/{gameId}/territories");
        var own = territories.EnumerateArray().First(t => t.GetProperty("ownerId").GetString() == currentPlayerId);
        (await mover.Http.PutAsJsonAsync(
            $"/api/games/{gameId}/territories/{own.GetProperty("id").GetGuid()}/deploy", new { troops = 1 }))
            .EnsureSuccessStatusCode();

        // Ending the game is a new state, so it is sent. Nothing for the move may come before it.
        (await red.Http.PutAsync($"/api/games/{gameId}/end", null)).EnsureSuccessStatusCode();
        using var timeout = new CancellationTokenSource(Timeout);
        var next = await changes.ReadAsync(timeout.Token);
        Assert.Equal(gameId, next.GetProperty("id").GetGuid());
        Assert.Equal("Finished", next.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Connections_that_have_not_joined_the_lobby_receive_nothing()
    {
        var red = await api.RegisterAsync("red");
        var watcher = await api.RegisterAsync("watcher");

        await using var hub = await api.ConnectLobbyHubAsync(watcher);
        var changes = Collect(hub);
        await hub.InvokeAsync("JoinLobby");
        await hub.InvokeAsync("LeaveLobby");

        (await red.Http.PostAsJsonAsync("/api/games", new { color = "red" })).EnsureSuccessStatusCode();

        await Task.Delay(TimeSpan.FromMilliseconds(500));
        Assert.False(changes.TryRead(out _));
    }

    private static ChannelReader<JsonElement> Collect(HubConnection hub)
    {
        var channel = Channel.CreateUnbounded<JsonElement>();
        hub.On<JsonElement>("GameChanged", game => channel.Writer.TryWrite(game));
        return channel.Reader;
    }

    /// <summary>The next change to the given game matching the predicate. Other games' changes are skipped.</summary>
    private static async Task<JsonElement> NextAsync(
        ChannelReader<JsonElement> changes, Guid gameId, Func<JsonElement, bool> match)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        while (true)
        {
            var game = await changes.ReadAsync(timeout.Token);
            if (game.GetProperty("id").GetGuid() == gameId && match(game))
                return game;
        }
    }
}
