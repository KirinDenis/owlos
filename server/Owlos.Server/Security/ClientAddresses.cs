using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Options;
using Owlos.Application;

namespace Owlos.Server.Security;

/// <summary>
/// The client's address (README.md 3): the connection's own, or - only when
/// the connection comes from a proxy - the nearest address in X-Forwarded-For
/// that is not one of the proxies. The machine itself is always a proxy (Caddy
/// in front on the same machine); Net:Proxies adds others. A forwarded request
/// from a private address that is not a proxy is said in the log, once an
/// address: a proxy there that is not listed makes everyone behind it one
/// address. Worked out once a request, kept in its Items.
/// </summary>
public sealed class ClientAddresses
{
    /// <summary>Where a proxy that is not listed would be: a private network, a container's, a VPN's.</summary>
    private static readonly AddressList Private = new AddressList("10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16, 100.64.0.0/10, fc00::/7, fe80::/10");
    /// <summary>The most addresses said in the log: a proxy is one or two, and nobody fills the log.</summary>
    private const int WarnedKept = 16;

    private readonly AddressList _proxies;
    private readonly ILogger<ClientAddresses> _log;
    private readonly ConcurrentDictionary<string, bool> _warned = new();

    public ClientAddresses(IOptions<NetOptions> net, ILogger<ClientAddresses> log)
    {
        _proxies = net.Value.ProxyList();
        _log = log;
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
            if (ctx.Request.Headers.ContainsKey("X-Forwarded-For"))
            {
                Unlisted(remote);
            }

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

    /// <summary>A forwarded request from a private address that is not a proxy: said once an address.</summary>
    private void Unlisted(IPAddress remote)
    {
        if (!Private.Contains(remote) || _warned.Count >= WarnedKept)
        {
            return;
        }

        if (_warned.TryAdd(remote.ToString(), true))
        {
            _log.LogWarning("net: {Address} sends X-Forwarded-For but is not a proxy in Net:Proxies; if it is one, list it - until then everyone behind it is one address: one rate limit, one lockout, unseen by the guard, and no Secure cookie",
                            remote);
        }
    }

    /// <summary>Over https: the connection's own, or a proxy's X-Forwarded-Proto.</summary>
    public bool IsHttps(HttpContext ctx) => ctx.Request.IsHttps ||
        (_proxies.Contains(Plain(ctx.Connection.RemoteIpAddress)) && ctx.Request.Headers["X-Forwarded-Proto"].ToString() == "https");

    private static IPAddress? Plain(IPAddress? ip) => ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4() : ip;
}
