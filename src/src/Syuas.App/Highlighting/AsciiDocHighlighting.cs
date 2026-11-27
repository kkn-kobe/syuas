using System.Text.RegularExpressions;
using System.Xml;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;
using ICSharpCode.AvalonEdit.Rendering;

namespace Syuas.App.Highlighting;

public static class AsciiDocHighlighting
{
    internal static void Apply(TextEditor editor) =>
        editor.TextArea.TextView.LineTransformers.Add(new AsciiDocColorizer());

    public static IHighlightingDefinition Load()
    {
        using var stream = typeof(AsciiDocHighlighting).Assembly.GetManifestResourceStream("Syuas.App.Highlighting.AsciiDoc.xshd")
            ?? throw new InvalidOperationException("AsciiDoc highlight resource is missing.");
        using var reader = XmlReader.Create(stream);
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    private sealed class AsciiDocColorizer : HighlightingColorizer
    {
        private readonly HashSet<(char Symbol, int Length)> fences = [];
        private IHighlightingDefinition? definition;
        private DocumentHighlighter? highlighter;

        protected override IHighlighter CreateHighlighter(TextView textView, TextDocument document)
        {
            definition = Load();
            fences.Clear();
            AddFences(document, 1, document.LineCount);
            highlighter = new DocumentHighlighter(document, definition);
            document.Changed += OnDocumentChanged;
            return highlighter;
        }

        protected override void DeregisterServices(TextView textView)
        {
            if (highlighter?.Document is TextDocument document) document.Changed -= OnDocumentChanged;
            base.DeregisterServices(textView);
            highlighter = null;
            definition = null;
        }

        private void OnDocumentChanged(object? sender, DocumentChangeEventArgs e)
        {
            if (sender is not TextDocument document) return;
            var first = document.GetLineByOffset(e.Offset).LineNumber;
            var last = document.GetLineByOffset(e.Offset + e.InsertionLength).LineNumber;
            if (AddFences(document, first, last)) highlighter?.InvalidateHighlighting();
        }

        private bool AddFences(TextDocument document, int first, int last)
        {
            var changed = false;
            for (var line = document.GetLineByNumber(first); line is not null && line.LineNumber <= last; line = line.NextLine)
            {
                if (line.Length <= 4) continue;
                var symbol = document.GetCharAt(line.Offset);
                if (symbol is not ('-' or '.' or '/' or '+')) continue;
                var fence = document.GetText(line).AsSpan().TrimEnd(" \t");
                if (fence.Length <= 4 || fence.IndexOfAnyExcept(symbol) >= 0 || !fences.Add((symbol, fence.Length))) continue;
                AddFence(symbol, fence.Length);
                changed = true;
            }
            return changed;
        }

        private void AddFence(char symbol, int length)
        {
            // AvalonEdit matches one line at a time. Register an exact pair for
            // each fence length seen in this document so a shorter run cannot close it.
            var rules = definition!;
            var marker = $@"^{Regex.Escape(symbol.ToString())}{{{length}}}";
            var opening = new Regex(marker + @"[ \t]*$", RegexOptions.CultureInvariant);
            var closing = new Regex(marker + @"(?=[ \t]*$)", RegexOptions.CultureInvariant);
            var delimiter = rules.GetNamedColor("Delimiter");
            var comment = symbol == '/';
            rules.MainRuleSet.Spans.Add(new HighlightingSpan
            {
                StartExpression = opening, EndExpression = closing,
                StartColor = comment ? null : delimiter, EndColor = comment ? null : delimiter,
                SpanColor = rules.GetNamedColor(comment ? "Comment" : "Code"),
                SpanColorIncludesStart = comment, SpanColorIncludesEnd = comment
            });
            if (symbol != '-') return;
            rules.GetNamedRuleSet("MermaidOpening").Spans.Add(new HighlightingSpan
            {
                StartExpression = opening, EndExpression = closing,
                StartColor = delimiter, EndColor = delimiter, RuleSet = rules.GetNamedRuleSet("MermaidBody")
            });
        }
    }
}
