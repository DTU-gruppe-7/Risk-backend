namespace Risk.Application.Auth;

/// <summary>Settings the auth emails need from configuration.</summary>
/// <param name="PublicUrl">The frontend's base URL, used to build the links in the emails.</param>
/// <param name="Cooldown">Minimum time between two emails of the same kind to the same address.</param>
public sealed record AuthEmailSettings(string PublicUrl, TimeSpan Cooldown);
