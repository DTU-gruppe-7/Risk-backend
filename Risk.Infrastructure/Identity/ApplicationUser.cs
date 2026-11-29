using Microsoft.AspNetCore.Identity;

namespace Risk.Infrastructure.Identity;

/// <summary>
/// The login side of a user. Lives only in Infrastructure, so Domain
/// never needs to know about ASP.NET Identity.
/// Points to the matching domain User via <see cref="DomainUserId"/>.
/// </summary>
public sealed class ApplicationUser : IdentityUser<Guid>
{
    public Guid DomainUserId { get; set; }
}
