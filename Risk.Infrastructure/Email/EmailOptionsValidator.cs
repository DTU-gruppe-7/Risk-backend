using Microsoft.Extensions.Options;

namespace Risk.Infrastructure.Email;

/// <summary>Checks the Email section, so the error at startup says exactly which value is missing.</summary>
public sealed class EmailOptionsValidator : IValidateOptions<EmailOptions>
{
    public ValidateOptionsResult Validate(string? name, EmailOptions options) =>
        options.Problem() is { } problem
            ? ValidateOptionsResult.Fail($"Invalid Email configuration: {problem}")
            : ValidateOptionsResult.Success;
}
