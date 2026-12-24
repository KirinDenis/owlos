namespace Owlos.Server.Endpoints;

/// <summary>Every refusal of the API: a stable code and words for people ({error, message} in JSON, README.md 5).</summary>
public sealed record ErrorAnswer(string Error, string Message);
