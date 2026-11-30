using System.Windows;

namespace Syuas.App.Views;

public partial class HtmlExportIssuesDialog : Window
{
    public HtmlExportIssuesDialog(IEnumerable<string> issues)
    {
        InitializeComponent();
        IssueList.Text = string.Join("\r\n\r\n", issues.Select(issue => "• " + issue));
    }
}
