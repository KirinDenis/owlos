using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;

namespace Owlos.Infrastructure;

/// <summary>
/// The server's firmware builder (IFirmwareBuilder, docs/ARCHITECTURE.md 11.4): the repository's own build
/// script - firmware\BUILD.BAT on Windows, firmware/build.sh elsewhere - with ESP-IDF 5.5, in a build
/// folder of the server's own for each chip, kept between builds, so a change compiles only what changed.
/// In Firmware:Work (Data:Dir\firmware when it is not set):
///   CHIP\build\     the chip's build folder (the script's OWL_BDIR)
///   CHIP\in\        the screens and the id of the build that runs now (OWL_BUILT: built_screens.h, built_id.h)
///   inputs\KEY.h    the screens of each key asked for, kept for its build
///   builds\KEY\     a finished build: manifest.json, its parts, and the two headers it was built with
///   logs\ID.txt     what each build said
/// The script sees the system's environment only, never the server's settings or secrets, and its log
/// names none of the server's folders. One build at a time: FirmwareQueue sees to that.
/// </summary>
public sealed partial class FirmwareBuilder : IFirmwareBuilder
{
    /// <summary>A build's log stops here: the line that reaches it goes in, then a line that says the log is cut.</summary>
    public const int MaxLog = 4 * 1024 * 1024;

    /// <summary>A line of a build's log is cut here: a compiler's longest are a few hundred signs.</summary>
    public const int MaxLine = 2000;

    // What a build's script may see of the server's environment: the system's own names. The server's
    // settings come as Section__Key variables on a server - its database, its pepper - and stay out.
    private static readonly string[] Passed =
    [
        "ALLUSERSPROFILE", "APPDATA", "CommonProgramFiles", "CommonProgramFiles(x86)", "CommonProgramW6432", "COMPUTERNAME", "ComSpec",
        "HOMEDRIVE", "HOMEPATH", "LOCALAPPDATA", "NUMBER_OF_PROCESSORS", "OS", "PATH", "PATHEXT", "PROCESSOR_ARCHITECTURE",
        "PROCESSOR_IDENTIFIER", "PROCESSOR_LEVEL", "PROCESSOR_REVISION", "ProgramData", "ProgramFiles", "ProgramFiles(x86)",
        "ProgramW6432", "PUBLIC", "SystemDrive", "SystemRoot", "TEMP", "TMP", "USERDOMAIN", "USERNAME", "USERPROFILE", "windir",
        "HOME", "USER", "LOGNAME", "LANG", "LC_ALL", "SHELL", "TMPDIR",
    ];

    private readonly FirmwareOptions _o;
    private readonly string _src;
    private readonly Catalog _catalog;
    private readonly ILogger<FirmwareBuilder> _log;
    private readonly FirmwareSources _sources = new FirmwareSources();
    private readonly LogScrub _scrub;
    private readonly object _logLock = new object();
    private bool _logFails;
    private readonly string _idf;
    private readonly string _tools;
    private readonly string _work;

    public FirmwareBuilder(IOptions<FirmwareOptions> options, IOptions<DataOptions> data, Catalog catalog, ILogger<FirmwareBuilder> log)
    {
        _o = options.Value;
        _src = _o.Sources.Length > 0 ? Path.GetFullPath(_o.Sources) : "";
        _catalog = catalog;
        _log = log;
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _idf = _o.Idf.Length > 0 ? _o.Idf : Path.Combine(home, "esp", "v5.5", "esp-idf");
        _tools = _o.IdfTools.Length > 0 ? _o.IdfTools : Path.Combine(home, ".espressif");
        _work = _o.Work.Length > 0 ? _o.Work : Path.Combine(data.Value.Dir, "firmware");
        // idf.py names the files of its build folder from the sources' folder: ..\data\firmware\esp32\build\owlos.bin
        string workFromSources = _src.Length > 0 ? Path.GetRelativePath(_src, _work) : "";
        _scrub = new LogScrub([(_src, "<firmware>"), (_idf, "<esp-idf>"), (_tools, "<idf-tools>"), (_work, "<work>"), (workFromSources, "<work>"),
                               (home, "<home>")]);
    }

    /// <summary>The script this computer builds with.</summary>
    public static string Script => OperatingSystem.IsWindows() ? "BUILD.BAT" : "build.sh";

