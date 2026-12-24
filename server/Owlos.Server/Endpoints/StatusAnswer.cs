using System.Text.Json.Serialization;

namespace Owlos.Server.Endpoints;

/// <summary>A plain answer: a stable status word, and words for people when there are any ({status, message?} in JSON).</summary>
public sealed record StatusAnswer(string Status, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Message = null);
