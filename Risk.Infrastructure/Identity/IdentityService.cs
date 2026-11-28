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

        // Samme svar som ved forkert password, så svaret ikke afslører, at kontoen er låst.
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

        // Først efter passwordtjekket, så et forkert password aldrig afslører, om kontoen er bekræftet.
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

        // Identitys bekræftelsestoken virker, indtil security stamp ændres. Uden dette ville linket
        // logge enhver med adgang til mailen ind igen og igen i 24 timer.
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

        // Ændrer security stamp, så linket (og alle andre nulstillingslinks) holder op med at virke.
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

        // Linket beviste, at brugeren kan læse mailen, og det er alt, en bekræftelse beviser.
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

    // Identitys tokens indeholder '+', '/' og '=', som ikke overlever en URL. Linkene bærer dem som Base64Url.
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
