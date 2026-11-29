namespace Risk.Domain.Exceptions;

/// <summary>
/// Base type for everything the domain rejects. Never thrown directly.
/// <para>
/// <see cref="Code"/> names the rule that was broken, e.g. "NotYourTurn". It is stable, so clients show
/// their own text for it (the frontend shows Danish); <see cref="Exception.Message"/> is English, for logs.
/// </para>
/// </summary>
public abstract class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>An input value is invalid on its own (empty id, negative troop count, ...).</summary>
public sealed class DomainValidationException(string code, string message) : DomainException(code, message);

/// <summary>The input is valid, but a game rule forbids the action in the current state.</summary>
public sealed class BusinessRuleException(string code, string message) : DomainException(code, message);