    public string? Unable()
    {
        if (_src.Length == 0)
        {
            return "This server builds no firmware: its settings name no firmware sources (Firmware:Sources).";
        }

        if (!File.Exists(Path.Combine(_src, Script)) || FirmwareSources.OwlosVersion(_src) is null)
        {
            return $"This server builds no firmware: its firmware sources have no {Script} or no OWLOS version.";
        }

        string export = OperatingSystem.IsWindows() ? "export.bat" : "export.sh";
        if (!File.Exists(Path.Combine(_idf, export)) || FirmwareSources.IdfVersion(_idf) is null)
        {
            return "This server builds no firmware: ESP-IDF 5.5 is not where its settings say (Firmware:Idf).";
        }

        return null;
    }

    public FirmwareInputs Take(string chip, string screens)
    {
        string key = FirmwareSources.Key(_sources.Digest(_src), chip, FirmwareSources.IdfVersion(_idf) ?? "", screens);
        string version = $"{FirmwareSources.OwlosVersion(_src)}+{FirmwareBuild.IdOf(key)}";
        string inputs = Path.Combine(_work, "inputs");
        Directory.CreateDirectory(inputs);
        WriteIfOther(Path.Combine(inputs, key + ".h"), screens);
        (string commit, bool dirty) = Git();
        return new FirmwareInputs(key, version, commit, dirty);
    }

    public FirmwareInputs? Again(FirmwareBuild build)
    {
        if (!IsKey(build.Key))
        {
            return null;
        }

        string screens = Path.Combine(_work, "inputs", build.Key + ".h");
        return File.Exists(screens) ? Take(build.Chip, File.ReadAllText(screens)) : null;
    }

    public long? Kept(string key)
    {
        if (!IsKey(key))
        {
            return null;
        }

        string dir = Path.Combine(_work, "builds", key);
        string app = Path.Combine(dir, FirmwareBuild.AppFile);
        return File.Exists(Path.Combine(dir, "manifest.json")) && File.Exists(app) ? new FileInfo(app).Length : null;
    }

    public string? FileOf(string key, string name)
    {
        if (!IsKey(key) || name.Length == 0 || Path.GetFileName(name) != name || Kept(key) is null)
        {
            return null;
        }

        string path = Path.Combine(_work, "builds", key, name);
        return File.Exists(path) ? path : null;
    }

    public async Task<byte[]?> Read(string key, string name) => FileOf(key, name) is string path ? await File.ReadAllBytesAsync(path) : null;

    public async Task<BuildOutcome> Build(FirmwareBuild build, CancellationToken stop)
    {
        try
        {
            return await Make(build, stop);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _log.LogError(e, "firmware build {Id} failed", build.Id);
            string why = "The server could not build it: " + _scrub.Line(e.Message);
            Say(build.Id, why);
            return BuildOutcome.Failed(why);
        }
    }

