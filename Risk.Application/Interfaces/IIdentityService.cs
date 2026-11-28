namespace Risk.Application.Interfaces;

/// <summary>
/// Login credentials (passwords, roles, email confirmation). The implementation wraps ASP.NET Identity
/// in Infrastructure, so Application never depends on it.
/// </summary>
public interface IIdentityService
{
    /// <summary>Creates login credentials linked to an existing domain user. The email starts unconfirmed.</summary>
    /// <exception cref="Exceptions.ValidationFailedException">Password policy or uniqueness violated.</exception>
    Task CreateAccountAsync(Guid domainUserId, string email, string password, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the account if the credentials are valid, otherwise null. A correct password on an
    /// account whose email is not confirmed still returns the account, with <see cref="AuthenticatedAccount.EmailConfirmed"/> false.
    /// </summary>
    Task<AuthenticatedAccount?> AuthenticateAsync(string email, string password, CancellationToken cancellationToken = default);

    /// <summary>
    /// The current roles of the account linked to the domain user, or null if the account
    /// no longer exists or is locked out. Used on refresh, so role changes take effect.
    /// </summary>
    Task<IReadOnlyList<string>?> GetRolesAsync(Guid domainUserId, CancellationToken cancellationToken = default);

    /// <summary>A token for the confirmation link, or null if there is no such account or it is already confirmed.</summary>
    Task<AccountToken?> CreateEmailConfirmationTokenAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Confirms the email and makes the token unusable. Returns the domain user id,
    /// or null if the account is unknown or the token is invalid or expired.
    /// </summary>
    Task<Guid?> ConfirmEmailAsync(string accountId, string token, CancellationToken cancellationToken = default);

    /// <summary>A token for the password reset link, or null if there is no such account.</summary>
    Task<AccountToken?> CreatePasswordResetTokenAsync(string email, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets a new password, confirms the email (the link proved the user owns it) and lifts any lockout.
    /// Returns the domain user id, or null if the account is unknown or the token is invalid or expired.
    /// </summary>
    /// <exception cref="Exceptions.ValidationFailedException">The new password violates the password policy.</exception>
    Task<Guid?> ResetPasswordAsync(string accountId, string token, string newPassword, CancellationToken cancellationToken = default);
}

public sealed record AuthenticatedAccount(Guid DomainUserId, IReadOnlyList<string> Roles, bool EmailConfirmed = true);

/// <summary>A one-time token for a link in an email. <see cref="Token"/> is already URL-safe.</summary>
public sealed record AccountToken(string AccountId, Guid DomainUserId, string Email, string Token);
