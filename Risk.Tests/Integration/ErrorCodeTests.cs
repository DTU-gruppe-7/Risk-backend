using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Risk.Tests.Integration;

/// <summary>
/// Every rejected request names the broken rule in ProblemDetails' <c>code</c>. The frontend shows its own
/// Danish text for the code, while <c>detail</c> stays English for logs.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ErrorCodeTests(ApiFixture api)
{
    [Fact]
    public async Task A_broken_game_rule_answers_with_its_code()
    {
        var red = await api.RegisterAsync("red");
        var created = await red.Http.PostAsJsonAsync("/api/games", new { color = "red" });
        var gameId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var again = await red.Http.PostAsJsonAsync($"/api/games/{gameId}/players", new { color = "blue" });

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var problem = await again.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("AlreadyJoined", problem.GetProperty("code").GetString());
        Assert.Equal("You are already in this game.", problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task A_missing_game_answers_with_the_not_found_code()
    {
        var red = await api.RegisterAsync("red");

        var response = await red.Http.GetAsync($"/api/games/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NotFound", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
