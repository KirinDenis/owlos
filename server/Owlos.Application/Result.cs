using Owlos.Domain;

namespace Owlos.Application;

/// <summary>An expected refusal: a stable code (Errors) and words for a person. RetryAfter when waiting helps.</summary>
public sealed record Error(string Code, string Message, TimeSpan? RetryAfter = null);

/// <summary>
/// What a use case answers: a value, or an Error. Expected outcomes - a wrong
/// password, an old link - are results, never exceptions (README.md 1).
/// </summary>
public readonly record struct Result<T>
{
    public T? Value { get; }
    public Error? Error { get; }
    public bool Ok => Error is null;

    private Result(T? value, Error? error)
    {
        Value = value;
        Error = error;
    }

    public static Result<T> Success(T value) => new(value, null);
    public static Result<T> Fail(Error error) => new(default, error);
    public static Result<T> Fail(string code, string message, TimeSpan? retryAfter = null) => new(default, new Error(code, message, retryAfter));

    public static implicit operator Result<T>(Error error) => Fail(error);
}

/// <summary>A result with nothing to carry but "done".</summary>
public readonly record struct Done
{
    public static readonly Done Value = default;
    public static Result<Done> Ok => Result<Done>.Success(Value);
}

/// <summary>The refusals the use cases share, worded once.</summary>
public static class Fails
{
    public static Error BadRequest(string message) => new(Errors.BadRequest, message);
    public static readonly Error BadEmail = new(Errors.BadEmail, "That does not look like an e-mail address.");
    public static readonly Error BadPassword = new(Errors.BadPassword, "That e-mail and password do not match an account.");
    public static readonly Error WrongPassword = new(Errors.BadPassword, "That is not your password.");
    public static readonly Error BadToken = new(Errors.BadToken, "That link is wrong, used already, or too old. Ask for a new one.");
    public static readonly Error NotSignedIn = new(Errors.NotSignedIn, "Not signed in.");
    public static readonly Error NotFound = new(Errors.NotFound, "There is no such thing here.");
    public static readonly Error Blocked = new(Errors.Blocked, "This account is blocked.");
    public static readonly Error TotpRequired = new(Errors.TotpRequired, "Enter the code from your authenticator app.");
    public static readonly Error BadTotp = new(Errors.BadTotp, "That code is wrong or already used. Wait for the next one.");
    public static Error Weak(string message) => new(Errors.WeakPassword, message);

    public static Error Locked(TimeSpan wait) =>
        new(Errors.Locked, $"Too many wrong passwords. Wait {Math.Max(1, (int)Math.Ceiling(wait.TotalMinutes))} minutes, then try again.", wait);
}
