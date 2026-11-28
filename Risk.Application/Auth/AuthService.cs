using Risk.Application.Exceptions;
using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;
using Risk.Domain.Entities;

namespace Risk.Application.Auth;

/// <summary>
/// Registration, email confirmation, login, refresh, logout and password reset.
/// Every successful login issues a short-lived access token (JWT) and a long-lived refresh token.
/// Only a hash of the refresh token is stored, and it is rotated on every use.
/// </summary>
public sealed class AuthService(
    IUserRepository users,
    IIdentityService identity,
    IJwtTokenService tokens,
    IRefreshTokenRepository refreshTokens,
    IUnitOfWork unitOfWork,
    AccountEmailService accountEmails,
    AuthTokenSettings settings,
    TimeProvider clock)
{
    /// <summary>
    /// Creates the domain user and its login credentials in one transaction,
    /// so a failed password check never leaves an orphaned domain user behind.
    /// No tokens are issued: the user must confirm the email first.
    /// </summary>
    public async Task<RegisterResponse> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        if (await users.GetByEmailAsync(request.Email, ct) is not null)
            throw new ValidationFailedException("DuplicateEmail", $"Email '{request.Email}' is already taken.");

        await using var transaction = await unitOfWork.BeginTransactionAsync(ct);

        var user = new User(request.UserName, request.Email);
        users.Add(user);
        await unitOfWork.SaveChangesAsync(ct);

        await identity.CreateAccountAsync(user.Id, user.Email, request.Password, ct);
        await transaction.CommitAsync(ct);

        await accountEmails.SendConfirmationAsync(user.Email, ct);
        return new RegisterResponse(user.Email);
    }

    public async Task<AuthResult> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var account = await identity.AuthenticateAsync(request.Email, request.Password, ct)
                      ?? throw new AuthenticationFailedException();

        // Only after the password is checked, so a wrong password never reveals whether the account is confirmed.
        if (!account.EmailConfirmed)
            throw new EmailNotConfirmedException();

        var user = await users.GetByIdAsync(account.DomainUserId, ct)
                   ?? throw new AuthenticationFailedException();

        // Housekeeping: old sessions that have run out are no longer needed for anything.
        await refreshTokens.DeleteExpiredAsync(user.Id, clock.GetUtcNow(), ct);

        // A new login starts a new token family (one per device/browser).
        return await IssueAsync(user, account.Roles, familyId: Guid.CreateVersion7(), ct);
    }

    /// <summary>Confirms the email from the link and logs the user in, so the link leads straight into the app.</summary>
    /// <exception cref="InvalidTokenException">The link is invalid, expired or already used.</exception>
    public async Task<AuthResult> ConfirmEmailAsync(ConfirmEmailRequest request, CancellationToken ct = default)
    {
        var userId = await identity.ConfirmEmailAsync(request.UserId, request.Token, ct)
                     ?? throw new InvalidTokenException();

        var user = await users.GetByIdAsync(userId, ct) ?? throw new InvalidTokenException();
        var roles = await identity.GetRolesAsync(userId, ct) ?? [];
        return await IssueAsync(user, roles, familyId: Guid.CreateVersion7(), ct);
    }

    /// <summary>Sends a new confirmation link. Does nothing for unknown or already confirmed addresses.</summary>
    public Task ResendConfirmationAsync(EmailRequest request, CancellationToken ct = default) =>
        accountEmails.SendConfirmationAsync(request.Email, ct);

    /// <summary>Sends a password reset link. Does nothing for unknown addresses.</summary>
    public Task ForgotPasswordAsync(EmailRequest request, CancellationToken ct = default) =>
        accountEmails.SendPasswordResetAsync(request.Email, ct);

    /// <summary>
    /// Sets a new password from the reset link and ends every login, so whoever knew the old
    /// password is logged out everywhere. The user logs in again with the new password.
    /// </summary>
    /// <exception cref="InvalidTokenException">The link is invalid, expired or already used.</exception>
    /// <exception cref="ValidationFailedException">The new password violates the password policy.</exception>
    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default)
    {
        var userId = await identity.ResetPasswordAsync(request.UserId, request.Token, request.NewPassword, ct)
                     ?? throw new InvalidTokenException();

        await refreshTokens.RevokeAllForUserAsync(userId, clock.GetUtcNow(), ct);
    }

    /// <summary>
    /// Exchanges a valid refresh token for a new access token and a new refresh token (rotation).
    /// Returns null if the token is missing, unknown, expired or revoked: the user must log in again.
    /// </summary>
    public async Task<AuthResult?> RefreshAsync(string? refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return null;

        var stored = await refreshTokens.GetByHashAsync(RefreshTokenSecrets.Hash(refreshToken), ct);
        if (stored is null)
            return null;

        var now = clock.GetUtcNow();

        // A token that was already used is being used again: either an attacker or the real
        // user has an old copy. We cannot tell which, so the whole login is ended.
        if (stored.IsRevoked)
        {
            await refreshTokens.RevokeFamilyAsync(stored.FamilyId, now, ct);
            return null;
        }

        if (stored.IsExpired(now))
            return null;

        // Two requests with the same token at the same time: only one may win.
        // The loser is treated exactly like reuse.
        if (!await refreshTokens.TryRevokeAsync(stored.Id, now, ct))
        {
            await refreshTokens.RevokeFamilyAsync(stored.FamilyId, now, ct);
            return null;
        }

        // Roles are read again, so a changed role (or a locked/deleted account) takes effect on the next refresh.
        var roles = await identity.GetRolesAsync(stored.UserId, ct);
        var user = await users.GetByIdAsync(stored.UserId, ct);
        if (roles is null || user is null)
        {
            await refreshTokens.RevokeFamilyAsync(stored.FamilyId, now, ct);
            return null;
        }

        return await IssueAsync(user, roles, stored.FamilyId, ct);
    }

    /// <summary>Ends the login the refresh token belongs to. Unknown or missing tokens are ignored.</summary>
    public async Task LogoutAsync(string? refreshToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return;

        var stored = await refreshTokens.GetByHashAsync(RefreshTokenSecrets.Hash(refreshToken), ct);
        if (stored is not null)
            await refreshTokens.RevokeFamilyAsync(stored.FamilyId, clock.GetUtcNow(), ct);
    }

    private async Task<AuthResult> IssueAsync(User user, IEnumerable<string> roles, Guid familyId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var refreshToken = RefreshTokenSecrets.Generate();
        var expiresAt = now.Add(settings.RefreshTokenLifetime);

        refreshTokens.Add(new RefreshToken(user.Id, familyId, RefreshTokenSecrets.Hash(refreshToken), now, expiresAt));
        await unitOfWork.SaveChangesAsync(ct);

        var response = new AuthResponse(tokens.CreateToken(user, roles), AuthUserResponse.From(user));
        return new AuthResult(response, refreshToken, expiresAt);
    }
}
