using System.Net;
using Microsoft.Extensions.Options;
using Owlos.Application;

namespace Owlos.Server.Security;

/// <summary>
/// The client's address (README.md 3): the connection's own, or - only when
/// the connection comes from a proxy listed in Net:Proxies - the nearest
/// address in X-Forwarded-For that is not one of those proxies. Worked out
/// once a request, kept in its Items.
/// </summary>
public sealed class ClientAddresses
{
    private readonly AddressList _proxies;

    public ClientAddresses(IOptions<NetOptions> net)
    {
        _proxies = net.Value.ProxyList();
    }

    private const string Key = "owl.address";

    public string Of(HttpContext ctx)
    {
        if (ctx.Items[Key] is string s)
        {
            return s;
        }

        string a = Resolve(ctx);
        ctx.Items[Key] = a;
        return a;
    }

    private string Resolve(HttpContext ctx)
    {
        IPAddress? remote = Plain(ctx.Connection.RemoteIpAddress);
        if (remote is null)
        {
            return "";
        }

        if (!_proxies.Contains(remote))
        {
            return remote.ToString();
        }

        string[] chain = ctx.Request.Headers["X-Forwarded-For"].ToString().Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (int i = chain.Length - 1; i >= 0; i--)
        {
            if (!IPAddress.TryParse(chain[i], out IPAddress? ip))
            {
                break;
            }

            ip = Plain(ip)!;
            if (!_proxies.Contains(ip))
            {
                return ip.ToString();
            }
        }

        return remote.ToString();
    }

    /// <summary>Over https: the connection's own, or a listed proxy's X-Forwarded-Proto.</summary>
    public bool IsHttps(HttpContext ctx) => ctx.Request.IsHttps ||
        (_proxies.Contains(Plain(ctx.Connection.RemoteIpAddress)) && ctx.Request.Headers["X-Forwarded-Proto"].ToString() == "https");

    private static IPAddress? Plain(IPAddress? ip) => ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4() : ip;
}
