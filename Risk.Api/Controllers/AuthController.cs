using Microsoft.AspNetCore.Mvc;
using Risk.Application.Auth;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authorization;

namespace Risk.Api.Controllers;

/// <summary>
/// Registration, email confirmation, login, refresh, logout and password reset.
/// The access token is returned in the body and kept in memory by the frontend.
/// The refresh token is only ever sent as an HttpOnly cookie, so JavaScript (and XSS) cannot read it.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("api/[controller]")]
public sealed class AuthController(AuthService auth, IWebHostEnvironment environment) : ControllerBase
{
    private const string RefreshCookieName = "risk_refresh";
    internal const string RateLimitPolicy = "auth";

    // The browser only sends the cookie to the auth endpoints, not to every API call.
    private const string RefreshCookiePath = "/api/auth";

    /// <summary>
    /// Creates a new account and emails a confirmation link. The user is not logged in:
    /// login is refused until the email is confirmed.
    /// </summary>
    /// <response code="202">The account was created and the confirmation email is on its way.</response>
    /// <response code="400">Validation failed or email already taken.</response>
    [HttpPost("register")]
    [EnableRateLimiting(RateLimitPolicy)]
    [ProducesResponseType<RegisterResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RegisterResponse>> Register([FromBody] RegisterRequest request, CancellationToken ct)
        => Accepted(await auth.RegisterAsync(request, ct));

    /// <summary>Validates credentials, returns an access token and sets the refresh cookie.</summary>
    /// <response code="200">Login succeeded.</response>
    /// <response code="401">Email or password incorrect.</response>
    /// <response code="403">The password is correct, but the email is not confirmed (<c>code: "EmailNotConfirmed"</c>).</response>
    [HttpPost("login")]
    [EnableRateLimiting(RateLimitPolicy)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AuthResponse>> Login([FromBody] LoginRequest request, CancellationToken ct)
        => Issue(await auth.LoginAsync(request, ct));

    /// <summary>
    /// Confirms the email with the values from the link, then logs the user in like a login does.
    /// The link works once.
    /// </summary>
    /// <response code="200">Confirmed and logged in.</response>
    /// <response code="400">The link is invalid, expired or already used (<c>code: "InvalidToken"</c>).</response>
    [HttpPost("confirm-email")]
    [EnableRateLimiting(RateLimitPolicy)]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AuthResponse>> ConfirmEmail([FromBody] ConfirmEmailRequest request, CancellationToken ct)
        => Issue(await auth.ConfirmEmailAsync(request, ct));

    /// <summary>
    /// Sends a new confirmation link. Always answers 202, so the response does not reveal
    /// whether the address has an account.
    /// </summary>
    /// <response code="202">If the address has an unconfirmed account, a new link is on its way.</response>
    [HttpPost("resend-confirmation")]
    [EnableRateLimiting(RateLimitPolicy)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ResendConfirmation([FromBody] EmailRequest request, CancellationToken ct)
    {
        await auth.ResendConfirmationAsync(request, ct);
        return Accepted();
    }

    /// <summary>
    /// Sends a link for choosing a new password. Always answers 202, so the response does not
    /// reveal whether the address has an account.
    /// </summary>
    /// <response code="202">If the address has an account, a reset link is on its way.</response>
    [HttpPost("forgot-password")]
    [EnableRateLimiting(RateLimitPolicy)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> ForgotPassword([FromBody] EmailRequest request, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request, ct);
        return Accepted();
    }

    /// <summary>
    /// Sets a new password with the values from the reset link. Every login is ended,
    /// including this browser's, so the user logs in again with the new password.
    /// </summary>
    /// <response code="204">The password is changed.</response>
    /// <response code="400">The password violates the policy, or the link is invalid, expired or already used (<c>code: "InvalidToken"</c>).</response>
    [HttpPost("reset-password")]
    [EnableRateLimiting(RateLimitPolicy)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(request, ct);
        DeleteRefreshCookie();
        return NoContent();
    }

    /// <summary>
    /// Exchanges the refresh cookie for a new access token. The refresh token is rotated:
    /// the old one stops working and a new cookie is set.
    /// </summary>
    /// <response code="200">A new access token.</response>
    /// <response code="401">No valid refresh cookie. The user must log in again.</response>
    [HttpPost("refresh")]
    [ProducesResponseType<AuthResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Refresh(CancellationToken ct)
    {
        var result = await auth.RefreshAsync(Request.Cookies[RefreshCookieName], ct);
        if (result is null)
        {
            DeleteRefreshCookie();
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Unauthorized.",
                detail: "The session has expired. Log in again.");
        }

        return Issue(result);
    }

    /// <summary>Ends the login: revokes the refresh token and deletes the cookie. Always succeeds.</summary>
    /// <response code="204">Logged out.</response>
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await auth.LogoutAsync(Request.Cookies[RefreshCookieName], ct);
        DeleteRefreshCookie();
        return NoContent();
    }

    private ActionResult<AuthResponse> Issue(AuthResult result)
    {
        Response.Cookies.Append(RefreshCookieName, result.RefreshToken, CookieOptions(result.RefreshTokenExpiresAt));
        // Token responses must never be cached by the browser or a proxy.
        Response.Headers.CacheControl = "no-store";
        return Ok(result.Response);
    }

    private void DeleteRefreshCookie() =>
        Response.Cookies.Delete(RefreshCookieName, CookieOptions(expires: null));

    private CookieOptions CookieOptions(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        // Always Secure outside Development. Locally (plain http://localhost) the browser would drop it.
        Secure = Request.IsHttps || !environment.IsDevelopment(),
        // Frontend and API share one origin (Vite proxy locally, Caddy in production),
        // so the cookie is never needed on cross-site requests. This also blocks CSRF.
        SameSite = SameSiteMode.Strict,
        Path = RefreshCookiePath,
        Expires = expires,
        IsEssential = true,
    };
}
