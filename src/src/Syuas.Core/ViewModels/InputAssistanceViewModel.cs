using Syuas.Core.Editor;
using Syuas.Core.Models;
using Syuas.Core.Services;

namespace Syuas.Core.ViewModels;

public interface IInputAssistanceDialogs
{
    InsertionSnippet? Show(AssistanceKind kind, InsertionContext context);
}

public sealed class InputAssistanceViewModel
{
    private static readonly (AssistanceKind Kind, string Label)[] FlowchartParts =
    [
        (AssistanceKind.MermaidProcess, "処理"),
        (AssistanceKind.MermaidDecision, "条件分岐"),
        (AssistanceKind.MermaidConnection, "接続…")
    ];
    private static readonly (AssistanceKind Kind, string Label)[] SequenceParts =
    [
        (AssistanceKind.MermaidParticipant, "参加者"),
        (AssistanceKind.MermaidMessage, "メッセージ…"),
        (AssistanceKind.MermaidReply, "応答…")
    ];
    private readonly IEditorAdapter editor;
    private readonly Func<string?> documentPath;
    private readonly IInputAssistanceDialogs dialogs;
    private readonly EditorInsertionService insertion;
    public InputAssistanceViewModel(IEditorAdapter editor, Func<string?> documentPath, IInputAssistanceDialogs dialogs)
    {
        this.editor = editor; this.documentPath = documentPath; this.dialogs = dialogs;
        insertion = new(editor);
        InsertCommand = new(parameter =>
        {
            if (Enum.TryParse<AssistanceKind>(parameter?.ToString(), out var kind) && Enum.IsDefined(kind)) Insert(kind);
        });
    }
    public RelayCommand InsertCommand { get; }
    public event EventHandler? FocusRequested;

    public void Insert(AssistanceKind kind)
    {
        if (kind is AssistanceKind.MermaidProcess or AssistanceKind.MermaidDecision or AssistanceKind.MermaidParticipant
            or AssistanceKind.MermaidMessage or AssistanceKind.MermaidReply or AssistanceKind.MermaidConnection)
        {
            InsertMermaidPart(kind);
            return;
        }
        var revision = editor.ContentRevision;
        var context = insertion.Capture(kind, documentPath());
        InsertionSnippet? snippet;
        if (kind is AssistanceKind.Bold or AssistanceKind.Italic or AssistanceKind.Monospace)
        {
            var format = kind switch { AssistanceKind.Bold => InlineFormat.Bold, AssistanceKind.Italic => InlineFormat.Italic, _ => InlineFormat.Monospace };
            var end = context.Start + context.Length;
            var unconstrained = context.Start > 0 && IsWord(editor.Text[context.Start - 1]) || end < editor.Text.Length && IsWord(editor.Text[end]);
            var leading = context.Text.Length - context.Text.TrimStart().Length;
            var body = context.Text.Trim();
            var trailing = context.Text.Length - leading - body.Length;
            var marker = AsciiDocTextGenerator.Marker(format, unconstrained);
            var text = context.Text[..leading] + AsciiDocTextGenerator.Format(body, format, unconstrained) + context.Text[(context.Text.Length - trailing)..];
            snippet = new(text, leading + marker.Length + body.Length);
        }
        else if (kind is AssistanceKind.UnorderedList or AssistanceKind.OrderedList or AssistanceKind.Checklist)
        {
            var listKind = kind switch { AssistanceKind.OrderedList => ListKind.Ordered, AssistanceKind.Checklist => ListKind.Checklist, _ => ListKind.Unordered };
            var text = AsciiDocTextGenerator.List(context.Text, listKind, context.NewLine);
            snippet = new(text, text.Length, true);
        }
        else if (kind is AssistanceKind.ListingBlock or AssistanceKind.LiteralBlock or AssistanceKind.QuoteBlock or AssistanceKind.ExampleBlock)
        {
            var blockKind = kind switch { AssistanceKind.LiteralBlock => BlockKind.Literal, AssistanceKind.QuoteBlock => BlockKind.Quote, AssistanceKind.ExampleBlock => BlockKind.Example, _ => BlockKind.Listing };
            var text = AsciiDocBlockGenerator.Generate(blockKind, context.Text, context.NewLine);
            snippet = new(text, InputFormViewModel.ContentStart(text, context.NewLine, false), true);
        }
        else snippet = dialogs.Show(kind, context);
        if (snippet is not null && revision == editor.ContentRevision) insertion.Apply(context, snippet);
        FocusRequested?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<(AssistanceKind Kind, string Label)> GetMermaidParts() => Parts(FindMermaidBody());

    private MermaidBody? FindMermaidBody() =>
        MermaidBlockLocator.Locate(editor.Text, editor.SelectionStart, editor.SelectionLength);

    private static IReadOnlyList<(AssistanceKind Kind, string Label)> Parts(MermaidBody? body) => body?.Kind switch
    {
        MermaidBodyKind.Flowchart => FlowchartParts,
        MermaidBodyKind.Sequence => SequenceParts,
        _ => []
    };

    private void InsertMermaidPart(AssistanceKind kind)
    {
        var body = FindMermaidBody();
        if (body is null || !Parts(body).Any(part => part.Kind == kind)) return;

        var revision = editor.ContentRevision;
        var context = new InsertionContext(body.InsertionOffset, 0, "", body.NewLine, documentPath());
        var endpoints = kind switch
        {
            AssistanceKind.MermaidMessage or AssistanceKind.MermaidReply => MermaidSnippets.FindParticipants(body.Text),
            AssistanceKind.MermaidConnection => MermaidFlowchart.FindNodes(body.Text),
            _ => null
        };
        var snippet = endpoints is not null
            ? dialogs.Show(kind, context with { MermaidEndpoints = endpoints })
            : MermaidSnippets.CreatePart(kind, body);
        if (snippet is not null && revision == editor.ContentRevision)
        {
            if (endpoints is not null)
                snippet = snippet with { Text = body.Indent + snippet.Text, CaretOffset = body.Indent.Length + snippet.CaretOffset };
            insertion.Apply(context, snippet);
        }
        FocusRequested?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsWord(char character) => char.IsLetterOrDigit(character) || character == '_';
}
