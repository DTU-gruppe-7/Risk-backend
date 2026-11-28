using Risk.Application.Auth;
using Risk.Application.Exceptions;
using Risk.Application.Interfaces;

namespace Risk.Tests.Application;

public class AuthServiceTests
{
    private const string Email = "alice@example.com";
    private const string Password = "correct-horse-battery";
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(7);

    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 10, 28, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeIdentityService _identity = new();
    private readonly FakeRefreshTokenRepository _refreshTokens = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly FakeEmailSender _emails = new();
    private readonly AuthService _auth;

    public AuthServiceTests()
    {
        var users = new FakeUserRepository();
        var emailSettings = new AuthEmailSettings("https://risk.test", TimeSpan.FromSeconds(60));
        var accountEmails = new AccountEmailService(_identity, users, _emails,
            new EmailThrottle(emailSettings, _clock), emailSettings);
        _auth = new AuthService(users, _identity, new FakeJwtTokenService(), _refreshTokens,
            _unitOfWork, accountEmails, new AuthTokenSettings(RefreshLifetime), _clock);
    }

    private async Task<AuthResult> RegisterAndLoginAsync()
    {
        await _auth.RegisterAsync(new RegisterRequest("Alice", Email, Password));
        await _auth.ConfirmEmailAsync(LinkFrom(_emails.Sent.Last(), "verify-email"));
        return await _auth.LoginAsync(new LoginRequest(Email, Password));
    }

    /// <summary>Reads userId and token from the link in the email, like the frontend does from the URL.</summary>
    private static ConfirmEmailRequest LinkFrom(EmailMessage email, string page)
    {
        var match = System.Text.RegularExpressions.Regex.Match(email.TextBody,
            $@"https://risk\.test/{page}#userId=(?<id>[^&\s]+)&token=(?<token>\S+)");
        Assert.True(match.Success, $"No {page} link in: {email.TextBody}");
        return new ConfirmEmailRequest(Uri.UnescapeDataString(match.Groups["id"].Value),
            Uri.UnescapeDataString(match.Groups["token"].Value));
    }

    [Fact]
    public async Task Register_sends_a_confirmation_link_and_does_not_log_in()
    {
        var response = await _auth.RegisterAsync(new RegisterRequest("Alice", Email, Password));

        Assert.Equal(Email, response.Email);
        Assert.Empty(_refreshTokens.Tokens);
        var email = Assert.Single(_emails.Sent);
        Assert.Equal(Email, email.To);
        Assert.Contains("Alice", email.TextBody);
        LinkFrom(email, "verify-email");
    }

    [Fact]
    public async Task The_links_carry_the_token_in_the_fragment_so_it_is_never_sent_to_a_server()
    {
        await _auth.RegisterAsync(new RegisterRequest("Alice", Email, Password));
        _clock.Advance(TimeSpan.FromMinutes(5));
        await _auth.ForgotPasswordAsync(new EmailRequest(Email));

        Assert.Equal(2, _emails.Sent.Count);
        foreach (var email in _emails.Sent)
        {
            Assert.Matches(@"https://risk\.test/(verify-email|reset-password)#userId=", email.TextBody);
            Assert.DoesNotContain("token=", email.TextBody.Split('#')[0]);
            Assert.DoesNotContain("?userId=", email.HtmlBody);
        }
    }

