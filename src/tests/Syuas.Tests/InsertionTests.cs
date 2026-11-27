using ICSharpCode.AvalonEdit;
using Syuas.App.Adapters;
using Syuas.Core.Models;
using Syuas.Core.Services;
using Syuas.Core.ViewModels;

namespace Syuas.Tests;

public sealed class InsertionTests
{
    [Theory]
    [InlineData(AssistanceKind.Bold, "*text*")]
    [InlineData(AssistanceKind.Italic, "_text_")]
    [InlineData(AssistanceKind.Monospace, "`text`")]
    public void InlineSelectionIsOneUndo(AssistanceKind kind, string expected) => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load("text"); editor.Select(0, 4);
        var vm = new InputAssistanceViewModel(editor, () => null, new Dialogs());
        vm.Insert(kind);
        Assert.Equal(expected, editor.Text);
        editor.Undo();
        Assert.Equal("text", editor.Text);
        Assert.False(editor.IsModified);
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public void InlineFormattingWithinAWordUsesDoubleMarkers() => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load("abcdef"); editor.Select(2, 2);
        new InputAssistanceViewModel(editor, () => null, new Dialogs()).Insert(AssistanceKind.Bold);
        Assert.Equal("ab**cd**ef", editor.Text);
    });

    [Fact]
    public void EmptyFormatPlacesCaretBetweenMarkers() => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        new InputAssistanceViewModel(editor, () => null, new Dialogs()).Insert(AssistanceKind.Italic);
        Assert.Equal("__", editor.Text);
        Assert.Equal(1, editor.SelectionStart);
        Assert.Equal(0, editor.SelectionLength);
    });

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void ListsExpandToWholeLinesButExcludeNextUnselectedLine(string nl) => Sta.Run(() =>
    {
        var source = "Apple" + nl + "Banana" + nl + "Orange";
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load(source);
        editor.Select(2, 9 + nl.Length * 2);
        var vm = new InputAssistanceViewModel(editor, () => null, new Dialogs());
        vm.Insert(AssistanceKind.UnorderedList);
        Assert.Equal("* Apple" + nl + "* Banana" + nl + nl + "Orange", editor.Text);
        editor.Undo(); Assert.Equal(source, editor.Text); Assert.False(editor.CanUndo);
    });

    [Fact]
    public void HeadingAtCaretReplacesExistingLineAndRestoresWithUndo() => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load("== 構成\n\n本文"); editor.Select(4, 0);
        var dialogs = new Dialogs { Configure = form => form["Level"].Value = "2" };
        new InputAssistanceViewModel(editor, () => null, dialogs).Insert(AssistanceKind.Heading);
        Assert.Equal("=== 構成\n\n本文", editor.Text);
        editor.Undo(); Assert.Equal("== 構成\n\n本文", editor.Text);
    });

    [Fact]
    public void SourceBlockWrapsSelectionAndSeparatesSurroundingProse() => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load("beforeCodeafter"); editor.Select(6, 4);
        new InputAssistanceViewModel(editor, () => null, new Dialogs()).Insert(AssistanceKind.SourceBlock);
        var nl = Environment.NewLine;
        Assert.Equal($"before{nl}{nl}[source,csharp]{nl}----{nl}Code{nl}----{nl}{nl}after", editor.Text);
        Assert.Equal("Code", editor.Text.Substring(editor.SelectionStart, 4));
        editor.Undo(); Assert.Equal("beforeCodeafter", editor.Text); Assert.False(editor.CanUndo);
    });

    [Theory]
    [InlineData(AssistanceKind.ListingBlock, "----")]
    [InlineData(AssistanceKind.LiteralBlock, "....")]
    [InlineData(AssistanceKind.QuoteBlock, "____")]
    [InlineData(AssistanceKind.ExampleBlock, "====")]
    public void EmptyBlockPlacesCaretInside(AssistanceKind kind, string delimiter) => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        new InputAssistanceViewModel(editor, () => null, new Dialogs()).Insert(kind);
        Assert.Equal(delimiter + Environment.NewLine + Environment.NewLine + delimiter, editor.Text);
        Assert.Equal(delimiter.Length + Environment.NewLine.Length, editor.SelectionStart);
        editor.Undo(); Assert.Empty(editor.Text);
    });

    [Fact]
    public void CancelDoesNotModifyTextSelectionOrHistory() => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load("keep me"); editor.Select(2, 3);
        new InputAssistanceViewModel(editor, () => null, new Dialogs { Cancel = true }).Insert(AssistanceKind.Link);
        Assert.Equal("keep me", editor.Text);
        Assert.Equal(2, editor.SelectionStart); Assert.Equal(3, editor.SelectionLength);
        Assert.False(editor.IsModified); Assert.False(editor.CanUndo);
    });

    [Theory]
    [InlineData("フローチャート", "flowchart LR", "開始")]
    [InlineData("シーケンス図", "sequenceDiagram", "利用者")]
    [InlineData("クラス図", "classDiagram", "文書")]
    [InlineData("状態遷移図", "stateDiagram-v2", "編集中")]
    public void MermaidTemplateSeparatesProseAndSelectsFirstLabel(string name, string declaration, string firstLabel) => Sta.Run(() =>
    {
        const string source = "前の段落\r\n後の段落";
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load(source);
        editor.Select(source.IndexOf("後", StringComparison.Ordinal), 0);
        var dialogs = new Dialogs { Configure = form =>
        {
            form["Type"].Value = name;
            form["Title"].Value = "構成";
        } };
        new InputAssistanceViewModel(editor, () => null, dialogs).Insert(AssistanceKind.MermaidDiagram);
        Assert.StartsWith($"前の段落\r\n\r\n.構成\r\n[mermaid]\r\n----\r\n{declaration}\r\n", editor.Text);
        Assert.EndsWith("\r\n----\r\n\r\n後の段落", editor.Text);
        Assert.Equal(firstLabel, editor.Text.Substring(editor.SelectionStart, editor.SelectionLength));
        Assert.DoesNotContain('\n', editor.Text.Replace("\r\n", ""));
        editor.Undo();
        Assert.Equal(source, editor.Text);
        Assert.False(editor.CanUndo);
    });

    [Fact]
    public void MermaidPartsAppendWithinSelectedDiagramAndUseUnusedIds() => Sta.Run(() =>
    {
        const string source = "[mermaid]\n-----\n%% 概要\n graph LR\n\tDecision --> Yes\n-----\n\n[mermaid]\n----\nsequenceDiagram\n----";
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load(source);
        editor.Select(source.IndexOf("Decision", StringComparison.Ordinal) + 3, 4);
        var vm = new InputAssistanceViewModel(editor, () => null, new Dialogs());
        Assert.Equal(new[] { AssistanceKind.MermaidProcess, AssistanceKind.MermaidDecision, AssistanceKind.MermaidConnection },
            vm.GetMermaidParts().Select(part => part.Kind));
        vm.Insert(AssistanceKind.MermaidParticipant);
        Assert.Equal(source, editor.Text);
        vm.Insert(AssistanceKind.MermaidDecision);
        Assert.Equal(source.Replace("\tDecision --> Yes\n", "\tDecision --> Yes\n\tDecision_2{条件}\n\tDecision_2 -->|はい| Yes_2[はいの場合]\n\tDecision_2 -->|いいえ| No[いいえの場合]\n"), editor.Text);
        Assert.Equal("条件", editor.Text.Substring(editor.SelectionStart, editor.SelectionLength));
        editor.Undo();
        Assert.Equal(source, editor.Text);
        Assert.False(editor.CanUndo);
    });

    [Theory]
    [InlineData("[source,mermaid]\n----\nflowchart LR\n----")]
    [InlineData("////\n[mermaid]\n----\nflowchart LR\n----\n////")]
    [InlineData("[source,text]\n-----\n[mermaid]\n----\nflowchart LR\n----\n-----")]
    [InlineData("[mermaid]\n----\nflowchart LR")]
    [InlineData("[mermaid]\n----\nflowchart LR\n\n[mermaid]\n----\nsequenceDiagram\n----")]
    public void MermaidPartsAreUnavailableOutsideACompleteDiagram(string source) => Sta.Run(() =>
    {
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load(source);
        editor.Select(source.IndexOf("flowchart", StringComparison.Ordinal), 0);
        var vm = new InputAssistanceViewModel(editor, () => null, new Dialogs());
        Assert.Empty(vm.GetMermaidParts());
        vm.Insert(AssistanceKind.MermaidProcess);
        Assert.Equal(source, editor.Text);
    });

    [Fact]
    public void MermaidReplyOffersOnlyParticipantsInTheCurrentDiagramAndInsertsTheirIds() => Sta.Run(() =>
    {
        const string source = """
            [mermaid]
            ----
            sequenceDiagram
              participant Outside as 別の図
            ----

            [mermaid]
            ----
            sequenceDiagram
              %% participant Ignored
              participant U
              actor U as 利用者
              participant S as SYUAS;
              participant DB
              U->>S: participant InMessage
            ----
            """;
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load(source);
        editor.Select(source.IndexOf("actor U", StringComparison.Ordinal), 0);
        var dialogs = new Dialogs { Configure = form =>
        {
            Assert.Equal(new[] { "利用者 (U)", "SYUAS (S)", "DB" }, form["From"].Choices);
            Assert.Equal(form["From"].Choices, form["To"].Choices);
            form["From"].Value = "SYUAS (S)";
            form["To"].Value = "利用者 (U)";
            Assert.Null(form.Snippet);
            form["Text"].Value = "完了;番号#1";
        } };
        var vm = new InputAssistanceViewModel(editor, () => null, dialogs);
        Assert.Contains(vm.GetMermaidParts(), part => part.Kind == AssistanceKind.MermaidReply);
        vm.Insert(AssistanceKind.MermaidReply);
        Assert.EndsWith("""
              S-->>U: 完了#59;番号#35;1
            ----
            """, editor.Text);
        editor.Undo();
        Assert.Equal(source, editor.Text);
    });

    [Fact]
    public void MermaidMessageAcceptsTypedIdsWhenThereAreNoDeclarations() => Sta.Run(() =>
    {
        const string source = "[mermaid]\n----\nsequenceDiagram\n    U->>S: 確認\n----";
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load(source);
        editor.Select(source.IndexOf("U->>", StringComparison.Ordinal), 0);
        var dialogs = new Dialogs { Configure = form =>
        {
            Assert.True(form["From"].IsText);
            Assert.True(form["To"].IsText);
            form["From"].Value = "U";
            form["To"].Value = "S";
            form["Text"].Value = "もう一度確認";
        } };
        new InputAssistanceViewModel(editor, () => null, dialogs).Insert(AssistanceKind.MermaidMessage);
        Assert.EndsWith("    U->>S: もう一度確認\n----", editor.Text);
    });

    [Fact]
    public void MermaidConnectionUsesNodesFromTheActiveFlowchartAndIsOneUndo() => Sta.Run(() =>
    {
        const string source = "[mermaid]\r\n----\r\nflowchart LR\r\nOther[別の図]\r\n----\r\n\r\n" +
            "[mermaid]\r\n----\r\n%% Comment[除外]\r\nflowchart LR\r\n" +
            "  A[開始]-->B(\"処理 (一次)\") -->|\"Fake[矢印のラベル]\"| C\r\n" +
            "  C[終了]\r\n  subgraph Group[まとまり]\r\n    D{条件};\r\n  end\r\n----";
        using var editor = new AvalonEditAdapter(new TextEditor());
        editor.Load(source);
        editor.Select(source.IndexOf("A[開始]", StringComparison.Ordinal), 0);
        var dialogs = new Dialogs { Configure = form =>
        {
            Assert.Equal(new[] { "開始 (A)", "処理 (一次) (B)", "終了 (C)", "条件 (D)" }, form["From"].Choices);
            Assert.Equal(form["From"].Choices, form["To"].Choices);
            form["From"].Value = "処理 (一次) (B)";
            form["To"].Value = "条件 (D)";
            form["Text"].Value = "#1;";
            Assert.False(form.InsertCommand.CanExecute(null));
            form["Text"].Value = "確認後";
        } };
        var vm = new InputAssistanceViewModel(editor, () => null, dialogs);
        vm.Insert(AssistanceKind.MermaidConnection);
        Assert.Equal(source.Insert(source.LastIndexOf("----", StringComparison.Ordinal), "  B -->|確認後| D\r\n"), editor.Text);
        editor.Undo();
        Assert.Equal(source, editor.Text);
        Assert.False(editor.CanUndo);
    });

    internal sealed class Dialogs : IInputAssistanceDialogs
    {
        public bool Cancel { get; init; }
        public Action<InputFormViewModel>? Configure { get; init; }
        public InsertionSnippet? Show(AssistanceKind kind, InsertionContext context)
        {
            if (Cancel) return null;
            var form = new InputFormViewModel(kind, context);
            Configure?.Invoke(form);
            return form.Snippet;
        }
    }
}
