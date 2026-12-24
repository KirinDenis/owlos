using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Infrastructure;

namespace Owlos.Tests;

/// <summary>
/// A mail server of a few lines on loopback: speaks enough SMTP for
/// SmtpClient (EHLO, MAIL, RCPT, DATA, QUIT) and keeps what it was given.
/// Slow = waits that long before every answer (a slow mail server).
/// </summary>
public sealed class FakeSmtp : IAsyncDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<(string From, List<string> To, string Data)> _got = [];
    private readonly Task _loop;

    public TimeSpan Slow { get; set; } = TimeSpan.Zero;
    public int Port { get; }

    public FakeSmtp()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _loop = Task.Run(Serve);
    }

    public IReadOnlyList<(string From, List<string> To, string Data)> Got
    {
        get
        {
            lock (_got)
            {
                return _got.ToList();
            }
        }
    }

    public async Task<bool> WaitFor(int count, int ms = 5000)
    {
        for (int t = 0; t < ms; t += 20)
        {
            if (Got.Count >= count)
            {
                return true;
            }

            await Task.Delay(20);
        }

        return false;
    }

    private async Task Serve()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient c;
            try
            {
                c = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch
            {
                return;
            }

            _ = Task.Run(() => One(c));
        }
    }

    private async Task One(TcpClient c)
    {
        using TcpClient _ = c;
        NetworkStream s = c.GetStream();
        StreamReader r = new StreamReader(s, Encoding.ASCII);
        StreamWriter w = new StreamWriter(s, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
        async Task Say(string line)
        {
            if (Slow > TimeSpan.Zero)
            {
                await Task.Delay(Slow);
            }

            await w.WriteLineAsync(line);
        }

        await Say("220 fake ESMTP");
        string from = "";
        List<string> to = new List<string>();
        while (await r.ReadLineAsync() is { } line)
        {
            string cmd = line.Length >= 4 ? line[..4].ToUpperInvariant() : line.ToUpperInvariant();
            if (cmd is "EHLO" or "HELO")
            {
                await w.WriteLineAsync("250-fake");
                await Say("250 8BITMIME");
            }
            else if (cmd == "MAIL")
            {
                from = line[10..].Trim('<', '>', ' ');
                await Say("250 ok");
            }
            else if (cmd == "RCPT")
            {
                to.Add(line[8..].Trim('<', '>', ' '));
                await Say("250 ok");
            }
            else if (cmd == "DATA")
            {
                await Say("354 go on");
                StringBuilder data = new StringBuilder();
                while (await r.ReadLineAsync() is { } d && d != ".")
                {
                    data.Append(d).Append("\r\n");
                }

                lock (_got)
                {
                    _got.Add((from, to.ToList(), data.ToString()));
                }

                to.Clear();
                await Say("250 queued");
            }
            else if (cmd == "QUIT")
            {
                await Say("221 bye");
                return;
            }
            else
            {
                await Say("250 ok");
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener.Stop();
        try
        {
            await _loop;
        } catch { }
    }
}

/// <summary>A logger that keeps what was said, for the tests to read.</summary>
public sealed class ListLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = new List<string>();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        lock (Lines)
        {
            Lines.Add(formatter(state, exception));
        }
    }
}

public class MailTests
{
    private static IOptions<MailOptions> On(int port, int timeoutSeconds = 20)
    {
        return Options.Create(new MailOptions
        {
            Mode = "smtp",
            Host = "127.0.0.1",
            Port = port,
            From = "OWLOS <noreply@owlos.test>",
            Ssl = false,
            TimeoutSeconds = timeoutSeconds,
        });
    }

