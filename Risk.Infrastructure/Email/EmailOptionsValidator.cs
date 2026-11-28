using Microsoft.Extensions.Options;

namespace Risk.Infrastructure.Email;

/// <summary>Tjekker Email-sektionen, så fejlen ved opstart siger præcis, hvilken værdi der mangler.</summary>
public sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options) =>
        options.Problem() is { } problem
            ? ValidateOptionsResult.Fail($"Ugyldig Email-konfiguration: {problem}")
            : ValidateOptionsResult.Success;
}
