using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Syuas.Core.Services;
using Syuas.Core.Models;

namespace Syuas.App.Views;

public partial class HtmlPreviewControl : UserControl, IDisposable
{
    private const string AppHost = "app.syuas.local";
    private Task? initialization;
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private string? documentPath;
    private Action<int>? navigateSource;
    private ExportRequest? export;
    private bool previewInvalidated;
    private long version;
    private bool disposed;
    private readonly PreviewDataMode dataMode;
    private readonly string dataRoot;
    private PreviewDataSession? session;
    private CoreWebView2Environment? environment;
    private bool browserStarted;
    private readonly TaskCompletionSource browserExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string StatusText => Status.Text;
    public long RenderedVersion { get; private set; }
    private static readonly DependencyPropertyKey IsExportingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsExporting), typeof(bool), typeof(HtmlPreviewControl), new PropertyMetadata(false));
    public static readonly DependencyProperty IsExportingProperty = IsExportingPropertyKey.DependencyProperty;
    public bool IsExporting => (bool)GetValue(IsExportingProperty);
    internal sealed record ExportResult(string? Html, string[] Issues);
    private sealed record ExportRequest(string Id, string? Path)
    {
        public string Host => $"export-{Id}.document.syuas.local";
        public TaskCompletionSource<ExportResult> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    public HtmlPreviewControl() : this(PreviewDataMode.Keep,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SYUAS")) { }
    public HtmlPreviewControl(PreviewDataMode mode, string root)
    {
        dataMode = mode;
        dataRoot = root;
        InitializeComponent();
    }

    public void InvalidateDocument()
    {
        version++;
        documentPath = null;
        navigateSource = null;
        previewInvalidated = true;
        if (IsExporting)
            _ = HideInvalidatedPreviewAsync(version);
        else
            Browser.Visibility = Visibility.Hidden;
        Status.Text = "HTMLプレビューを更新しています…";
    }

    private async Task HideInvalidatedPreviewAsync(long requestVersion)
    {
        try { await PreparePreviewAsync(requestVersion); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!disposed && requestVersion == version && previewInvalidated)
                Browser.Visibility = Visibility.Hidden;
        }
    }

    private Task PreparePreviewAsync(long requestVersion) => Browser.ExecuteScriptAsync($"window.preparePreview({requestVersion});");

    public async Task RenderAsync(string source, string? path, Action<int>? onNavigateSource = null)
    {
        if (disposed || dataMode == PreviewDataMode.Disabled) return;
        var requestVersion = ++version;
        documentPath = path;
        navigateSource = onNavigateSource;
        Status.Text = "HTMLプレビューを更新しています…";
        try
        {
            initialization ??= InitializeBrowserAsync();
            await initialization;
            if (disposed || requestVersion != version) return;
            if (previewInvalidated)
            {
                // Hide the old document inside the page before exposing WebView2.
                // Mermaid needs a visible browser to measure SVG text and geometry.
                await PreparePreviewAsync(requestVersion);
                if (disposed || requestVersion != version) return;
                previewInvalidated = false;
                Browser.Visibility = Visibility.Visible;
            }
            var request = JsonSerializer.Serialize(new { source, version = requestVersion, saved = path is not null, canNavigateSource = onNavigateSource is not null,
                resourceBase = $"https://{requestVersion}.document.syuas.local" });
            await Browser.ExecuteScriptAsync($"window.renderPreview({request});");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            if (!disposed && requestVersion == version)
                Status.Text = "プレビューを表示できません。WebView2 Runtimeの導入状態を確認してください。\n" + e.Message;
        }
    }

    internal async Task<ExportResult> ExportAsync(string source, string? path, string title)
    {
        if (disposed || dataMode == PreviewDataMode.Disabled || export is not null)
            throw new InvalidOperationException("HTMLを書き出せる状態ではありません。");
        var job = new ExportRequest(Guid.NewGuid().ToString("N"), path);
        export = job;
        try
        {
            if (initialization is not null)
            {
                await initialization;
                if (!disposed && previewInvalidated) await PreparePreviewAsync(version);
            }
            if (disposed) throw new OperationCanceledException();

            // SVG text measurement requires a visible WebView2 with a laid-out viewport.
            // The host reserves a narrow viewport for this job if the preview pane is closed.
            SetValue(IsExportingPropertyKey, true);
            Browser.Visibility = Visibility.Visible;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            if (disposed) throw new OperationCanceledException();
            initialization ??= InitializeBrowserAsync();
            await initialization;
            if (disposed) throw new OperationCanceledException();
            var request = JsonSerializer.Serialize(new { source, title, id = job.Id, resourceBase = $"https://{job.Host}" });
            await Browser.ExecuteScriptAsync($"window.exportHtml({request});");
            return await job.Completion.Task.WaitAsync(TimeSpan.FromMinutes(2));
        }
        finally
        {
            export = null;
            if (!disposed && previewInvalidated) Browser.Visibility = Visibility.Hidden;
            SetValue(IsExportingPropertyKey, false);
        }
    }

    private async Task InitializeBrowserAsync()
    {
        var data = Path.Combine(dataRoot, "WebView2");
        if (dataMode == PreviewDataMode.DeleteOnExit)
        {
            session = new PreviewDataSession(Path.Combine(dataRoot, "PreviewSessions"));
            data = session.DataFolder;
        }
        var options = new CoreWebView2EnvironmentOptions
        {
            // Opt into app-managed reporting to stop automatic crash uploads to Microsoft.
            // This does not prevent local crash dumps or other diagnostic data collection.
            IsCustomCrashReportingEnabled = true
        };
        environment = await CoreWebView2Environment.CreateAsync(userDataFolder: data, options: options);
        // Environment overrides can redirect WebView2. Do not send document content there.
        if (!string.Equals(Path.GetFullPath(environment.UserDataFolder), Path.GetFullPath(data), StringComparison.OrdinalIgnoreCase))
            throw new IOException("WebView2の保存先が設定と異なるため、プレビューを停止しました。");
        environment.BrowserProcessExited += OnBrowserExited;
        if (disposed) return;
        await Browser.EnsureCoreWebView2Async(environment);
        browserStarted = true;
        if (disposed) return;
        var core = Browser.CoreWebView2;
        // The preview only displays local content. Apply before the first navigation.
        core.Settings.IsReputationCheckingRequired = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.SetVirtualHostNameToFolderMapping(AppHost, Path.Combine(AppContext.BaseDirectory, "PreviewAssets"), CoreWebView2HostResourceAccessKind.DenyCors);
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnResourceRequested;
        core.WebMessageReceived += OnMessage;
        core.NavigationStarting += (_, e) =>
        {
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != AppHost || uri.AbsolutePath != "/index.html") e.Cancel = true;
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.Navigate($"https://{AppHost}/index.html");
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (disposed || !string.Equals(e.Source, $"https://{AppHost}/index.html", StringComparison.Ordinal)) return;
        using var json = JsonDocument.Parse(e.WebMessageAsJson);
        var message = json.RootElement;
        var type = message.GetProperty("type").GetString();
        if (type == "ready") { ready.TrySetResult(); return; }
        if (type == "exported")
        {
            if (export is { } job && message.GetProperty("id").GetString() == job.Id)
            {
                var html = message.TryGetProperty("html", out var value) ? value.GetString() : null;
                var issues = message.GetProperty("issues").Deserialize<string[]>()!;
                job.Completion.TrySetResult(new(html, issues));
            }
            return;
        }
        if (message.GetProperty("version").GetInt64() != version) return;
        if (type == "navigateSource")
        {
            if (RenderedVersion == version && message.TryGetProperty("line", out var value) &&
                value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var line) && line > 0)
                navigateSource?.Invoke(line);
            return;
        }
        var details = message.GetProperty("message").GetString();
        if (type == "rendered")
        {
            Browser.Visibility = Visibility.Visible;
            RenderedVersion = version;
            Status.Text = string.IsNullOrEmpty(details)
                ? documentPath is null ? "更新済み（未保存文書のincludeは展開しません）" : "更新済み（文書フォルダー内の画像・includeに対応）"
                : "更新済み・変換メッセージ: " + details;
        }
        else Status.Text = "HTML変換に失敗しました: " + details;
    }

    private async void OnResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.Host == AppHost) return;
        var deferral = e.GetDeferral();
        var requestVersion = version;
        try
        {
            // Resource URLs carry a render identity so a previous tab cannot read the new tab's files.
            if (uri is null || uri.Scheme != "https" || !uri.IsDefaultPort) return;
            var job = export is { } active && uri.Host == active.Host ? active : null;
            if (job is null && uri.Host != $"{requestVersion}.document.syuas.local") return;
            var resourceUri = new UriBuilder(uri) { Host = PreviewResourcePolicy.DocumentHost }.Uri.AbsoluteUri;
            var path = PreviewResourcePolicy.Resolve(resourceUri, job is null ? documentPath : job.Path);
            if (path is not null && File.Exists(path))
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096, useAsync: true);
                if (stream.Length > 16 * 1024 * 1024) return;
                var bytes = new byte[(int)stream.Length];
                await stream.ReadExactlyAsync(bytes);
                if (disposed || (job is null ? requestVersion != version : job != export)) return;
                var mime = Path.GetExtension(path).ToLowerInvariant() switch
                {
                    ".png" => "image/png", ".jpg" or ".jpeg" => "image/jpeg", ".gif" => "image/gif", ".svg" => "image/svg+xml",
                    ".webp" => "image/webp", ".bmp" => "image/bmp", _ => "text/plain"
                };
                e.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK",
                    $"Content-Type: {mime}\r\nAccess-Control-Allow-Origin: https://{AppHost}\r\nCache-Control: no-store");
                return;
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
        finally
        {
            try
            {
                if (!disposed && e.Response is null)
                    e.Response = Browser.CoreWebView2.Environment.CreateWebResourceResponse(null, 404, "Not Found", $"Access-Control-Allow-Origin: https://{AppHost}");
                deferral.Dispose();
            }
            catch (System.Runtime.InteropServices.COMException) when (disposed) { }
        }
    }

    private void OnBrowserExited(object? sender, CoreWebView2BrowserProcessExitedEventArgs e) => browserExited.TrySetResult();

    public async Task<string?> ShutdownAsync()
    {
        Dispose();
        try
        {
            // Initialization may be awaiting WebView2 creation. Let it settle before cleanup.
            if (initialization is not null)
            {
                try { await initialization.WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (TimeoutException) { return "プレビューの初期化終了を確認できません。残存データは次回起動時に削除を再試行します。"; }
                catch (Exception e) when (e is not OutOfMemoryException) { }
            }
            if (session is null) return null;
            if (browserStarted)
                await browserExited.Task.WaitAsync(TimeSpan.FromSeconds(10));
            // Failed initialization may still leave locked files. Report a deletion failure.
            await Task.Run(session.DeleteData);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException)
        { return $"プレビューデータを削除できませんでした。次回起動時に再試行します。\n{session?.DataFolder}\n{e.Message}"; }
        finally
        {
            if (environment is not null) environment.BrowserProcessExited -= OnBrowserExited;
            session?.Dispose();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true; version++; navigateSource = null; ready.TrySetCanceled(); export?.Completion.TrySetCanceled(); Browser.Dispose();
    }
}

