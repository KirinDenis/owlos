using System.Security.Cryptography;
using System.Text;
using Owlos.Application;
using Owlos.Domain;
using Owlos.FakeBoard;

namespace Owlos.Tests;

/// <summary>
/// The firmware builder in memory, for the use cases' tests: a key from the chip, the screens and Sources
/// (a stand-in for the sources' digest: change it, and the same screens give another key), builds that
/// come right with Size or fail with Error, and a build that holds until Release while Hold is set. A build
/// keeps an app of Size bytes that names its version, as a real one's owlos.bin does (BoardClient.Image).
/// </summary>
public sealed class FakeFirmwareBuilder : IFirmwareBuilder
{
    private readonly object _lock = new();
    private readonly Dictionary<string, long> _kept = [];
    private readonly Dictionary<string, byte[]> _apps = [];
    private readonly Dictionary<Guid, StringBuilder> _logs = [];
    private TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public string? Why { get; set; }
    public string Sources { get; set; } = "sources 1";
    public long Size { get; set; } = 1_027_712;
    public string? Error { get; set; }
    public bool Hold { get; set; }
    public int Builds { get; private set; }
    public List<string> Screens { get; } = [];

    public string? Unable() => Why;

    public FirmwareInputs Take(string chip, string screens)
    {
        lock (_lock)
        {
            Screens.Add(screens);
        }

        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Sources}\n{chip}\n{screens}"))).ToLowerInvariant();
        return new FirmwareInputs(key, "0.1.0+" + FirmwareBuild.IdOf(key), "0123456789abcdef0123456789abcdef01234567", false);
    }

    public long? Kept(string key)
    {
        lock (_lock)
        {
            return _kept.TryGetValue(key, out long size) ? size : null;
        }
    }

    /// <summary>A firmware of this key, as if another build had made it.</summary>
    public void Keep(string key, long size)
    {
        lock (_lock)
        {
            _kept[key] = size;
        }
    }

    /// <summary>The firmware of this key gone from the server, as a cleanup takes it.</summary>
    public void Forget(string key)
    {
        lock (_lock)
        {
            _kept.Remove(key);
            _apps.Remove(key);
        }
    }

    /// <summary>A firmware of this key with these bytes as its app (owlos.bin): what a firmware over the air sends.</summary>
    public void KeepApp(string key, byte[] app)
    {
        lock (_lock)
        {
            _kept[key] = app.Length;
            _apps[key] = app;
        }
    }

    public async Task<BuildOutcome> Build(FirmwareBuild build, CancellationToken stop)
    {
        lock (_lock)
        {
            Builds++;
        }

        Say(build.Id, "[1/2] Building C object main.c.obj");
        if (Hold)
        {
            await _release.Task.WaitAsync(stop);
        }

        if (Error is not null)
        {
            Say(build.Id, Error);
            return BuildOutcome.Failed(Error);
        }

        Say(build.Id, "[2/2] Linking owlos.elf");
        KeepApp(build.Key, BoardClient.Image(build.Version, (int)Size));
        return BuildOutcome.Built(Size);
    }

    /// <summary>A build that holds goes on.</summary>
    public void Release()
    {
        _release.TrySetResult();
        _release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Say(Guid buildId, string line)
    {
        lock (_lock)
        {
            if (!_logs.TryGetValue(buildId, out StringBuilder? log))
            {
                log = new StringBuilder();
                _logs[buildId] = log;
            }

            log.Append(line).Append('\n');
        }
    }

    public string LogOf(Guid buildId)
    {
        lock (_lock)
        {
            return _logs.TryGetValue(buildId, out StringBuilder? log) ? log.ToString() : "";
        }
    }

    public string? FileOf(string key, string name) => Kept(key) is null ? null : $"/kept/{key}/{name}";

    public Task<byte[]?> Read(string key, string name)
    {
        lock (_lock)
        {
            return Task.FromResult(name == "owlos.bin" && _apps.TryGetValue(key, out byte[]? app) ? app.ToArray() : null);
        }
    }

    public BuildLogPart Log(Guid buildId, long from, int max)
    {
        byte[] all = Encoding.UTF8.GetBytes(LogOf(buildId));
        if (from >= all.Length)
        {
            return new BuildLogPart("", from);
        }

        int n = (int)Math.Min(max, all.Length - from);
        return new BuildLogPart(Encoding.UTF8.GetString(all, (int)from, n), from + n);
    }
}