    private async Task<BuildOutcome> Make(FirmwareBuild build, CancellationToken stop)
    {
        string? unable = Unable();
        if (unable is not null)
        {
            return Fail(build, unable);
        }

        CatalogChip? chip = _catalog.Chip(build.Chip);
        if (!IsKey(build.Key) || chip is null || chip.Partner || !ChipWord().IsMatch(chip.Id))
        {
            return Fail(build, "OWLOS does not run on that chip.");
        }

        string screensFile = Path.Combine(_work, "inputs", build.Key + ".h");
        if (!File.Exists(screensFile))
        {
            return Fail(build, "Its screens are not kept any more: build it again.");
        }

        string chipDir = Path.Combine(_work, chip.Id);
        string inDir = Path.Combine(chipDir, "in");
        string buildDir = Path.Combine(chipDir, "build");
        Directory.CreateDirectory(inDir);
        WriteIfOther(Path.Combine(inDir, "built_screens.h"), File.ReadAllText(screensFile));
        WriteIfOther(Path.Combine(inDir, "built_id.h"), IdHeader(build.Key));
        string from = build.Commit.Length == 0 ? "sources not in git" : $"sources {build.Commit[..Math.Min(10, build.Commit.Length)]}{(build.Dirty ? ", changed since" : "")}";
        Say(build.Id, $"Building firmware {build.Version} for the {chip.Title}: ESP-IDF {FirmwareSources.IdfVersion(_idf)}, {from}.");
        Stopwatch took = Stopwatch.StartNew();
        int? code = await RunScript(build, chip.Id, inDir, buildDir, stop);
        if (code is null)
        {
            return Fail(build, $"It took longer than {_o.Minutes} minutes: stopped.");
        }

        if (code != 0)
        {
            return Fail(build, "ESP-IDF did not build it: the end of its log says why.");
        }

        string done = Path.Combine(_work, "builds", build.Key);
        string part = done + ".part";
        if (Directory.Exists(part))
        {
            Directory.Delete(part, true);
        }

        FirmwarePacked? packed = FirmwarePacker.Pack(buildDir, chip.Id, chip.Title, build.Version, part, out string? why);
        if (packed is null)
        {
            return Fail(build, $"It was built, but it is no firmware to write: {why}.");
        }

        File.Copy(Path.Combine(inDir, "built_screens.h"), Path.Combine(part, "built_screens.h"), true);
        File.Copy(Path.Combine(inDir, "built_id.h"), Path.Combine(part, "built_id.h"), true);
        if (Directory.Exists(done))
        {
            Directory.Delete(done, true);
        }

        Directory.Move(part, done);
        long size = new FileInfo(Path.Combine(done, FirmwareBuild.AppFile)).Length;
        Say(build.Id, $"Built in {took.Elapsed.ToString("m\\:ss", CultureInfo.InvariantCulture)}: firmware {build.Version}, " +
                      $"{size.ToString("N0", CultureInfo.InvariantCulture)} bytes, {packed.Parts} parts to write.");
        return BuildOutcome.Built(size);
    }

