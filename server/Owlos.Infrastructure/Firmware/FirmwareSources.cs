using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Owlos.Infrastructure;

/// <summary>
/// What of the firmware's sources a build takes in, as one SHA-256 (FirmwareBuilder's key): the project's
/// own files at the top - CMakeLists.txt, partitions.csv, sdkconfig.defaults*, BUILD.BAT, build.sh - and
/// every file of main/ and components/ but their READMEs. Not the build folders, nor pc/ and twin/,
/// which an ESP-IDF build never reads. The digest is made again only when a file came, went, or changed its
/// size or its time.
/// </summary>
public sealed partial class FirmwareSources
{
    public static readonly string[] Top = ["CMakeLists.txt", "partitions.csv", "BUILD.BAT", "build.sh"];
    public static readonly string[] Folders = ["main", "components"];

    private readonly object _lock = new object();
    private string _stamp = "";
    private string _digest = "";

    /// <summary>The files, relative to the sources with '/' between folders, in ordinal order.</summary>
    public static List<string> Files(string root)
    {
        List<string> files = new List<string>();
        foreach (string name in Top)
        {
            if (File.Exists(Path.Combine(root, name)))
            {
                files.Add(name);
            }
        }

        foreach (string path in Directory.GetFiles(root, "sdkconfig.defaults*"))
        {
            files.Add(Path.GetFileName(path));
        }

        foreach (string folder in Folders)
        {
            string from = Path.Combine(root, folder);
            if (!Directory.Exists(from))
            {
                continue;
            }

            foreach (string path in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                if (!path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(Path.GetRelativePath(root, path).Replace('\\', '/'));
                }
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    /// <summary>The sources' SHA-256 in hex: each file's name, length and bytes.</summary>
    public string Digest(string root)
    {
        List<string> files = Files(root);
        StringBuilder stamp = new StringBuilder();
        foreach (string f in files)
        {
            FileInfo info = new FileInfo(Path.Combine(root, f));
            stamp.Append(f).Append('|').Append(info.Length.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        string now = stamp.ToString();
        lock (_lock)
        {
            if (now == _stamp)
            {
                return _digest;
            }
        }

        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (string f in files)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(root, f));
            hash.AppendData(Encoding.UTF8.GetBytes($"file {f} {bytes.Length.ToString(CultureInfo.InvariantCulture)}\n"));
            hash.AppendData(bytes);
            hash.AppendData("\n"u8);
        }

        string digest = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        lock (_lock)
        {
            _stamp = now;
            _digest = digest;
        }

        return digest;
    }

    /// <summary>
    /// The key of a build: the sources' digest, the chip, the ESP-IDF version and the screens' header - the
    /// same inputs, the same key (docs/ARCHITECTURE.md 11.4).
    /// </summary>
    public static string Key(string sources, string chip, string idfVersion, string screens)
    {
        string text = $"owlos firmware 1\nsources {sources}\nchip {chip}\nidf {idfVersion}\nscreens\n{screens}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }

    /// <summary>OWLOS's version as the sources say it (owl_version.h), or null.</summary>
    public static string? OwlosVersion(string root)
    {
        string file = Path.Combine(root, "components", "owl_proto", "include", "owl_version.h");
        if (!File.Exists(file))
        {
            return null;
        }

        Match m = VersionLine().Match(File.ReadAllText(file));
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>ESP-IDF's version as its tools/cmake/version.cmake says it ("5.5.0"), or null.</summary>
    public static string? IdfVersion(string idf)
    {
        string file = Path.Combine(idf, "tools", "cmake", "version.cmake");
        if (!File.Exists(file))
        {
            return null;
        }

        string text = File.ReadAllText(file);
        string[] parts = new string[3];
        string[] names = ["MAJOR", "MINOR", "PATCH"];
        for (int i = 0; i < 3; i++)
        {
            Match m = Regex.Match(text, $"set\\(IDF_VERSION_{names[i]} (\\d+)\\)");
            if (!m.Success)
            {
                return null;
            }

            parts[i] = m.Groups[1].Value;
        }

        return string.Join('.', parts);
    }

    [GeneratedRegex("#define OWLOS_VERSION \"([0-9A-Za-z.-]{1,24})\"")]
    private static partial Regex VersionLine();
}
