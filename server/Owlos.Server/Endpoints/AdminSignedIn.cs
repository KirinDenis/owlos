using Owlos.Application;

namespace Owlos.Server.Endpoints;

/// <summary>POST /admin/api/login's answer: the session token (also the owl_admin cookie), when it ends at most, its idle limit, who.</summary>
public sealed record AdminSignedIn(string Token, DateTimeOffset Expires, int IdleMinutes, MeView Me);
