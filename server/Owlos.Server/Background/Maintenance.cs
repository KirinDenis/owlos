using Owlos.Application;

namespace Owlos.Server.Background;

/// <summary>
/// Once at start and then every hour: the clean-up (the use case CleanUp -
/// ended sessions and links, old addresses, old lockout counts, old
/// readings), then the IP guard's old counters forgotten.
/// </summary>
public sealed class Maintenance : BackgroundService
{
    private readonly CleanUp _cleanUp;
    private readonly IpGuard _guard;
    private readonly ILogger<Maintenance> _log;

    public Maintenance(CleanUp cleanUp, IpGuard guard, ILogger<Maintenance> log)
    {
        _cleanUp = cleanUp;
        _guard = guard;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    CleanedUp done = await _cleanUp.Handle();
                    _guard.Sweep();
                    if (done.Sessions + done.Links + done.Addresses + done.Readings + done.Online > 0)
                    {
                        _log.LogInformation("maintenance: {Sessions} sessions and {Links} links ended, {Addresses} old addresses, {Readings} old readings and {Online} old online records erased",
                                            done.Sessions, done.Links, done.Addresses, done.Readings, done.Online);
                    }
                }
                catch (Exception e)
                {
                    _log.LogError(e, "maintenance failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // the server stops
        }
    }
}
