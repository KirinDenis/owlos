namespace Owlos.Infrastructure;

/// <summary>
/// A build's log as its person reads it: the server's own folders - where the sources, ESP-IDF, its tools
/// and the builds are, and the home folder - become short words, so a log says nothing of the machine.
/// Both kinds of slash, and on Windows any case. A folder may be given as a path relative to another too
/// ("..\\data\\firmware"), as a tool prints it: it is taken as it is written.
/// </summary>
public sealed class LogScrub
{
    private readonly List<(string From, string To)> _pairs = new List<(string From, string To)>();
    private readonly StringComparison _case = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Each folder and its word; a folder inside another is said by its own word.</summary>
    public LogScrub(IEnumerable<(string Folder, string Word)> folders)
    {
        foreach ((string folder, string word) in folders)
        {
            if (folder.Length == 0)
            {
                continue;
            }

            string full = (Path.IsPathRooted(folder) ? Path.GetFullPath(folder) : folder).TrimEnd('\\', '/');
            if (full.Length < 3)
            {
                continue;
            }

            _pairs.Add((full.Replace('/', '\\'), word));
            _pairs.Add((full.Replace('\\', '/'), word));
        }

        _pairs.Sort((a, b) => b.From.Length.CompareTo(a.From.Length));
    }

    public string Line(string line)
    {
        foreach ((string from, string to) in _pairs)
        {
            if (line.Contains(from, _case))
            {
                line = line.Replace(from, to, _case);
            }
        }

        return line;
    }
}
