using System.Globalization;

namespace Owlos.FirmwarePack;

/// <summary>
/// A build's flash_args, as ESP-IDF writes it next to the binaries: the first line is esptool's flash
/// settings ("--flash_mode dio --flash_freq 40m --flash_size 4MB"), then a line for each file, its
/// address and its path ("0x1000 bootloader/bootloader.bin"). The addresses are only ever taken from it:
/// the bootloader's own differs by chip (0x1000 on the ESP32 and the S2, 0x0 on the others).
/// </summary>
public sealed class FlashArgs
{
    public string Mode { get; private init; } = "";
    public string Freq { get; private init; } = "";
    public string Size { get; private init; } = "";
    public IReadOnlyList<FlashPart> Parts { get; private init; } = [];

    /// <summary>The file's text; null with a reason when it is not one ESP-IDF wrote.</summary>
    public static FlashArgs? Parse(string text, out string? why)
    {
        string mode = "";
        string freq = "";
        string size = "";
        List<FlashPart> parts = new List<FlashPart>();
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("--", StringComparison.Ordinal))
            {
                string[] words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i + 1 < words.Length; i++)
                {
                    if (words[i] == "--flash_mode")
                    {
                        mode = words[i + 1];
                    }
                    else if (words[i] == "--flash_freq")
                    {
                        freq = words[i + 1];
                    }
                    else if (words[i] == "--flash_size")
                    {
                        size = words[i + 1];
                    }
                }

                continue;
            }

            int space = line.IndexOf(' ');
            string address = space > 0 ? line[..space] : line;
            string path = space > 0 ? line[(space + 1)..].Trim() : "";
            if (!address.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                || !long.TryParse(address[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long offset)
                || path.Length == 0)
            {
                why = $"not an address and a file: \"{line}\"";
                return null;
            }

            parts.Add(new FlashPart(offset, path.Replace('\\', '/')));
        }

        if (parts.Count == 0)
        {
            why = "no files in it";
            return null;
        }

        HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FlashPart p in parts)
        {
            if (!names.Add(System.IO.Path.GetFileName(p.Path)))
            {
                why = $"two files named {System.IO.Path.GetFileName(p.Path)}";
                return null;
            }
        }

        why = null;
        return new FlashArgs { Mode = mode, Freq = freq, Size = size, Parts = parts };
    }
}
