using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Risk.Tests.Integration;

/// <summary>Email confirmation and password reset through the real API, Identity and database.</summary>
[Collection(ApiCollection.Name)]
public sealed class AccountEmailTests(ApiFixture api)
{
    private const string NewPassword = "a brand new and long password";

    [Fact]
    public async Task Register_does_not_log_in_and_login_is_refused_until_the_email_is_confirmed()
    {
        var (client, email) = await RegisterUnconfirmedAsync("unconfirmed");

        var login = await LoginAsync(client, email, ApiFixture.Password);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal("EmailNotConfirmed", await CodeAsync(login));
        Assert.DoesNotContain(login.Headers, h => h.Key == "Set-Cookie");
    }

    [Fact]
    public async Task A_wrong_password_on_an_unconfirmed_account_gets_the_usual_answer()
    {
        var (client, email) = await RegisterUnconfirmedAsync("unconfirmed-wrong");

        var login = await LoginAsync(client, email, "Wrong-Password-123");

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
    }

    [Fact]
    public async Task The_confirmation_link_logs_in_and_works_only_once()
    {
        var (client, email) = await RegisterUnconfirmedAsync("confirm");
        var (userId, token) = api.Emails.LatestLink(email, "verify-email");

        var confirmed = await client.PostAsJsonAsync("/api/auth/confirm-email", new { userId, token });

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var body = await confirmed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, body.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, ApiFixture.Password)).StatusCode);

        var again = await client.PostAsJsonAsync("/api/auth/confirm-email", new { userId, token });
        Assert.Equal(HttpStatusCode.BadRequest, again.StatusCode);
        Assert.Equal("InvalidToken", await CodeAsync(again));
    }

    [Theory]
    [InlineData("not-a-guid", "dG9rZW4")]
    [InlineData("0197a1b2-0000-7000-8000-000000000000", "dG9rZW4")]
    [InlineData("0197a1b2-0000-7000-8000-000000000000", "not base64url!")]
    public async Task A_broken_confirmation_link_is_rejected(string userId, string token)
    {
        var response = await api.CreateClient().PostAsJsonAsync("/api/auth/confirm-email", new { userId, token });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("InvalidToken", await CodeAsync(response));
    }

    [Fact]
    public async Task Resend_sends_a_new_link_that_works()
    {
        var (client, email) = await RegisterUnconfirmedAsync("resend");

        var resend = await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { email });

        Assert.Equal(HttpStatusCode.Accepted, resend.StatusCode);
        Assert.Equal(2, api.Emails.SentTo(email).Count);
        var (userId, token) = api.Emails.LatestLink(email, "verify-email");
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync("/api/auth/confirm-email", new { userId, token })).StatusCode);
    }

    [Fact]
    public async Task Unknown_addresses_get_the_same_answer_and_no_email()
    {
        var email = $"nobody-{Guid.NewGuid():N}@example.com";
        var client = api.CreateClient();

        Assert.Equal(HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { email })).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted,
            (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email })).StatusCode);
        Assert.Empty(api.Emails.SentTo(email));
    }

    [Fact]
    public async Task Reset_password_sets_the_new_password_and_ends_every_login()
    {
        var user = await api.RegisterAsync("reset-password");
        var otherDevice = api.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(otherDevice, user.Email, ApiFixture.Password)).StatusCode);

        Assert.Equal(HttpStatusCode.Accepted,
            (await user.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email = user.Email })).StatusCode);
        var (userId, token) = api.Emails.LatestLink(user.Email, "reset-password");
        var reset = await api.CreateClient().PostAsJsonAsync("/api/auth/reset-password",
            new { userId, token, newPassword = NewPassword });

        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(user.Http)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(otherDevice)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(api.CreateClient(), user.Email, ApiFixture.Password)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(api.CreateClient(), user.Email, NewPassword)).StatusCode);

        var again = await api.CreateClient().PostAsJsonAsync("/api/auth/reset-password",
            new { userId, token, newPassword = "yet another long password" });
        Assert.Equal("InvalidToken", await CodeAsync(again));
    }

    [Fact]
    public async Task Reset_password_enforces_the_password_policy()
    {
        var user = await api.RegisterAsync("reset-weak");
        await user.Http.PostAsJsonAsync("/api/auth/forgot-password", new { email = user.Email });
        var (userId, token) = api.Emails.LatestLink(user.Email, "reset-password");

        var reset = await api.CreateClient().PostAsJsonAsync("/api/auth/reset-password",
            new { userId, token, newPassword = "password" });

        Assert.Equal(HttpStatusCode.BadRequest, reset.StatusCode);
        var problem = await reset.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(problem.GetProperty("errors").EnumerateObject(),
            error => error.Name.Equals("PasswordTooCommon", StringComparison.OrdinalIgnoreCase));

        // The link was not used up by the failed attempt.
        var retry = await api.CreateClient().PostAsJsonAsync("/api/auth/reset-password",
            new { userId, token, newPassword = NewPassword });
        Assert.Equal(HttpStatusCode.NoContent, retry.StatusCode);
    }

    [Fact]
    public async Task Reset_password_confirms_the_email_and_lifts_a_lockout()
    {
        var (client, email) = await RegisterUnconfirmedAsync("reset-unconfirmed");
        for (var i = 0; i < 5; i++)
            await LoginAsync(client, email, "Wrong-Password-123");

        await client.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        var (userId, token) = api.Emails.LatestLink(email, "reset-password");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync("/api/auth/reset-password",
            new { userId, token, newPassword = NewPassword })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, email, NewPassword)).StatusCode);
    }

    private async Task<(HttpClient Client, string Email)> RegisterUnconfirmedAsync(string name)
    {
        var client = api.CreateClient();
        var unique = $"{name}-{Guid.NewGuid():N}";
        var email = $"{unique}@example.com";
        var response = await client.PostAsJsonAsync("/api/auth/register",
            new { userName = unique[..Math.Min(unique.Length, 30)], email, password = ApiFixture.Password });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(email, body.GetProperty("email").GetString());
        Assert.False(body.TryGetProperty("accessToken", out _));
        Assert.Single(api.Emails.SentTo(email));
        return (client, email);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new { email, password });

    // Uses the refresh cookie the client got at login or confirmation.
    private static Task<HttpResponseMessage> RefreshAsync(HttpClient client) =>
        client.PostAsync("/api/auth/refresh", content: null);

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        return problem.TryGetProperty("code", out var code) ? code.GetString() : null;
    }
}
