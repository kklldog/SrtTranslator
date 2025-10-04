using System.Text.RegularExpressions;

namespace SrtTranslater;

public record SrtBlock(int Index, TimeSpan Start, TimeSpan End, List<string> Lines)
{
    public string OriginalText => string.Join('\n', Lines);
}

public static class SrtParser
{
    private static readonly Regex TimeRegex = new(
        @"^(?<h>\d{2}):(?<m>\d{2}):(?<s>\d{2}),(?<ms>\d{3})\s+-->\s+(?<h2>\d{2}):(?<m2>\d{2}):(?<s2>\d{2}),(?<ms2>\d{3})",
        RegexOptions.Compiled);

    public static List<SrtBlock> Parse(string srtContent)
    {
        var lines = srtContent.Replace("\r", string.Empty).Split('\n');
        var blocks = new List<SrtBlock>();

        int i = 0;
        while (i < lines.Length)
        {
            // Skip empty lines
            while (i < lines.Length && string.IsNullOrWhiteSpace(lines[i])) i++;
            if (i >= lines.Length) break;

            if (!int.TryParse(lines[i].Trim(), out var index)) { i++; continue; }
            i++;
            if (i >= lines.Length) break;

            var match = TimeRegex.Match(lines[i]);
            if (!match.Success) { i++; continue; }
            var start = new TimeSpan(0,
                int.Parse(match.Groups["h"].Value),
                int.Parse(match.Groups["m"].Value),
                int.Parse(match.Groups["s"].Value),
                int.Parse(match.Groups["ms"].Value));
            var end = new TimeSpan(0,
                int.Parse(match.Groups["h2"].Value),
                int.Parse(match.Groups["m2"].Value),
                int.Parse(match.Groups["s2"].Value),
                int.Parse(match.Groups["ms2"].Value));
            i++;

            var textLines = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i]))
            {
                textLines.Add(lines[i]);
                i++;
            }

            blocks.Add(new SrtBlock(index, start, end, textLines));
        }

        return blocks;
    }

    public static string Rebuild(IEnumerable<(SrtBlock Original, string Translation)> pairs, double offsetSeconds = 0)
    {
        var offset = TimeSpan.FromSeconds(offsetSeconds);
        var sb = new System.Text.StringBuilder();
        foreach (var (block, zh) in pairs)
        {
            var start = block.Start + offset;
            var end = block.End + offset;
            if (start < TimeSpan.Zero) start = TimeSpan.Zero;
            if (end < TimeSpan.Zero) end = TimeSpan.Zero;
            sb.AppendLine(block.Index.ToString());
            sb.AppendLine($"{Format(start)} --> {Format(end)}");
            if (!string.IsNullOrWhiteSpace(zh))
            {
                sb.AppendLine(zh.Replace("\r", "").Replace("\n\n", "\n"));
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    private static string Format(TimeSpan ts)
        => $"{ts.Hours:00}:{ts.Minutes:00}:{ts.Seconds:00},{ts.Milliseconds:000}";
}
