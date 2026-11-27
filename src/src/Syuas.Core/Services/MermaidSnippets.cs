using System.Text.RegularExpressions;
using Syuas.Core.Models;

namespace Syuas.Core.Services;

internal static class MermaidSnippets
{
    private const string ParticipantIdPattern = "[A-Za-z_][A-Za-z0-9_]*";
    private static readonly Regex ParticipantDeclaration = new(
        $@"\A(?:participant|actor)[ \t]+(?<id>{ParticipantIdPattern})(?:[ \t]+as[ \t]+(?<alias>(?:#[A-Za-z0-9]+;|[^;])+?))?[ \t]*;?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private sealed record Template(string Name, string Source, string FirstLabel);

    private static readonly Template[] Templates =
    [
        new("フローチャート", "flowchart LR\n    A[開始] --> B[処理]\n    B --> C[終了]", "開始"),
        new("シーケンス図", "sequenceDiagram\n    participant U as 利用者\n    participant S as システム\n    U->>S: リクエスト\n    S-->>U: 応答", "利用者"),
        new("クラス図", "classDiagram\n    class Document[\"文書\"]\n    class Page[\"ページ\"]\n    Document --> Page", "文書"),
        new("状態遷移図", "stateDiagram-v2\n    state \"編集中\" as Editing\n    state \"保存済み\" as Saved\n    [*] --> Editing\n    Editing --> Saved : 保存\n    Saved --> [*]", "編集中"),
    ];

    internal static string[] TemplateNames() => Templates.Select(template => template.Name).ToArray();

    internal static IReadOnlyList<MermaidEndpoint> FindParticipants(string source)
    {
        // Read simple, standalone declarations. Message text and comment lines are not candidates.
        var participants = source.Split('\n')
            .Select(line => ParticipantDeclaration.Match(line.Trim()))
            .Where(match => match.Success)
            .Select(match => new MermaidEndpoint(match.Groups["id"].Value, match.Groups["alias"].Value.Trim()));
        return PreferredLabels(participants);
    }

    internal static MermaidEndpoint[] PreferredLabels(IEnumerable<MermaidEndpoint> endpoints) => endpoints
        .GroupBy(endpoint => endpoint.Id, StringComparer.Ordinal)
        .Select(group => group.LastOrDefault(endpoint => endpoint.Label.Length > 0) ?? group.First())
        .ToArray();

    internal static InsertionSnippet CreateDiagram(string name, string title, string newLine)
    {
        var template = Templates.SingleOrDefault(template => template.Name == name)
            ?? throw new ArgumentException("図の種類を選択してください。");
        title = AsciiDocSyntax.SingleLine(title.Trim(), "タイトル");
        if (title.StartsWith('.')) throw new ArgumentException("タイトルはピリオド以外の文字で始めてください。");
        var header = title.Length == 0 ? "[mermaid]" : "." + title + newLine + "[mermaid]";
        var prefix = header + newLine + "----" + newLine;
        var body = AsciiDocSyntax.Normalize(template.Source, newLine);
        return new(prefix + body + newLine + "----",
            prefix.Length + body.IndexOf(template.FirstLabel, StringComparison.Ordinal), true)
        { SelectionLength = template.FirstLabel.Length };
    }

    internal static InsertionSnippet CreatePart(AssistanceKind part, MermaidBody body)
    {
        var ids = Regex.Matches(body.Text, @"[A-Za-z_][A-Za-z0-9_]*").Select(match => match.Value).ToArray();
        string NewId(string basis) => DocumentStructureParser.UniqueId(basis, ids);

        var (lines, label) = part switch
        {
            AssistanceKind.MermaidProcess => (new[] { $"{NewId("Process")}[処理]" }, "処理"),
            AssistanceKind.MermaidDecision => (new[]
            {
                $"{NewId("Decision")}{{条件}}",
                $"{NewId("Decision")} -->|はい| {NewId("Yes")}[はいの場合]",
                $"{NewId("Decision")} -->|いいえ| {NewId("No")}[いいえの場合]"
            }, "条件"),
            AssistanceKind.MermaidParticipant => (new[] { $"participant {NewId("Participant")} as 参加者" }, "参加者"),
            _ => throw new ArgumentOutOfRangeException(nameof(part))
        };
        var text = string.Concat(lines.Select(line => body.Indent + line + body.NewLine));
        return new(text, text.IndexOf(label, StringComparison.Ordinal)) { SelectionLength = label.Length };
    }

    internal static InsertionSnippet CreateMessage(bool reply, string from, string to, string message, string newLine)
    {
        from = ParticipantId(from);
        to = ParticipantId(to);
        message = AsciiDocSyntax.SingleLine(message.Trim(), "本文");
        if (message.Length == 0) throw new ArgumentException("本文を入力してください。");
        var arrow = reply ? "-->>" : "->>";
        var escaped = Regex.Replace(message, "[#;%]", match => $"#{(int)match.Value[0]};");
        var text = $"{from}{arrow}{to}: {escaped}";
        return new(text + newLine, text.Length);
    }

    private static string ParticipantId(string id)
    {
        id = id.Trim();
        if (!Regex.IsMatch(id, $@"\A{ParticipantIdPattern}\z"))
            throw new ArgumentException("参加者IDは英字または _ で始め、英数字と _ を使ってください。");
        return id;
    }
}
