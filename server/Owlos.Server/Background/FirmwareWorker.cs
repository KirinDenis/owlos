using Owlos.Application;

namespace Owlos.Server.Background;

/// <summary>
/// Builds the firmware people asked for, one at a time and oldest first (FirmwareQueue, docs/ARCHITECTURE.md
/// 11.4). At the start the builds the server stopped in the middle of wait again; then whatever waits is
/// built, and the worker sleeps until a build is queued - or a minute, should a wake go missing.
/// </summary>
public sealed class FirmwareWorker : BackgroundService
{
    private readonly FirmwareQueue _queue;
    private readonly ILogger<FirmwareWorker> _log;

    public FirmwareWorker(FirmwareQueue queue, ILogger<FirmwareWorker> log)
    {
        _queue = queue;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            try
            {
                int again = await _queue.Recover();
                if (again > 0)
                {
                    _log.LogInformation("firmware: {Count} builds the server stopped in the middle of wait again", again);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                _log.LogError(e, "firmware: the builds the server stopped in the middle of were not found");
            }

            while (!stoppingToken.IsCancellationRequested)
            {
                bool built = false;
                try
                {
                    built = await _queue.RunNext(stoppingToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    _log.LogError(e, "firmware: a build went wrong");
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                }

                if (!built)
                {
                    await _queue.Sleep(TimeSpan.FromMinutes(1), stoppingToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // the server stops: a build in the middle stays running, and waits again at the next start
        }
    }
}
