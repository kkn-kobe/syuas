using System.Text.RegularExpressions;
using Syuas.Core.Models;

namespace Syuas.Core.Services;

internal static class MermaidFlowchart
{
    private const string IdPattern = "[A-Za-z0-9_]+(?:-[A-Za-z0-9_]+)*";
    private const string QuotedLabel = @"""[^""]*""";
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "end", "subgraph", "flowchart", "graph", "direction", "style", "linkStyle",
        "classDef", "class", "click", "_self", "_blank", "_parent", "_top"
    };
    private static readonly Regex Id = new($@"\A{IdPattern}\z", RegexOptions.CultureInvariant);
    private static readonly Regex Node = new(
        $$"""\G[ \t]*(?<id>{{IdPattern}})(?:[ \t]*(?:\[(?<label>{{QuotedLabel}}|[^\[\]"]*)\]|\{(?<label>{{QuotedLabel}}|[^{}"]*)\}|\((?<label>{{QuotedLabel}}|[^()"]*)\)))?""",
        RegexOptions.CultureInvariant);
    private static readonly Regex Arrow = new(
        $$"""\G[ \t]*-->[ \t]*(?:\|(?:{{QuotedLabel}}|[^|"]*)\|)?""",
        RegexOptions.CultureInvariant);
    private static readonly Regex SimpleLabel = new(@"\A[\p{L}\p{M}\p{N} ]+\z", RegexOptions.CultureInvariant);
    private static readonly Regex ReservedLabelSyntax = new(
        @"%%\s*\{|#\w+;|&[A-Za-z][A-Za-z0-9]*;", RegexOptions.CultureInvariant);

    internal static IReadOnlyList<MermaidEndpoint> FindNodes(string source)
    {
        var lines = source.Split('\n').Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("%%", StringComparison.Ordinal));
        return MermaidSnippets.PreferredLabels(lines.Skip(1).SelectMany(ReadChain));
    }

    // Accept complete lines consisting of basic nodes and normal arrows. Labels,
    // comments and other directives must not yield spurious candidate IDs.
    private static IReadOnlyList<MermaidEndpoint> ReadChain(string line)
    {
        line = line.TrimEnd(';').TrimEnd();
        var offset = 0;
        var nodes = new List<MermaidEndpoint>();
        while (true)
        {
            var node = Node.Match(line, offset);
            if (!node.Success || Keywords.Contains(node.Groups["id"].Value)) return [];
            var label = node.Groups["label"].Value.Trim('"').Trim();
            nodes.Add(new(node.Groups["id"].Value, label));
            offset = node.Index + node.Length;
            if (offset == line.Length) return nodes;

            var arrow = Arrow.Match(line, offset);
            if (!arrow.Success) return [];
            offset = arrow.Index + arrow.Length;
        }
    }

    internal static InsertionSnippet CreateConnection(string from, string to, string label, string newLine)
    {
        if (!IsNodeId(from) || !IsNodeId(to))
            throw new ArgumentException("接続元と接続先のノードを選ぶか、英数字・_・区切りの - を使ってノードIDを入力してください。");

        label = AsciiDocSyntax.SingleLine(label.Trim(), "矢印のラベル").Replace('\t', ' ');
        if (label.Contains('"') || label.Contains('<') || label.StartsWith('\x60') || ReservedLabelSyntax.IsMatch(label))
            throw new ArgumentException("矢印のラベルには半角の二重引用符、<、先頭のバッククォート、文字参照、Mermaidの設定指令を使えません。");
        var arrow = "-->";
        if (label.Length > 0)
        {
            if (!SimpleLabel.IsMatch(label))
                label = $"\"{label}\"";
            arrow += $"|{label}|";
        }
        var text = $"{from} {arrow} {to}";
        return new(text + newLine, text.Length);
    }

    private static bool IsNodeId(string value) => Id.IsMatch(value) && !Keywords.Contains(value);
}
