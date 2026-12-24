namespace Owlos.Server.Endpoints;

/// <summary>POST /api/auth/logout-all's answer: signed out, and how many sessions ended.</summary>
public sealed record SignedOutAnswer(string Status, int Ended);
