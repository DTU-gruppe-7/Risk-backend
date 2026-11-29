namespace Risk.Domain.Entities;

/// <summary>
/// A refresh token as the server knows it. The token string itself is never stored,
/// only its SHA-256 hash, so a database leak gives no access to anyone's account.
/// </summary>
/// <remarks>
/// Every token from the same login shares <see cref="FamilyId"/>. On every refresh the old token
/// is revoked and a new one is issued in the same family (rotation). If an already used
/// token is sent again, it was probably stolen, and the whole family is revoked.
/// </remarks>
public sealed class RefreshToken
{
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    public Guid UserId { get; private set; }
    public Guid FamilyId { get; private set; }
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset? RevokedAt { get; private set; }

    // EF Core requires a parameterless constructor
    private RefreshToken() { }

    public RefreshToken(Guid userId, Guid familyId, string tokenHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        UserId = userId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public bool IsRevoked => RevokedAt is not null;

    public bool IsExpired(DateTimeOffset now) => ExpiresAt <= now;

    public void Revoke(DateTimeOffset now) => RevokedAt ??= now;
}
