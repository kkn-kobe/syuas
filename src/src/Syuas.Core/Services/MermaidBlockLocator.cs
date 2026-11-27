using System.Text.RegularExpressions;
using static Syuas.Core.Services.AsciiDocBlockSyntax;

namespace Syuas.Core.Services;

internal enum MermaidBodyKind { Flowchart, Sequence }

internal sealed record MermaidBody(MermaidBodyKind Kind, int InsertionOffset, string Text, string NewLine, string Indent);

internal static class MermaidBlockLocator
{
    private static readonly Regex FlowchartHeader = new(@"\A(?:flowchart|graph)(?:\s|;|\z)", RegexOptions.CultureInvariant);

    internal static MermaidBody? Locate(string source, int selectionStart, int selectionLength)
    {
        if (!source.Contains("[mermaid]", StringComparison.Ordinal)) return null;

        Block? active = null;
        var openingIndex = -1;
        var mermaid = false;
        var literalParagraph = false;
        var lines = ReadLines(source);
        for (var i = 0; i < lines.Count && (active is not null || lines[i].Start <= selectionStart); i++)
        {
            var line = lines[i];
            if (active is not null)
            {
                // An apparent second Mermaid opening makes a missing closing fence ambiguous.
                if (!active.Closes(line.Text)) continue;
                if (mermaid && lines[i - 1].Text.TrimEnd() != "[mermaid]" &&
                    selectionStart >= lines[openingIndex].Next && selectionStart + selectionLength <= line.Start)
                    return ReadBody(source, lines, openingIndex, i);
                active = null;
                continue;
            }

            if (literalParagraph)
            {
                literalParagraph = !string.IsNullOrWhiteSpace(line.Text);
                continue;
            }
            if (line.Text.Length > 0 && char.IsWhiteSpace(line.Text[0]))
            {
                literalParagraph = !string.IsNullOrWhiteSpace(line.Text);
                continue;
            }
            active = ReadBlock(line.Text);
            if (active is null) continue;
            openingIndex = i;
            mermaid = active.Delimiter[0] == '-' && active.Delimiter.Length >= 4 &&
                i > 0 && lines[i - 1].Text.TrimEnd() == "[mermaid]";
        }
        return null;
    }

    private static MermaidBody? ReadBody(string source, IReadOnlyList<Line> lines, int opening, int closing)
    {
        var header = opening + 1;
        while (header < closing && IsBlankOrComment(lines[header].Text)) header++;
        if (header == closing) return null;
        var declaration = lines[header].Text.Trim();
        var kind = FlowchartHeader.IsMatch(declaration) ? MermaidBodyKind.Flowchart :
            declaration.TrimEnd(';').TrimEnd() == "sequenceDiagram" ? MermaidBodyKind.Sequence : (MermaidBodyKind?)null;
        if (kind is null) return null;

        var indent = "    ";
        for (var i = header + 1; i < closing; i++)
        {
            var statement = lines[i].Text;
            if (IsBlankOrComment(statement)) continue;
            indent = statement[..(statement.Length - statement.TrimStart(' ', '\t').Length)];
            break;
        }
        var end = lines[closing].Start;
        var newline = source[end - 2] == '\r' ? "\r\n" : "\n";
        return new(kind.Value, end, source[lines[opening].Next..end], newline, indent);
    }

    private static bool IsBlankOrComment(string line) =>
        string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith("%%", StringComparison.Ordinal);
}
