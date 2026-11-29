namespace Risk.Application.Exceptions;

/// <summary>
/// Base type for errors raised by the use cases. The API maps each subtype to an HTTP status.
/// Like the domain's exceptions, <see cref="Code"/> is stable for clients and the message is English, for logs.
/// </summary>
public abstract class ApplicationExceptionBase(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class NotFoundException(string resource, Guid id)
    : ApplicationExceptionBase("NotFound", $"{resource} '{id}' was not found.");

public sealed class ForbiddenException(string code, string message) : ApplicationExceptionBase(code, message);

public sealed class AuthenticationFailedException()
    : ApplicationExceptionBase("AuthenticationFailed", "Email or password is incorrect.");

public sealed class ConcurrencyConflictException(Exception inner)
    : ApplicationExceptionBase("ConcurrencyConflict", "The data was changed by someone else. Reload and try again.")
{
    public Exception Inner { get; } = inner;
}

/// <summary>Input failed validation. <see cref="Errors"/> is keyed by field or error code.</summary>
public sealed class ValidationFailedException(IReadOnlyDictionary<string, string[]> errors)
    : ApplicationExceptionBase("ValidationFailed", "One or more validation errors occurred.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;

    public ValidationFailedException(string field, string message)
        : this(new Dictionary<string, string[]> { [field] = [message] }) { }
}

/// <summary>The password was correct, but the email has not been confirmed yet.</summary>
public sealed class EmailNotConfirmedException()
    : ApplicationExceptionBase(CodeName, "Confirm your email before you log in.")
{
    public const string CodeName = "EmailNotConfirmed";
}

/// <summary>A link from an email (confirmation or password reset) is invalid, expired or already used.</summary>
public sealed class InvalidTokenException()
    : ApplicationExceptionBase(CodeName, "The link is invalid or has expired.")
{
    public const string CodeName = "InvalidToken";
}
