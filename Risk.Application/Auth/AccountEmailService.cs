using Risk.Application.Interfaces;
using Risk.Application.Interfaces.Repository;

namespace Risk.Application.Auth;

/// <summary>
/// Sends the email confirmation and password reset mails. Every method behaves the same whether
/// or not the address belongs to an account, so the endpoints cannot be used to find out who has one.
/// </summary>
public sealed class AccountEmailService(
    IIdentityService identity,
    IUserRepository users,
    IEmailSender email,
    EmailThrottle throttle,
    AuthEmailSettings settings)
{
    /// <summary>Sends a confirmation link if the account exists and is not confirmed yet.</summary>
    public async Task SendConfirmationAsync(string address, CancellationToken ct = default)
    {
        if (!throttle.TryAcquire("confirm", address))
            return;
        var token = await identity.CreateEmailConfirmationTokenAsync(address, ct);
        if (token is null)
            return;

        var (subject, html, text) = AuthEmails.Confirmation(await UserNameAsync(token, ct), Link("verify-email", token));
        email.Send(new EmailMessage(token.Email, subject, html, text));
    }

    /// <summary>Sends a password reset link if the account exists.</summary>
    public async Task SendPasswordResetAsync(string address, CancellationToken ct = default)
    {
        if (!throttle.TryAcquire("reset", address))
            return;
        var token = await identity.CreatePasswordResetTokenAsync(address, ct);
        if (token is null)
            return;

        var (subject, html, text) = AuthEmails.PasswordReset(await UserNameAsync(token, ct), Link("reset-password", token));
        email.Send(new EmailMessage(token.Email, subject, html, text));
    }

    private async Task<string> UserNameAsync(AccountToken token, CancellationToken ct) =>
        (await users.GetByIdAsync(token.DomainUserId, ct))?.Username ?? "";

    // userId and token go in the fragment (#), not the query string (?). The browser never sends the
    // fragment to a server, so the token does not end up in nginx's access log or a Referer header.
    // The frontend reads it from location.hash and posts it to the API.
    private string Link(string page, AccountToken token) =>
        $"{settings.PublicUrl.TrimEnd('/')}/{page}" +
        $"#userId={Uri.EscapeDataString(token.AccountId)}&token={Uri.EscapeDataString(token.Token)}";
}
