using System.Net;
using Microsoft.Extensions.Options;

namespace Owlos.Application;

public sealed class BoardsOptionsCheck : IValidateOptions<BoardsOptions>
{
    public ValidateOptionsResult Validate(string? name, BoardsOptions o)
    {
        List<string> problems = new List<string>();
        if (!IPAddress.TryParse(o.Bind, out _))
        {
            problems.Add("Boards:Bind: an IP address to listen on - 0.0.0.0, ::, 127.0.0.1.");
        }

        if (o.PublicHost.Length > 0 && (o.PublicHost.Length > 253 || o.PublicHost.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '/')))
        {
            problems.Add("Boards:PublicHost: a host name or an address, without a scheme or a path.");
        }

        return problems.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(problems);
    }
}