    /// <summary>The script's exit code; null when it took too long and was stopped. The server stopping throws.</summary>
    private async Task<int?> RunScript(FirmwareBuild build, string chip, string inDir, string buildDir, CancellationToken stop)
    {
        string script = Path.Combine(_src, Script);
        ProcessStartInfo p = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe") { Arguments = $"/d /s /c \"\"{script}\" {chip}\"" }
            : new ProcessStartInfo("bash") { ArgumentList = { script, chip } };
        p.UseShellExecute = false;
        p.CreateNoWindow = true;
        p.RedirectStandardInput = true;
        p.RedirectStandardOutput = true;
        p.RedirectStandardError = true;
        p.StandardOutputEncoding = Encoding.UTF8;
        p.StandardErrorEncoding = Encoding.UTF8;
        p.WorkingDirectory = _src;
        Dictionary<string, string> passed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in Passed)
        {
            string? value = Environment.GetEnvironmentVariable(name);
            if (value is not null)
            {
                passed[name] = value;
            }
        }

        p.Environment.Clear();
        foreach (KeyValuePair<string, string> v in passed)
        {
            p.Environment[v.Key] = v.Value;
        }

        p.Environment["IDF_PATH"] = _idf;
        p.Environment["IDF_TOOLS_PATH"] = _tools;
        p.Environment["OWL_BUILT"] = inDir;
        p.Environment["OWL_BDIR"] = buildDir;
        p.Environment["PYTHONUNBUFFERED"] = "1";

        using Process process = new Process { StartInfo = p };
        process.OutputDataReceived += (_, e) => Heard(build.Id, e.Data);
        process.ErrorDataReceived += (_, e) => Heard(build.Id, e.Data);
        process.Start();
        // nothing to read: a pause or a question ends at once
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        using CancellationTokenSource time = CancellationTokenSource.CreateLinkedTokenSource(stop);
        time.CancelAfter(TimeSpan.FromMinutes(_o.Minutes));
        try
        {
            await process.WaitForExitAsync(time.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                // it ended by itself just now
            }

            process.WaitForExit(10000);
            stop.ThrowIfCancellationRequested();
            return null;
        }

        // the last lines of the output, read by their handlers
        process.WaitForExit();
        return process.ExitCode;
    }

    private void Heard(Guid id, string? line)
    {
        // Python on Windows writes "\r\r\n" after a line that ends in "\r\n", which reads as that line and an
        // empty one: a build's empty lines say nothing, so none are kept
        if (!string.IsNullOrWhiteSpace(line))
        {
            Say(id, line);
        }
    }

    private BuildOutcome Fail(FirmwareBuild build, string why)
    {
        Say(build.Id, why);
        return BuildOutcome.Failed(why);
    }

    public void Say(Guid buildId, string line)
    {
        string text = _scrub.Line(Controls().Replace(line.TrimEnd('\r'), ""));
        if (text.Length > MaxLine)
        {
            int keep = char.IsHighSurrogate(text[MaxLine - 1]) ? MaxLine - 1 : MaxLine;
            text = text[..keep] + " (the rest of the line is cut)";
        }

        lock (_logLock)
        {
            // This runs in the script's output handlers too, where an exception would end the whole server: a log that cannot be
            // written (a full disk) loses its line, and the build goes on to its own end.
            try
            {
                string dir = Path.Combine(_work, "logs");
                Directory.CreateDirectory(dir);
                string file = LogFile(buildId);
                long size = File.Exists(file) ? new FileInfo(file).Length : 0;
                if (size >= MaxLog)
                {
                    // cut already
                    return;
                }

                string add = text + "\n";
                byte[] bytes = Encoding.UTF8.GetBytes(add);
                if (size + bytes.Length >= MaxLog)
                {
                    // the line that reaches the end goes in, and the log says it ends: past MaxLog, nothing more is written
                    bytes = Encoding.UTF8.GetBytes(add + "(the rest of the log is cut: it is too long)\n");
                }

                using FileStream s = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                s.Write(bytes);
                _logFails = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (!_logFails)
                {
                    // once, until a line goes in again: a full disk would say it for every line
                    _logFails = true;
                    _log.LogWarning("firmware build {Id}: its log cannot be written, its lines are lost: {Why}", buildId, e.Message);
                }
            }
        }
    }

    public int Forget(IReadOnlySet<string> keep, DateTimeOffset before)
    {
        int gone = 0;
        DirectoryInfo builds = new DirectoryInfo(Path.Combine(_work, "builds"));
        if (builds.Exists)
        {
            foreach (DirectoryInfo d in builds.EnumerateDirectories())
            {
                // KEY, or KEY.part: one a build packing it left when the server stopped
                string key = d.Name.EndsWith(".part", StringComparison.Ordinal) ? d.Name[..^5] : d.Name;
                if (!keep.Contains(key) && d.LastWriteTimeUtc < before.UtcDateTime && Gone(() => d.Delete(true)))
                {
                    gone++;
                }
            }
        }

        DirectoryInfo inputs = new DirectoryInfo(Path.Combine(_work, "inputs"));
        if (inputs.Exists)
        {
            foreach (FileInfo f in inputs.EnumerateFiles("*.h"))
            {
                if (!keep.Contains(Path.GetFileNameWithoutExtension(f.Name)) && f.LastWriteTimeUtc < before.UtcDateTime && Gone(f.Delete))
                {
                    gone++;
                }
            }
        }

        DirectoryInfo logs = new DirectoryInfo(Path.Combine(_work, "logs"));
        if (logs.Exists)
        {
            lock (_logLock)
            {
                foreach (FileInfo f in logs.EnumerateFiles("*.txt"))
                {
                    if (f.LastWriteTimeUtc < before.UtcDateTime && Gone(f.Delete))
                    {
                        gone++;
                    }
                }
            }
        }

        return gone;
    }

    public int Wipe(IReadOnlyCollection<Guid> builds, IReadOnlyCollection<string> keys)
    {
        int gone = 0;
        foreach (string key in keys)
        {
            if (!IsKey(key))
            {
                continue;
            }

            foreach (string dir in new[] { Path.Combine(_work, "builds", key), Path.Combine(_work, "builds", key + ".part") })
            {
                if (Directory.Exists(dir) && Gone(() => Directory.Delete(dir, true)))
                {
                    gone++;
                }
            }

            string screens = Path.Combine(_work, "inputs", key + ".h");
            if (File.Exists(screens) && Gone(() => File.Delete(screens)))
            {
                gone++;
            }
        }

        lock (_logLock)
        {
            foreach (Guid id in builds)
            {
                string log = LogFile(id);
                if (File.Exists(log) && Gone(() => File.Delete(log)))
                {
                    gone++;
                }
            }
        }

        return gone;
    }

    /// <summary>Deletes; false when it could not (a file open, say): the next clean-up tries again.</summary>
    private bool Gone(Action delete)
    {
        try
        {
            delete();
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.LogDebug("an old firmware file stays for now: {Why}", e.Message);
            return false;
        }
    }

    public BuildLogPart Log(Guid buildId, long from, int max)
    {
        string file = LogFile(buildId);
        if (!File.Exists(file) || max <= 0)
        {
            return new BuildLogPart("", from);
        }

        using FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (from >= s.Length)
        {
            return new BuildLogPart("", Math.Min(from, s.Length));
        }

        s.Seek(from, SeekOrigin.Begin);
        byte[] buffer = new byte[(int)Math.Min(max, s.Length - from)];
        int n = s.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        if (n == 0)
        {
            return new BuildLogPart("", from);
        }

        int cut = Array.LastIndexOf(buffer, (byte)'\n', n - 1);
        if (cut < 0)
        {
            if (n < max)
            {
                return new BuildLogPart("", from);
            }

            // a line longer than a piece goes in pieces
            cut = n - 1;
        }

        return new BuildLogPart(Encoding.UTF8.GetString(buffer, 0, cut + 1), from + cut + 1);
    }

    /// <summary>The header that names the build in its firmware (firmware/main/build_id.h reads it).</summary>
    public static string IdHeader(string key) =>
        "/* The OWLOS server's build this firmware is (docs/ARCHITECTURE.md 11.4): the first signs of its key.\n" +
        " * Written by the server with built_screens.h: never edit it by hand. */\n" +
        "#pragma once\n" +
        $"#define OWL_BUILD_ID \"{FirmwareBuild.IdOf(key)}\"\n";

    private string LogFile(Guid id) => Path.Combine(_work, "logs", id.ToString("n", CultureInfo.InvariantCulture) + ".txt");

    /// <summary>
    /// The sources' commit, and whether what a build reads differs from it; ("", false) when they are not in
    /// git - a folder git ignores too, inside a repository of something else.
    /// </summary>
    private (string Commit, bool Dirty) Git()
    {
        string? head = Run("git", ["-C", _src, "rev-parse", "HEAD"]);
        string? tracked = Run("git", ["-C", _src, "ls-files", "--", "CMakeLists.txt"]);
        if (head is null || !CommitWord().IsMatch(head) || tracked != "CMakeLists.txt")
        {
            return ("", false);
        }

        List<string> args = ["-C", _src, "status", "--porcelain", "--", .. FirmwareSources.Top, "sdkconfig.defaults*", .. FirmwareSources.Folders];
        string? status = Run("git", args);
        return (head, status is null || status.Length > 0);
    }

    private static string? Run(string file, IEnumerable<string> args)
    {
        ProcessStartInfo p = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string a in args)
        {
            p.ArgumentList.Add(a);
        }

        try
        {
            using Process? process = Process.Start(p);
            if (process is null)
            {
                return null;
            }

            Task<string> errors = process.StandardError.ReadToEndAsync();
            string output = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }

            _ = errors.Result;
            return process.ExitCode == 0 ? output.Trim() : null;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // no git on this computer
            return null;
        }
    }

    private static void WriteIfOther(string path, string text)
    {
        if (File.Exists(path) && File.ReadAllText(path) == text)
        {
            return;
        }

        string part = path + ".part";
        File.WriteAllText(part, text);
        File.Move(part, path, overwrite: true);
    }

    public static bool IsKey(string key) => key.Length == FirmwareBuild.KeyLength && KeyWord().IsMatch(key);

    [GeneratedRegex("^[0-9a-f]+$")]
    private static partial Regex KeyWord();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex CommitWord();

    // a chip's id goes on the script's command line: a word of letters and figures, nothing a shell reads
    [GeneratedRegex("^[a-z0-9]{1,16}$")]
    private static partial Regex ChipWord();

    // the colours of a terminal and other control signs, which a log on a page has no use for
    [GeneratedRegex("\\x1b\\[[0-9;?]*[A-Za-z]|[\\x00-\\x08\\x0b-\\x1f\\x7f]")]
    private static partial Regex Controls();
}
