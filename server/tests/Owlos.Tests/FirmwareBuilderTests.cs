using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Owlos.Application;
using Owlos.Domain;
using Owlos.Infrastructure;

namespace Owlos.Tests;

/// <summary>
/// The server's firmware builder (docs/ARCHITECTURE.md 11.4) with a stand-in for the repository's build
/// script: it runs the script with the folders it is given and nothing of the server's own environment,
/// keeps what it built by its key, and its log names none of the server's folders. The key follows the
/// inputs and nothing else. A real ESP-IDF build is the panel demo's (server/README.md).
/// </summary>
public sealed class FirmwareBuilderTests : IDisposable
{
    private const string Screens = "/* the screens of a test */\n#define OWL_TEST_SCREENS 1\n";
    private const string Secret = "OWLOS_TEST_SECRET";

    private readonly string _root;
    private readonly string _src;
    private readonly string _idf;

    public FirmwareBuilderTests()
    {
        _root = Directory.CreateTempSubdirectory("owlos-fw-").FullName;
        _src = Path.Combine(_root, "src");
        _idf = Path.Combine(_root, "idf");
        string version = Path.Combine(_src, "components", "owl_proto", "include");
        Directory.CreateDirectory(version);
        File.WriteAllText(Path.Combine(version, "owl_version.h"), "#pragma once\n#define OWLOS_VERSION \"0.1.0\"\n");
        File.WriteAllText(Path.Combine(_src, "CMakeLists.txt"), "project(owlos)\n");
        Directory.CreateDirectory(Path.Combine(_src, "main"));
        File.WriteAllText(Path.Combine(_src, "main", "main.c"), "int main(void) { return 0; }\n");
        File.WriteAllText(Path.Combine(_src, "BUILD.BAT"), Bat());
        File.WriteAllText(Path.Combine(_src, "build.sh"), Sh());
        Directory.CreateDirectory(Path.Combine(_idf, "tools", "cmake"));
        File.WriteAllText(Path.Combine(_idf, "export.bat"), "");
        File.WriteAllText(Path.Combine(_idf, "export.sh"), "");
        File.WriteAllText(Path.Combine(_idf, "tools", "cmake", "version.cmake"),
                          "set(IDF_VERSION_MAJOR 5)\nset(IDF_VERSION_MINOR 5)\nset(IDF_VERSION_PATCH 0)\n");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // a stopped script lets go of its files a moment later: the temp folder keeps them
        }
        catch (UnauthorizedAccessException)
        {
            // the same
        }
    }

    private static string Esc => ((char)27).ToString();

    // what firmware\BUILD.BAT leaves in OWL_BDIR when ESP-IDF built it: the files FirmwarePacker reads
    private static string Bat() => string.Join("\r\n",
        "@echo off",
        "if \"%~1\"==\"\" exit /b 2",
        "echo [1/2] Building C object for %~1 in %~dp0",
        "echo idf %IDF_PATH% tools %IDF_TOOLS_PATH%",
        $"echo secret [%{Secret}%]",
        $"echo {Esc}[0;32mgreen{Esc}[0m",
        "if exist \"%~dp0fail.txt\" (",
        "  echo error: it does not build",
        "  exit /b 1",
        ")",
        "if exist \"%~dp0slow.txt\" ping -n 60 127.0.0.1 >nul",
        "mkdir \"%OWL_BDIR%\\bootloader\" 2>nul",
        "mkdir \"%OWL_BDIR%\\partition_table\" 2>nul",
        "echo {\"target\": \"%~1\", \"project_version\": \"1\"} > \"%OWL_BDIR%\\project_description.json\"",
        "> \"%OWL_BDIR%\\flash_args\" echo --flash_mode dio --flash_freq 40m --flash_size 4MB",
        ">> \"%OWL_BDIR%\\flash_args\" echo 0x1000 bootloader/bootloader.bin",
        ">> \"%OWL_BDIR%\\flash_args\" echo 0x10000 owlos.bin",
        ">> \"%OWL_BDIR%\\flash_args\" echo 0x8000 partition_table/partition-table.bin",
        ">> \"%OWL_BDIR%\\flash_args\" echo 0xd000 ota_data_initial.bin",
        "type \"%OWL_BUILT%\\built_id.h\" \"%OWL_BUILT%\\built_screens.h\" > \"%OWL_BDIR%\\owlos.bin\" 2>nul",
        "> \"%OWL_BDIR%\\bootloader\\bootloader.bin\" echo boot",
        "> \"%OWL_BDIR%\\partition_table\\partition-table.bin\" echo table",
        "> \"%OWL_BDIR%\\ota_data_initial.bin\" echo ota",
        "echo [2/2] Linking owlos.elf",
        "");

    private static string Sh() => string.Join("\n",
        "#!/usr/bin/env bash",
        "chip=\"$1\"",
        "here=\"$(cd \"$(dirname \"$0\")\" && pwd)\"",
        "echo \"[1/2] Building C object for $chip in $here/\"",
        "echo \"idf $IDF_PATH tools $IDF_TOOLS_PATH\"",
        $"echo \"secret [${{{Secret}:-}}]\"",
        "printf '\\033[0;32mgreen\\033[0m\\n'",
        "if [ -f \"$here/fail.txt\" ]; then echo 'error: it does not build'; exit 1; fi",
        "if [ -f \"$here/slow.txt\" ]; then sleep 60; fi",
        "mkdir -p \"$OWL_BDIR/bootloader\" \"$OWL_BDIR/partition_table\"",
        "printf '{\"target\": \"%s\", \"project_version\": \"1\"}\\n' \"$chip\" > \"$OWL_BDIR/project_description.json\"",
        "printf -- '--flash_mode dio --flash_freq 40m --flash_size 4MB\\n0x1000 bootloader/bootloader.bin\\n0x10000 owlos.bin\\n" +
        "0x8000 partition_table/partition-table.bin\\n0xd000 ota_data_initial.bin\\n' > \"$OWL_BDIR/flash_args\"",
        "cat \"$OWL_BUILT/built_id.h\" \"$OWL_BUILT/built_screens.h\" > \"$OWL_BDIR/owlos.bin\"",
        "echo boot > \"$OWL_BDIR/bootloader/bootloader.bin\"",
        "echo table > \"$OWL_BDIR/partition_table/partition-table.bin\"",
        "echo ota > \"$OWL_BDIR/ota_data_initial.bin\"",
        "echo '[2/2] Linking owlos.elf'",
        "");

    private FirmwareBuilder Builder(int minutes = 5, string? sources = null, string? idf = null)
    {
        FirmwareOptions o = new FirmwareOptions
        {
            Sources = sources ?? _src,
            Idf = idf ?? _idf,
            IdfTools = Path.Combine(_root, "tools"),
            Work = Path.Combine(_root, "work"),
            Minutes = minutes,
        };
        return new FirmwareBuilder(Options.Create(o), Options.Create(new DataOptions { Dir = _root }), Harness.Catalog,
                                   NullLogger<FirmwareBuilder>.Instance);
    }

    private static FirmwareBuild Of(FirmwareInputs inputs, string chip = "esp32") =>
        FirmwareBuild.Queue(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), chip, inputs.Key, inputs.Version, inputs.Commit, inputs.Dirty,
                            ScreenTests.Noon);

    [Fact]
    public async Task A_build_runs_the_script_and_keeps_its_firmware_by_its_key()
    {
        Environment.SetEnvironmentVariable(Secret, "the-servers-own-secret");
        FirmwareBuilder builder = Builder();
        Assert.Null(builder.Unable());
        FirmwareInputs inputs = builder.Take("esp32", Screens);
        FirmwareBuild b = Of(inputs);

        BuildOutcome outcome = await builder.Build(b, CancellationToken.None);

        Assert.True(outcome.Ok, outcome.Error);
        string id = FirmwareBuild.IdOf(inputs.Key);
        Assert.Equal(("0.1.0+" + id, "", false), (inputs.Version, inputs.Commit, inputs.Dirty));   // its sources are in no git
        Assert.Equal(outcome.Size, builder.Kept(inputs.Key));
        string app = File.ReadAllText(builder.FileOf(inputs.Key, "owlos.bin")!);
        Assert.Contains($"#define OWL_BUILD_ID \"{id}\"", app);
        Assert.Contains("#define OWL_TEST_SCREENS 1", app);
        using (JsonDocument manifest = JsonDocument.Parse(File.ReadAllText(builder.FileOf(inputs.Key, "manifest.json")!)))
        {
            Assert.Equal(inputs.Version, manifest.RootElement.GetProperty("version").GetString());
        }

        foreach (string part in new[] { "bootloader.bin", "partition-table.bin", "ota_data_initial.bin" })
        {
            Assert.NotNull(builder.FileOf(inputs.Key, part));
        }

        Assert.Null(builder.FileOf(inputs.Key, "../manifest.json"));
        Assert.Null(builder.FileOf(inputs.Key, "owlos.elf"));
        Assert.Null(builder.FileOf("not-a-key", "manifest.json"));
        Assert.False(Directory.Exists(Path.Combine(_root, "work", "builds", inputs.Key + ".part")));

        string log = builder.Log(b.Id, 0, 1 << 20).Text;
        Assert.Contains("Building firmware " + inputs.Version + " for the ESP32: ESP-IDF 5.5.0, sources not in git.", log);
        Assert.Contains("[1/2] Building C object for esp32 in <firmware>", log);
        Assert.Contains("idf <esp-idf> tools <idf-tools>", log);
        Assert.Contains("secret []", log);                       // the server's environment stays its own
        Assert.Contains("\ngreen\n", log);                       // a terminal's colours are no use on a page
        Assert.Contains("Built in ", log);
        Assert.DoesNotContain("the-servers-own-secret", log);
        Assert.DoesNotContain(_root, log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Esc, log, StringComparison.Ordinal);   // ordinal: a culture's comparison passes over control signs

        // the same inputs, the same key: nothing to build; another chip is another firmware
        Assert.Equal(inputs.Key, builder.Take("esp32", Screens).Key);
        Assert.NotEqual(inputs.Key, builder.Take("esp32s3", Screens).Key);
        Assert.NotEqual(inputs.Key, builder.Take("esp32", Screens + "\n").Key);
        Assert.Null(builder.Kept(builder.Take("esp32s3", Screens).Key));
    }

    [Fact]
    public async Task A_build_that_fails_says_why_and_keeps_nothing()
    {
        File.WriteAllText(Path.Combine(_src, "fail.txt"), "");
        FirmwareBuilder builder = Builder();
        FirmwareInputs inputs = builder.Take("esp32", Screens);
        FirmwareBuild b = Of(inputs);

        BuildOutcome outcome = await builder.Build(b, CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.Equal("ESP-IDF did not build it: the end of its log says why.", outcome.Error);
        Assert.Null(builder.Kept(inputs.Key));
        string log = builder.Log(b.Id, 0, 1 << 20).Text;
        Assert.Contains("error: it does not build", log);
        Assert.EndsWith(outcome.Error + "\n", log);
    }

    [Fact]
    public async Task A_build_that_takes_too_long_is_stopped_and_the_server_stopping_stops_it()
    {
        File.WriteAllText(Path.Combine(_src, "slow.txt"), "");
        FirmwareBuilder late = Builder(minutes: 0);
        FirmwareInputs inputs = late.Take("esp32", Screens);

        BuildOutcome outcome = await late.Build(Of(inputs), CancellationToken.None);

        Assert.False(outcome.Ok);
        Assert.StartsWith("It took longer than", outcome.Error);
        Assert.Null(late.Kept(inputs.Key));

        using CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        FirmwareBuilder builder = Builder();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => builder.Build(Of(inputs), stop.Token));
        Assert.Null(builder.Kept(inputs.Key));
    }

    [Fact]
    public async Task A_build_is_refused_without_its_inputs_and_for_a_chip_it_does_not_know()
    {
        FirmwareBuilder builder = Builder();
        FirmwareInputs inputs = builder.Take("esp32", Screens);

        BuildOutcome partner = await builder.Build(Of(inputs, "atmega328p"), CancellationToken.None);
        BuildOutcome wrong = await builder.Build(Of(inputs, "esp32 & del"), CancellationToken.None);
        BuildOutcome unknown = await builder.Build(Of(inputs with { Key = new string('0', 64) }), CancellationToken.None);

        Assert.Equal("OWLOS does not run on that chip.", partner.Error);
        Assert.Equal("OWLOS does not run on that chip.", wrong.Error);
        Assert.Equal("Its screens are not kept any more: build it again.", unknown.Error);
    }

    [Fact]
    public async Task A_deleted_account_s_builds_take_their_logs_and_the_firmware_and_screens_of_their_keys_with_them()
    {
        FirmwareBuilder builder = Builder();
        FirmwareInputs mine = builder.Take("esp32", Screens);
        FirmwareInputs theirs = builder.Take("esp32", Screens + "/* another's */\n");
        FirmwareBuild build = Of(mine);
        FirmwareBuild other = Of(theirs);
        Assert.True((await builder.Build(build, CancellationToken.None)).Ok);
        Assert.True((await builder.Build(other, CancellationToken.None)).Ok);
        string work = Path.Combine(_root, "work");

        int gone = builder.Wipe([build.Id], [mine.Key]);

        Assert.Equal(3, gone);
        Assert.False(Directory.Exists(Path.Combine(work, "builds", mine.Key)));
        Assert.False(File.Exists(Path.Combine(work, "inputs", mine.Key + ".h")));
        Assert.Equal("", builder.Log(build.Id, 0, 1000).Text);
        Assert.NotNull(builder.Kept(theirs.Key));                                  // another's stay
        Assert.True(File.Exists(Path.Combine(work, "inputs", theirs.Key + ".h")));
        Assert.NotEqual("", builder.Log(other.Id, 0, 1000).Text);
        Assert.Equal(0, builder.Wipe([build.Id], [mine.Key, "not a key"]));
    }

    [Fact]
    public void A_waiting_build_s_inputs_are_taken_again_from_the_sources_as_they_are_now()
    {
        FirmwareBuilder builder = Builder();
        FirmwareInputs asked = builder.Take("esp32", Screens);
        FirmwareBuild waiting = Of(asked);
        Assert.Equal(asked.Key, builder.Again(waiting)!.Key);                     // nothing changed

        File.WriteAllText(Path.Combine(_src, "main", "main.c"), "int main(void) { return 2; } /* changed while it waited */\n");
        File.WriteAllText(Path.Combine(_src, "components", "owl_proto", "include", "owl_version.h"), "#pragma once\n#define OWLOS_VERSION \"0.2.0\"\n");
        FirmwareInputs now = builder.Again(waiting)!;

        Assert.NotEqual(asked.Key, now.Key);
        Assert.Equal(builder.Take("esp32", Screens).Key, now.Key);               // its screens, the sources as they are now
        Assert.StartsWith("0.2.0+", now.Version);
        Assert.Null(builder.Again(Of(asked with { Key = new string('0', 64) })));  // its screens are not kept
    }

    [Fact]
    public void A_server_that_cannot_build_says_what_it_lacks()
    {
        Assert.Contains("Firmware:Sources", Builder(sources: "").Unable());
        Assert.Contains("Firmware:Idf", Builder(idf: Path.Combine(_root, "no-idf")).Unable());
        File.Delete(Path.Combine(_src, FirmwareBuilder.Script));
        Assert.Contains("no " + FirmwareBuilder.Script, Builder().Unable());
    }

    [Fact]
    public void The_key_follows_every_input_and_nothing_else()
    {
        string key = FirmwareSources.Key("aa", "esp32", "5.5.0", Screens);

        Assert.Equal(FirmwareBuild.KeyLength, key.Length);
        Assert.True(FirmwareBuilder.IsKey(key));
        Assert.Equal(key, FirmwareSources.Key("aa", "esp32", "5.5.0", Screens));
        Assert.NotEqual(key, FirmwareSources.Key("ab", "esp32", "5.5.0", Screens));
        Assert.NotEqual(key, FirmwareSources.Key("aa", "esp32s3", "5.5.0", Screens));
        Assert.NotEqual(key, FirmwareSources.Key("aa", "esp32", "5.5.1", Screens));
        Assert.NotEqual(key, FirmwareSources.Key("aa", "esp32", "5.5.0", Screens + " "));
    }

    [Fact]
    public void The_sources_digest_reads_what_an_esp_idf_build_reads()
    {
        FirmwareSources sources = new FirmwareSources();
        Directory.CreateDirectory(Path.Combine(_src, "pc"));
        File.WriteAllText(Path.Combine(_src, "pc", "main.c"), "/* the PC's own */\n");
        File.WriteAllText(Path.Combine(_src, "main", "README.md"), "# main\n");
        string first = sources.Digest(_src);

        File.WriteAllText(Path.Combine(_src, "pc", "main.c"), "/* the PC's own, changed */\n");
        File.WriteAllText(Path.Combine(_src, "main", "README.md"), "# main, said again\n");
        Assert.Equal(first, sources.Digest(_src));
        Assert.Equal(first, new FirmwareSources().Digest(_src));   // the same files, whoever reads them

        File.WriteAllText(Path.Combine(_src, "main", "main.c"), "int main(void) { return 1; } /* changed */\n");
        string second = sources.Digest(_src);
        Assert.NotEqual(first, second);

        Directory.CreateDirectory(Path.Combine(_src, "components", "owl_new"));
        File.WriteAllText(Path.Combine(_src, "components", "owl_new", "new.c"), "/* new */\n");
        Assert.NotEqual(second, sources.Digest(_src));
        Assert.Equal(["BUILD.BAT", "CMakeLists.txt", "build.sh", "components/owl_new/new.c", "components/owl_proto/include/owl_version.h", "main/main.c"],
                     FirmwareSources.Files(_src));
        Assert.Equal("0.1.0", FirmwareSources.OwlosVersion(_src));
        Assert.Equal("5.5.0", FirmwareSources.IdfVersion(_idf));
    }

    [Fact]
    public void The_log_names_none_of_the_servers_folders()
    {
        string home = Path.Combine(_root, "home");
        string idf = Path.Combine(home, "esp", "v5.5", "esp-idf");
        LogScrub scrub = new LogScrub([(idf, "<esp-idf>"), (home, "<home>"), ("", "<nothing>"), ("..\\server\\data\\fw", "<work>")]);

        string line = scrub.Line($"{idf}\\components\\a.c and {idf.Replace('\\', '/')}/b.c in {home}\\x, {home.ToUpperInvariant()}\\y");
        string relative = scrub.Line("write_flash 0x1000 ..\\server\\data\\fw\\esp32\\build\\bootloader.bin, ../server/data/fw/owlos.bin");

        Assert.Equal(OperatingSystem.IsWindows()
            ? "<esp-idf>\\components\\a.c and <esp-idf>/b.c in <home>\\x, <home>\\y"
            : $"<esp-idf>\\components\\a.c and <esp-idf>/b.c in <home>\\x, {home.ToUpperInvariant()}\\y", line);
        Assert.Equal("write_flash 0x1000 <work>\\esp32\\build\\bootloader.bin, <work>/owlos.bin", relative);
    }

    [Fact]
    public void A_log_is_read_in_whole_lines_and_cut_once_when_it_is_too_long()
    {
        FirmwareBuilder builder = Builder();
        Guid id = Guid.NewGuid();
        builder.Say(id, "first line");
        builder.Say(id, "second line\r");

        BuildLogPart one = builder.Log(id, 0, 15);
        BuildLogPart rest = builder.Log(id, one.Next, 1000);
        BuildLogPart none = builder.Log(id, rest.Next, 1000);

        Assert.Equal(("first line\n", 11L), (one.Text, one.Next));
        Assert.Equal("second line\n", rest.Text);
        Assert.Equal(("", rest.Next), (none.Text, none.Next));
        Assert.Equal(("", 0L), (builder.Log(Guid.NewGuid(), 0, 1000).Text, builder.Log(Guid.NewGuid(), 0, 1000).Next));

        builder.Say(id, new string('x', FirmwareBuilder.MaxLine + 50));
        string all = builder.Log(id, 0, 1 << 20).Text;
        Assert.EndsWith(new string('x', FirmwareBuilder.MaxLine) + " (the rest of the line is cut)\n", all);

        string line = new string('y', FirmwareBuilder.MaxLine - 1);
        for (int i = 0; i < FirmwareBuilder.MaxLog / FirmwareBuilder.MaxLine + 10; i++)
        {
            builder.Say(id, line);
        }

        string file = Path.Combine(_root, "work", "logs", id.ToString("n") + ".txt");
        long size = new FileInfo(file).Length;
        Assert.InRange(size, FirmwareBuilder.MaxLog, FirmwareBuilder.MaxLog + FirmwareBuilder.MaxLine + 100);
        string text = File.ReadAllText(file, Encoding.UTF8);
        Assert.EndsWith("(the rest of the log is cut: it is too long)\n", text);
        Assert.Equal(text.IndexOf("(the rest of the log", StringComparison.Ordinal), text.LastIndexOf("(the rest of the log", StringComparison.Ordinal));
    }

    [Fact]
    public void A_log_that_cannot_be_written_loses_its_line_and_throws_nothing()
    {
        FirmwareBuilder builder = Builder();
        string work = Path.Combine(_root, "work");
        Directory.CreateDirectory(work);
        // a file where the logs' folder goes: nothing can be written there, as on a full disk
        File.WriteAllText(Path.Combine(work, "logs"), "not a folder");
        Guid id = Guid.NewGuid();
        builder.Say(id, "a line");
        builder.Say(id, "and another");
        Assert.Equal("", builder.Log(id, 0, 1000).Text);
    }

    [Fact]
    public void Old_builds_their_screens_and_logs_go_and_the_kept_and_the_fresh_stay()
    {
        FirmwareBuilder builder = Builder();
        string work = Path.Combine(_root, "work");
        string oldKey = new string('a', FirmwareBuild.KeyLength);
        string keptKey = new string('b', FirmwareBuild.KeyLength);
        string freshKey = new string('c', FirmwareBuild.KeyLength);
        DateTime old = DateTime.UtcNow.AddDays(-40);
        Directory.CreateDirectory(Path.Combine(work, "inputs"));
        foreach (string key in new[] { oldKey, keptKey, freshKey })
        {
            string dir = Path.Combine(work, "builds", key);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "manifest.json"), "{}");
            string screens = Path.Combine(work, "inputs", key + ".h");
            File.WriteAllText(screens, Screens);
            if (key != freshKey)
            {
                Directory.SetLastWriteTimeUtc(dir, old);
                File.SetLastWriteTimeUtc(screens, old);
            }
        }

        string part = Path.Combine(work, "builds", oldKey + ".part");        // left by a build the server's stop cut short
        Directory.CreateDirectory(part);
        Directory.SetLastWriteTimeUtc(part, old);
        Guid oldLog = Guid.NewGuid();
        Guid freshLog = Guid.NewGuid();
        builder.Say(oldLog, "an old build");
        builder.Say(freshLog, "a fresh one");
        File.SetLastWriteTimeUtc(Path.Combine(work, "logs", oldLog.ToString("n") + ".txt"), old);

        int gone = builder.Forget(new HashSet<string> { keptKey }, DateTimeOffset.UtcNow.AddDays(-30));
        Assert.Equal(4, gone);                                                // the old build, what its stopped build left, its screens, the old log
        Assert.False(Directory.Exists(Path.Combine(work, "builds", oldKey)));
        Assert.False(Directory.Exists(part));
        Assert.False(File.Exists(Path.Combine(work, "inputs", oldKey + ".h")));
        Assert.Equal("", builder.Log(oldLog, 0, 1000).Text);
        Assert.True(Directory.Exists(Path.Combine(work, "builds", keptKey)));
        Assert.True(File.Exists(Path.Combine(work, "inputs", keptKey + ".h")));
        Assert.True(Directory.Exists(Path.Combine(work, "builds", freshKey)));
        Assert.Contains("a fresh one", builder.Log(freshLog, 0, 1000).Text);
        Assert.Equal(0, builder.Forget(new HashSet<string> { keptKey }, DateTimeOffset.UtcNow.AddDays(-30)));      // the next hour: nothing more
    }
}
