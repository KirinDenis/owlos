using System.Net;
using System.Text;
using System.Text.Json;

/// <summary>
/// One browser, or one board: its own cookies; X-Forwarded-For says which client
/// address it plays (the rig's server trusts 127.0.0.1 as a proxy). Bearer is the
/// admin key on /admin/api, a thing's token on /api/thing.
/// </summary>
sealed class Browser : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _site;

    public Browser(string site, string? address = null)
    {
        _site = site;
        Address = address;
        _http = new HttpClient(new HttpClientHandler { CookieContainer = Cookies, UseCookies = true }) { BaseAddress = new Uri(site) };
    }

    public CookieContainer Cookies { get; } = new CookieContainer();

    public string? Address { get; set; }

    public string? Bearer { get; set; }

    public string? AdminSession { get; set; }

    public string? UserAgent { get; set; }

    /// <summary>Expect: 100-continue - the body waits for the server's go, so a refusal comes before it is sent.</summary>
    public bool ExpectContinue { get; set; }

    public string? Cookie(string name) => Cookies.GetCookies(new Uri(_site))[name]?.Value;

    public Task<HttpResponseMessage> Get(string path) => _http.SendAsync(Make(HttpMethod.Get, path, null, null));

    public Task<HttpResponseMessage> Post(string path, object body, string? origin = null) => _http.SendAsync(Make(HttpMethod.Post, path, body, origin));

    public Task<HttpResponseMessage> Send(HttpMethod m, string path, object? body) => _http.SendAsync(Make(m, path, body, null));

    /// <summary>A GET whose answer is read as it comes (server-sent events): the call returns at the headers.</summary>
    public Task<HttpResponseMessage> Stream(string path, CancellationToken stop) =>
        _http.SendAsync(Make(HttpMethod.Get, path, null, null), HttpCompletionOption.ResponseHeadersRead, stop);

    /// <summary>A body sent as it is written - for the bodies a serializer would never make.</summary>
    public Task<HttpResponseMessage> PostRaw(string path, string json)
    {
        HttpRequestMessage req = Make(HttpMethod.Post, path, null, null);
        req.Content = new StringContent(json, Encoding.UTF8, "application/json");
        return _http.SendAsync(req);
    }

    public async Task<JsonElement?> Json(string path)
    {
        HttpResponseMessage r = await Get(path);
        if (!r.IsSuccessStatusCode)
        {
            return null;
        }

        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    }

    public void Dispose() => _http.Dispose();

    private HttpRequestMessage Make(HttpMethod m, string path, object? body, string? origin)
    {
        HttpRequestMessage req = new HttpRequestMessage(m, path);
        if (Address is not null)
        {
            req.Headers.Add("X-Forwarded-For", Address);
        }

        if (ExpectContinue)
        {
            req.Headers.ExpectContinue = true;
        }

        if (UserAgent is not null)
        {
            req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        }

        if (Bearer is not null)
        {
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", Bearer);
        }

        if (AdminSession is not null)
        {
            req.Headers.Add("X-Admin-Session", AdminSession);
        }

        if (origin is not null)
        {
            req.Headers.Add("Origin", origin);
        }

        if (body is not null)
        {
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        }

        return req;
    }
}
