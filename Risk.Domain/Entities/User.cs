using Risk.Domain.Exceptions;

namespace Risk.Domain.Entities;

/// <summary>
/// The user as the domain knows it. Holds no knowledge of login,
/// passwords or ASP.NET Identity - only what the business cares about.
/// </summary>
public sealed class User
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public string Username { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;

    // EF Core requires a parameterless constructor
    private User() { }

    public User(string username, string email)
    {
        if (string.IsNullOrWhiteSpace(email))
            throw new DomainValidationException("EmailRequired", "Email must not be empty.");

        Rename(username);
        Email = NormalizeEmail(email);
    }

    private void Rename(string username)
    {
        if (string.IsNullOrWhiteSpace(username))
            throw new DomainValidationException("NameRequired", "Name must not be empty.");

        Username = username.Trim();
    }

    /// <summary>Emails are always stored in the same form, so lookups and the unique index are case-insensitive.</summary>
    public static string NormalizeEmail(string email) => email.Trim().ToLowerInvariant();
}
