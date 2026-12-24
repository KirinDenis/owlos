using Owlos.Application;

namespace Owlos.Server.Background;

/// <summary>At start: the IP guard takes the blocks the database still holds.</summary>
public sealed class GuardStartup : IHostedService
{
    private readonly IpGuard _guard;

    public GuardStartup(IpGuard guard)
    {
        _guard = guard;
    }

    public Task StartAsync(CancellationToken cancellationToken) => _guard.Load();

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
