using System.Buffers.Text;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Risk.Application.Exceptions;
using Risk.Application.Interfaces;

namespace Risk.Infrastructure.Identity;

/// <summary>Adapts ASP.NET Identity to <see cref="IIdentityService"/>.</summary>
public sealed class IdentityService(
    UserManager<ApplicationUser> userManager,
    ILogger<IdentityService> logger,
    AuthMetrics metrics) : IIdentityService
{
    public async Task CreateAccountAsync(Guid domainUserId, string email, string password,
        CancellationToken cancellationToken = default)
    {
        var account = new ApplicationUser
        {
            UserName = email,
            Email = email,
            DomainUserId = domainUserId,
        };

        var result = await userManager.CreateAsync(account, password);
        if (!result.Succeeded)
            throw ValidationFailed(result);
    }

    public async Task<AuthenticatedAccount?> AuthenticateAsync(string email, string password,
        CancellationToken cancellationToken = default)
    {
        var account = await userManager.FindByEmailAsync(email);
        if (account is null)
        {
            logger.LogWarning("Login failed: unknown email.");
            metrics.LoginAttempt("unknown_email");
            return null;
        }

        // The same answer as for a wrong password, so the answer does not reveal that the account is locked.
        if (await userManager.IsLockedOutAsync(account))
        {
            logger.LogWarning("Login rejected: account {UserId} is locked.", account.DomainUserId);
            metrics.LoginAttempt("locked_out");
            return null;
        }

        if (!await userManager.CheckPasswordAsync(account, password))
        {
            await userManager.AccessFailedAsync(account);
            logger.LogWarning("Login failed: wrong password for account {UserId}.", account.DomainUserId);
            metrics.LoginAttempt("wrong_password");
            return null;
        }

        await userManager.ResetAccessFailedCountAsync(account);

        // Only after the password check, so a wrong password never reveals whether the account is confirmed.
        if (!account.EmailConfirmed)
        {
            logger.LogInformation("Login refused: account {UserId} has not confirmed its email.", account.DomainUserId);
            metrics.LoginAttempt("email_not_confirmed");
            return new AuthenticatedAccount(account.DomainUserId, [], EmailConfirmed: false);
        }

        metrics.LoginAttempt("success");
        var roles = await userManager.GetRolesAsync(account);
        return new AuthenticatedAccount(account.DomainUserId, roles.ToList());
    }

    public async Task<IReadOnlyList<string>?> GetRolesAsync(Guid domainUserId,
        CancellationToken cancellationToken = default)
    {
        var account = await userManager.Users.FirstOrDefaultAsync(a => a.DomainUserId == domainUserId, cancellationToken);
        if (account is null || await userManager.IsLockedOutAsync(account))
            return null;

        return (await userManager.GetRolesAsync(account)).ToList();
    }

    public async Task<AccountToken?> CreateEmailConfirmationTokenAsync(string email,
        CancellationToken cancellationToken = default)
    {
        var account = await userManager.FindByEmailAsync(email);
        if (account is null || account.EmailConfirmed)
            return null;

        return ToAccountToken(account, await userManager.GenerateEmailConfirmationTokenAsync(account));
    }

    public async Task<Guid?> ConfirmEmailAsync(string accountId, string token,
        CancellationToken cancellationToken = default)
    {
        var account = await FindByIdAsync(accountId);
        if (account is null || Decode(token) is not { } decoded)
            return null;

        var result = await userManager.ConfirmEmailAsync(account, decoded);
        if (!result.Succeeded)
        {
            logger.LogInformation("Email confirmation failed for account {UserId}: invalid or expired token.",
                account.DomainUserId);
            return null;
        }

        // Identity's confirmation token works until the security stamp changes. Without this the link would
        // log anyone with access to the mail in again and again for 24 hours.
        await userManager.UpdateSecurityStampAsync(account);
        logger.LogInformation("Account {UserId} confirmed its email.", account.DomainUserId);
        return account.DomainUserId;
    }

    public async Task<AccountToken?> CreatePasswordResetTokenAsync(string email,
        CancellationToken cancellationToken = default)
    {
        var account = await userManager.FindByEmailAsync(email);
        if (account is null)
            return null;

        logger.LogInformation("Password reset requested for account {UserId}.", account.DomainUserId);
        return ToAccountToken(account, await userManager.GeneratePasswordResetTokenAsync(account));
    }

    public async Task<Guid?> ResetPasswordAsync(string accountId, string token, string newPassword,
        CancellationToken cancellationToken = default)
    {
        var account = await FindByIdAsync(accountId);
        if (account is null || Decode(token) is not { } decoded)
            return null;

        // Changes the security stamp, so the link (and every other reset link) stops working.
        var result = await userManager.ResetPasswordAsync(account, decoded, newPassword);
        if (!result.Succeeded)
        {
            if (result.Errors.Any(e => e.Code == nameof(IdentityErrorDescriber.InvalidToken)))
            {
                logger.LogInformation("Password reset failed for account {UserId}: invalid or expired token.",
                    account.DomainUserId);
                return null;
            }
            throw ValidationFailed(result);
        }

        // The link proved that the user can read the mail, and that is all a confirmation proves.
        if (!account.EmailConfirmed)
        {
            account.EmailConfirmed = true;
            await userManager.UpdateAsync(account);
        }
        await userManager.SetLockoutEndDateAsync(account, null);
        await userManager.ResetAccessFailedCountAsync(account);

        logger.LogInformation("Account {UserId} reset its password.", account.DomainUserId);
        return account.DomainUserId;
    }

    private async Task<ApplicationUser?> FindByIdAsync(string accountId) =>
        Guid.TryParse(accountId, out _) ? await userManager.FindByIdAsync(accountId) : null;

    private static AccountToken ToAccountToken(ApplicationUser account, string token) =>
        new(account.Id.ToString(), account.DomainUserId, account.Email!,
            Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token)));

    // Identity's tokens contain '+', '/' and '=', which do not survive a URL. The links carry them as Base64Url.
    private static string? Decode(string token)
    {
        try
        {
            return Encoding.UTF8.GetString(Base64Url.DecodeFromChars(token));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static ValidationFailedException ValidationFailed(IdentityResult result) =>
        new(result.Errors
            .GroupBy(e => e.Code)
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
}