    [Fact]
    public async Task Login_before_the_email_is_confirmed_is_refused()
    {
        await _auth.RegisterAsync(new RegisterRequest("Alice", Email, Password));

        await Assert.ThrowsAsync<EmailNotConfirmedException>(() => _auth.LoginAsync(new LoginRequest(Email, Password)));
        // A wrong password still gets the usual answer, so it does not reveal that the account exists unconfirmed.
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _auth.LoginAsync(new LoginRequest(Email, "wrong-password-123")));
    }

    [Fact]
    public async Task Confirming_logs_in_and_the_link_works_only_once()
    {
        await _auth.RegisterAsync(new RegisterRequest("Alice", Email, Password));
        var link = LinkFrom(_emails.Sent.Last(), "verify-email");

        var result = await _auth.ConfirmEmailAsync(link);

        Assert.Equal(Email, result.Response.User.Email);
        Assert.NotNull(await _auth.RefreshAsync(result.RefreshToken));
        await Assert.ThrowsAsync<InvalidTokenException>(() => _auth.ConfirmEmailAsync(link));
    }

    [Fact]
    public async Task Resend_is_throttled_per_address()
    {
        await _auth.RegisterAsync(new RegisterRequest("Alice", Email, Password));

        await _auth.ResendConfirmationAsync(new EmailRequest(Email));
        Assert.Single(_emails.Sent);

        _clock.Advance(TimeSpan.FromSeconds(61));
        await _auth.ResendConfirmationAsync(new EmailRequest(Email.ToUpperInvariant()));
        Assert.Equal(2, _emails.Sent.Count);
    }

    [Fact]
    public async Task Unknown_or_confirmed_addresses_get_no_confirmation_email()
    {
        await RegisterAndLoginAsync();
        _emails.Sent.Clear();
        _clock.Advance(TimeSpan.FromMinutes(5));

        await _auth.ResendConfirmationAsync(new EmailRequest(Email));
        await _auth.ResendConfirmationAsync(new EmailRequest("nobody@example.com"));
        await _auth.ForgotPasswordAsync(new EmailRequest("nobody@example.com"));

        Assert.Empty(_emails.Sent);
    }

    [Fact]
    public async Task Reset_password_changes_it_and_ends_every_login()
    {
        var phone = await RegisterAndLoginAsync();
        var laptop = await _auth.LoginAsync(new LoginRequest(Email, Password));

        await _auth.ForgotPasswordAsync(new EmailRequest(Email));
        var link = LinkFrom(_emails.Sent.Last(), "reset-password");
        await _auth.ResetPasswordAsync(new ResetPasswordRequest(link.UserId, link.Token, "a-brand-new-long-password"));

        Assert.Null(await _auth.RefreshAsync(phone.RefreshToken));
        Assert.Null(await _auth.RefreshAsync(laptop.RefreshToken));
        await Assert.ThrowsAsync<AuthenticationFailedException>(() => _auth.LoginAsync(new LoginRequest(Email, Password)));
        Assert.NotNull(await _auth.LoginAsync(new LoginRequest(Email, "a-brand-new-long-password")));
        await Assert.ThrowsAsync<InvalidTokenException>(() =>
            _auth.ResetPasswordAsync(new ResetPasswordRequest(link.UserId, link.Token, "yet-another-long-password")));
    }

    [Fact]
    public async Task Reset_password_also_confirms_the_email()
    {
        await _auth.RegisterAsync(new RegisterRequest("Alice", Email, Password));
        _clock.Advance(TimeSpan.FromMinutes(5));

        await _auth.ForgotPasswordAsync(new EmailRequest(Email));
        var link = LinkFrom(_emails.Sent.Last(), "reset-password");
        await _auth.ResetPasswordAsync(new ResetPasswordRequest(link.UserId, link.Token, "a-brand-new-long-password"));

        Assert.NotNull(await _auth.LoginAsync(new LoginRequest(Email, "a-brand-new-long-password")));
    }

    [Fact]
    public async Task Login_issues_a_refresh_token_and_stores_only_its_hash()
    {
        var login = await RegisterAndLoginAsync();

        Assert.False(string.IsNullOrWhiteSpace(login.RefreshToken));
        Assert.Equal(_clock.Now + RefreshLifetime, login.RefreshTokenExpiresAt);

        var stored = _refreshTokens.Tokens.Last();
        Assert.Equal(RefreshTokenSecrets.Hash(login.RefreshToken), stored.TokenHash);
        Assert.DoesNotContain(_refreshTokens.Tokens, t => t.TokenHash == login.RefreshToken);
    }

    [Fact]
    public async Task Wrong_password_is_rejected()
    {
        await RegisterAndLoginAsync();
        await Assert.ThrowsAsync<AuthenticationFailedException>(
            () => _auth.LoginAsync(new LoginRequest(Email, "wrong-password-123")));
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_returns_a_new_access_token()
    {
        var login = await RegisterAndLoginAsync();

        var refreshed = await _auth.RefreshAsync(login.RefreshToken);

        Assert.NotNull(refreshed);
        Assert.NotEqual(login.RefreshToken, refreshed.RefreshToken);
        Assert.NotEqual(login.Response.AccessToken, refreshed.Response.AccessToken);
        Assert.Equal(login.Response.User, refreshed.Response.User);

        var oldToken = _refreshTokens.Tokens.Single(t => t.TokenHash == RefreshTokenSecrets.Hash(login.RefreshToken));
        var newToken = _refreshTokens.Tokens.Single(t => t.TokenHash == RefreshTokenSecrets.Hash(refreshed.RefreshToken));
        Assert.True(oldToken.IsRevoked);
        Assert.False(newToken.IsRevoked);
        Assert.Equal(oldToken.FamilyId, newToken.FamilyId);
    }

    [Fact]
    public async Task Refresh_extends_the_session_from_the_time_of_the_refresh()
    {
        var login = await RegisterAndLoginAsync();
        _clock.Advance(TimeSpan.FromDays(6));

        var refreshed = await _auth.RefreshAsync(login.RefreshToken);

        Assert.NotNull(refreshed);
        Assert.Equal(_clock.Now + RefreshLifetime, refreshed.RefreshTokenExpiresAt);
    }

    [Fact]
    public async Task Reusing_an_old_refresh_token_ends_the_whole_login()
    {
        var login = await RegisterAndLoginAsync();
        var refreshed = await _auth.RefreshAsync(login.RefreshToken);
        Assert.NotNull(refreshed);

        // An attacker (or a stale copy) replays the first token.
        Assert.Null(await _auth.RefreshAsync(login.RefreshToken));

        // The newest token from the same login no longer works either.
        Assert.Null(await _auth.RefreshAsync(refreshed.RefreshToken));
    }

    [Fact]
    public async Task Reuse_in_one_login_does_not_affect_another_login()
    {
        var phone = await RegisterAndLoginAsync();
        var laptop = await _auth.LoginAsync(new LoginRequest(Email, Password));

        await _auth.RefreshAsync(phone.RefreshToken);
        await _auth.RefreshAsync(phone.RefreshToken); // reuse → phone login revoked

        Assert.NotNull(await _auth.RefreshAsync(laptop.RefreshToken));
    }

    [Fact]
    public async Task Expired_refresh_token_is_rejected()
    {
        var login = await RegisterAndLoginAsync();
        _clock.Advance(RefreshLifetime + TimeSpan.FromSeconds(1));

        Assert.Null(await _auth.RefreshAsync(login.RefreshToken));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-token-we-issued")]
    public async Task Missing_or_unknown_refresh_token_is_rejected(string? token)
    {
        await RegisterAndLoginAsync();
        Assert.Null(await _auth.RefreshAsync(token));
    }

    [Fact]
    public async Task Locked_out_account_cannot_refresh()
    {
        var login = await RegisterAndLoginAsync();
        _identity.LockedOut.Add(login.Response.User.Id);

        Assert.Null(await _auth.RefreshAsync(login.RefreshToken));
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var login = await RegisterAndLoginAsync();
        var refreshed = await _auth.RefreshAsync(login.RefreshToken);

        await _auth.LogoutAsync(refreshed!.RefreshToken);

        Assert.Null(await _auth.RefreshAsync(refreshed.RefreshToken));
        var family = _refreshTokens.Tokens.Single(t => t.TokenHash == RefreshTokenSecrets.Hash(login.RefreshToken)).FamilyId;
        Assert.All(_refreshTokens.Tokens.Where(t => t.FamilyId == family), t => Assert.True(t.IsRevoked));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-token-we-issued")]
    public async Task Logout_without_a_valid_token_does_nothing(string? token)
    {
        var login = await RegisterAndLoginAsync();

        await _auth.LogoutAsync(token);

        Assert.NotNull(await _auth.RefreshAsync(login.RefreshToken));
    }

    [Fact]
    public async Task Login_cleans_up_expired_tokens()
    {
        await RegisterAndLoginAsync();
        _clock.Advance(RefreshLifetime + TimeSpan.FromDays(1));

        await _auth.LoginAsync(new LoginRequest(Email, Password));

        Assert.Single(_refreshTokens.Tokens);
    }

    [Fact]
    public void Generated_tokens_are_random_and_url_safe()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => RefreshTokenSecrets.Generate()).ToList();

        Assert.Equal(100, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.Matches("^[A-Za-z0-9_-]{43}$", t));
    }
}
