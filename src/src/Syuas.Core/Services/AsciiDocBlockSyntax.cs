using System.Text.RegularExpressions;

namespace Syuas.Core.Services;

internal static class AsciiDocBlockSyntax
{
    private static readonly Regex Fence = new(@"\A(?<delimiter>`{3,}|~{3,})(?<info>.*)\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static Block? ReadBlock(string text)
    {
        var trimmed = text.TrimEnd();
        var fence = Fence.Match(trimmed);
        if (fence.Success) return new(fence.Groups["delimiter"].Value, false, true);
        if (trimmed == "--") return new(trimmed, true);
        if (trimmed.Length >= 4 && trimmed.All(c => c == trimmed[0]) && "-./+=_*".Contains(trimmed[0]))
            return new(trimmed, "=_*".Contains(trimmed[0]));
        if (trimmed.Length >= 4 && "|!,;:".Contains(trimmed[0]) && trimmed[1..].All(c => c == '='))
            return new(trimmed, false);
        return null;
    }
    internal sealed record Block(string Delimiter, bool Compound, bool IsFence = false)
    {
        public bool Closes(string line)
        {
            var trimmed = line.TrimEnd();
            return IsFence ? trimmed.Length >= Delimiter.Length && trimmed.All(c => c == Delimiter[0]) : trimmed == Delimiter;
        }
    }
    internal sealed record Line(string Text, int Start, int End, int Next);
    internal static List<Line> ReadLines(string source)
    {
        var lines = new List<Line>();
        var start = 0;
        while (true)
        {
            var lf = source.IndexOf('\n', start);
            var end = lf < 0 ? source.Length : lf;
            if (end > start && source[end - 1] == '\r') end--;
            lines.Add(new(source[start..end], start, end, lf < 0 ? source.Length : lf + 1));
            if (lf < 0) break;
            start = lf + 1;
        }
        return lines;
    }
}
