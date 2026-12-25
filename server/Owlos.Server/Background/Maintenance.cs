using Owlos.Application;

namespace Owlos.Server.Background;

/// <summary>
/// Once at start and then every hour: the IP guard's old counters forgotten,
/// the clean-up (the use case CleanUp - ended sessions and links, old
/// addresses and activity, old lockout counts and blocks, accounts never
/// confirmed, old readings; each step on its own), then the firmware nobody
/// wants any more (ForgetOldBuilds). A part that fails is said in the log, and
/// the others still run.
/// </summary>
public sealed class Maintenance : BackgroundService
{
    private readonly CleanUp _cleanUp;
    private readonly ForgetOldBuilds _oldBuilds;
    private readonly IpGuard _guard;
    private readonly ILogger<Maintenance> _log;

    public Maintenance(CleanUp cleanUp, ForgetOldBuilds oldBuilds, IpGuard guard, ILogger<Maintenance> log)
    {
        _cleanUp = cleanUp;
        _oldBuilds = oldBuilds;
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
                    _guard.Sweep();
                }
                catch (Exception e)
                {
                    _log.LogError(e, "maintenance of the guard's counters failed");
                }

                try
                {
                    CleanedUp done = await _cleanUp.Handle();
                    if (done.Total > 0)
                    {
                        _log.LogInformation("maintenance: {Sessions} sessions and {Links} links ended, {Addresses} old addresses and {Activity} old activity, " +
                                            "{Locks} lockout counts and {Bans} old blocks, {Unverified} accounts never confirmed, " +
                                            "{Readings} old readings and {Online} old online records erased",
                                            done.Sessions, done.Links, done.Addresses, done.Activity, done.Locks, done.Bans, done.Unverified,
                                            done.Readings, done.Online);
                    }
                }
                catch (Exception e)
                {
                    _log.LogError(e, "maintenance failed");
                }

                try
                {
                    int builds = await _oldBuilds.Handle();
                    if (builds > 0)
                    {
                        _log.LogInformation("maintenance: {Builds} old firmware builds, screens and logs erased", builds);
                    }
                }
                catch (Exception e)
                {
                    _log.LogError(e, "maintenance of the old firmware builds failed");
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
