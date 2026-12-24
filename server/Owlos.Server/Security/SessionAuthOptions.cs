using Microsoft.AspNetCore.Authentication;
using Owlos.Domain;

namespace Owlos.Server.Security;

public sealed class SessionAuthOptions : AuthenticationSchemeOptions
{
    public SessionKind Kind { get; set; } = SessionKind.User;
}