    [Fact]
    public async Task A_mail_reaches_the_mail_server_whole()
    {
        await using FakeSmtp smtp = new FakeSmtp();
        ListLogger<SmtpMailer> log = new ListLogger<SmtpMailer>();
        SmtpMailer m = new SmtpMailer(On(smtp.Port), log);
        await m.Send(Mails.Verify("owner@example.com", "Owner Ünal", "http://site.test/account.html#verify=abc"));
        Assert.True(await smtp.WaitFor(1));
        (string From, List<string> To, string Data) got = smtp.Got[0];
        Assert.Equal("noreply@owlos.test", got.From);
        Assert.Equal(new[] { "owner@example.com" }, got.To);
        Assert.Contains("Message-ID: <", got.Data);
        Assert.Contains("@owlos.test>", got.Data);
        Assert.Contains("utf-8", got.Data, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task A_mail_server_that_is_not_there_is_said_in_the_log_without_the_address()
    {
        TcpListener probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();                                                       // a port nobody listens on now
        ListLogger<SmtpMailer> log = new ListLogger<SmtpMailer>();
        SmtpMailer m = new SmtpMailer(On(port, timeoutSeconds: 3), log);
        await m.Send(Mails.Reset("owner@example.com", "http://site.test/account.html#reset=abc"));
        Assert.Single(log.Lines);
        Assert.Contains("NOT SENT", log.Lines[0]);
        Assert.DoesNotContain("owner@example.com", log.Lines[0]);
    }

    [Fact]
    public async Task The_outbox_answers_at_once_and_a_slow_server_still_gets_every_mail()
    {
        await using FakeSmtp smtp = new FakeSmtp { Slow = TimeSpan.FromMilliseconds(100) };
        ListLogger<SmtpMailer> smtpLog = new ListLogger<SmtpMailer>();
        ListLogger<MailOutbox> log = new ListLogger<MailOutbox>();
        MailOutbox outbox = new MailOutbox(new SmtpMailer(On(smtp.Port), smtpLog), log);
        await outbox.StartAsync(CancellationToken.None);
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 3; i++)
        {
            await outbox.Send(Mails.Reset($"p{i}@example.com", "http://site.test/#reset=" + i));
        }

        Assert.True(clock.ElapsedMilliseconds < 200, $"{clock.ElapsedMilliseconds} ms to hand over three mails");
        Assert.True(await smtp.WaitFor(3, 15000));
        Assert.Equal(new[] { "p0@example.com", "p1@example.com", "p2@example.com" }, smtp.Got.Select(g => g.To[0]));
        await outbox.StopAsync(CancellationToken.None);
        Assert.Empty(log.Lines);
        Assert.Empty(smtpLog.Lines);
    }

    [Fact]
    public async Task The_outbox_sends_what_waits_before_it_stops()
    {
        await using FakeSmtp smtp = new FakeSmtp { Slow = TimeSpan.FromMilliseconds(50) };
        MailOutbox outbox = new MailOutbox(new SmtpMailer(On(smtp.Port), new ListLogger<SmtpMailer>()), new ListLogger<MailOutbox>());
        await outbox.StartAsync(CancellationToken.None);
        for (int i = 0; i < 3; i++)
        {
            await outbox.Send(Mails.Reset($"p{i}@example.com", "http://site.test/#reset=" + i));
        }

        await outbox.StopAsync(CancellationToken.None);                   // the server stops
        Assert.Equal(3, smtp.Got.Count);
    }

    [Fact]
    public async Task The_outbox_is_bounded()
    {
        // Not started: nothing takes mails out of the queue, so it fills.
        ListLogger<MailOutbox> log = new ListLogger<MailOutbox>();
        MailOutbox outbox = new MailOutbox(new Stuck(), log);
        for (int i = 0; i < MailOutbox.Capacity + 10; i++)
        {
            await outbox.Send(new Mail("x@example.com", "s", "b"));
        }

        Assert.Equal(10, log.Lines.Count);
        Assert.Equal(MailOutbox.Capacity, outbox.Waiting);
    }

    private sealed class Stuck : IMailer
    {
        public Task Send(Mail mail) => Task.CompletedTask;
    }
}
