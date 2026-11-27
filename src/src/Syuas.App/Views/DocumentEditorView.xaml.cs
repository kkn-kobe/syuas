using System.Windows;
using System.Windows.Controls;
using Syuas.App.Adapters;
using Syuas.App.Highlighting;
using Syuas.Core.ViewModels;

namespace Syuas.App.Views;

// A view lives for the entire tab lifetime, including while it is hidden.
public partial class DocumentEditorView : UserControl, IDisposable
{
    private double horizontalOffset, verticalOffset;
    public AvalonEditAdapter Adapter { get; }
    public DocumentEditorView()
    {
        InitializeComponent();
        Editor.SyntaxHighlighting = AsciiDocHighlighting.Load();
        Editor.Options.IndentationSize = 4;
        Editor.Options.ConvertTabsToSpaces = false;
        Adapter = new(Editor);
    }
    private void OnEditorMenuOpened(object sender, RoutedEventArgs e)
    {
        MermaidPartsMenu.Items.Clear();
        if (!Editor.IsReadOnly && Editor.DataContext is DocumentTabViewModel { Assistance: { } assistance })
        {
            foreach (var part in assistance.GetMermaidParts())
                MermaidPartsMenu.Items.Add(new MenuItem { Header = part.Label, Command = assistance.InsertCommand, CommandParameter = part.Kind });
        }
        MermaidPartsMenu.Visibility = MermaidPartsMenu.HasItems ? Visibility.Visible : Visibility.Collapsed;
    }

    public void HideEditor()
    {
        horizontalOffset = Editor.HorizontalOffset;
        verticalOffset = Editor.VerticalOffset;
        Visibility = System.Windows.Visibility.Collapsed;
    }
    public void RestoreViewport()
    {
        Editor.Focus();
        Editor.ScrollToHorizontalOffset(horizontalOffset);
        Editor.ScrollToVerticalOffset(verticalOffset);
    }
    public void Dispose() => Adapter.Dispose();
}
