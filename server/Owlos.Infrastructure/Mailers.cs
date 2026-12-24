using System.Net;
using System.Net.Mail;
using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Owlos.Application;

namespace Owlos.Infrastructure;

/// <summary>
/// Mail:Mode=log (the default): a mail is not sent but written to
/// Data:Dir\mail\&lt;time&gt;.txt, where a test rig reads the link. For a
/// machine of one's own, never for people. The file is the mail itself (its
/// To: line too, as a mailbox would hold it); the log names only the file -
/// the address stays out of the log.
/// </summary>
public sealed class LogMailer : IMailer
{
    private readonly string _folder;
    private readonly ILogger<LogMailer> _log;
    private int _n;

    public LogMailer(IOptions<DataOptions> data, ILogger<LogMailer> log)
    {
        _folder = Path.Combine(data.Value.Dir, "mail");
        _log = log;
    }

    public async Task Send(Mail mail)
    {
        Directory.CreateDirectory(_folder);
        string name = $"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{Interlocked.Increment(ref _n):D4}.txt";
        string text = $"To: {mail.To}\r\nSubject: {mail.Subject}\r\n\r\n{mail.Body}";
        await File.WriteAllTextAsync(Path.Combine(_folder, name), text);
        _log.LogInformation("mail (not sent, Mail:Mode=log): {Subject} -> {File}", mail.Subject, Path.Combine(_folder, name));
    }
}

/// <summary>
/// Mail:Mode=smtp: System.Net.Mail.SmtpClient, STARTTLS unless Mail:Ssl=false.
/// UTF-8 subject and body (a name can be anything), a Message-ID of the
/// sender's domain (filters distrust mail without one), and a time limit. A
/// mail that does not go is said loudly in the log - never with its address -
/// and the server keeps running.
/// </summary>
public sealed class SmtpMailer : IMailer
{
    private readonly MailOptions _options;
    private readonly ILogger<SmtpMailer> _log;

    public SmtpMailer(IOptions<MailOptions> options, ILogger<SmtpMailer> log)
    {
        _options = options.Value;
        _log = log;
    }

    public async Task Send(Mail mail)
    {
        using SmtpClient client = new SmtpClient(_options.Host, _options.Port)
        {
            EnableSsl = _options.Ssl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = _options.TimeoutSeconds * 1000,
        };
        if (!string.IsNullOrEmpty(_options.User))
        {
            client.Credentials = new NetworkCredential(_options.User, _options.Password);
        }

        try
        {
            using MailMessage m = new MailMessage(_options.From, mail.To, mail.Subject, mail.Body)
            {
                SubjectEncoding = System.Text.Encoding.UTF8,
                BodyEncoding = System.Text.Encoding.UTF8,
                HeadersEncoding = System.Text.Encoding.UTF8,
            };
            m.Headers.Add("Message-ID", $"<{Guid.NewGuid():N}@{m.From!.Host}>");
            await client.SendMailAsync(m);
        }
        catch (Exception e) when (e is SmtpException or InvalidOperationException or IOException or FormatException or System.Net.Sockets.SocketException)
        {
            // A mail that did not go is the person's "check your mail" with nothing in it: say so loudly, keep running.
            // Never the address: the log keeps none.
            _log.LogError("mail: NOT SENT ({Subject}): {Problem}", mail.Subject, e.Message);
        }
    }
}

/// <summary>
/// The mails go out in the background, one by one (with Mail:Mode=smtp): a
/// request that sends a mail answers at once, whatever the mail server's
/// speed - so a slow server holds no request, and the time of an answer says
/// nothing about whether a mail went. At most Capacity wait; past that the
/// newest is dropped and said in the log. When the server stops, the mails
/// still waiting are sent first.
/// </summary>
public sealed class MailOutbox : BackgroundService, IMailer
{
    public const int Capacity = 1000;

    private readonly IMailer _inner;
    private readonly ILogger<MailOutbox> _log;
    private readonly Channel<Mail> _queue = Channel.CreateBounded<Mail>(new BoundedChannelOptions(Capacity) { SingleReader = true });

    public MailOutbox(IMailer inner, ILogger<MailOutbox> log)
    {
        _inner = inner;
        _log = log;
    }

    public Task Send(Mail mail)
    {
        if (!_queue.Writer.TryWrite(mail))
        {
            _log.LogError("mail: NOT SENT ({Subject}): {Capacity} mails wait already", mail.Subject, Capacity);
        }

        return Task.CompletedTask;
    }

    /// <summary>How many wait now.</summary>
    public int Waiting => _queue.Reader.Count;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Not stopped by the token: the loop ends when StopAsync closes the queue and the last mail is out.
        await foreach (Mail mail in _queue.Reader.ReadAllAsync(CancellationToken.None))
        {
            try
            {
                await _inner.Send(mail);
            }
            catch (Exception e)
            {
                _log.LogError("mail: NOT SENT ({Subject}): {Kind}: {Problem}", mail.Subject, e.GetType().Name, e.Message);
            }
        }
    }

    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _queue.Writer.TryComplete();
        return base.StopAsync(cancellationToken);
    }
}
