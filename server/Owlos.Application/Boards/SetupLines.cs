using Microsoft.Extensions.Options;
using Owlos.Protocol;

namespace Owlos.Application;

/// <summary>A controller's setup line (docs/PROTOCOL.md 10): where the server is (Boards:PublicHost, PublicPort), the controller's id and its secret.</summary>
public sealed class SetupLines
{
    private readonly string _host;
    private readonly int _port;

    public SetupLines(IOptions<BoardsOptions> boards, IOptions<SiteOptions> site)
    {
        BoardsOptions b = boards.Value;
        _host = b.PublicHost.Length > 0 ? b.PublicHost : new Uri(site.Value.Url).Host;
        _port = b.PublicPort > 0 ? b.PublicPort : b.Port;
    }

    public string For(Guid thingId, string token) => new SetupLine(_host, _port, thingId, token).Format();
}
