using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace MarkdownViewer;

public partial class MainWindow : Window
{
    private readonly string htmlTemplate =
        "<!DOCTYPE html>\n" +
        "<html>\n" +
        "<head>\n" +
        "    <meta charset='utf-8'>\n" +
        "    <meta name='viewport' content='width=device-width, initial-scale=1'>\n" +
        "    <base href='[BASE_HREF]'>\n" +
        "    <style>\n" +
        "        :root { color-scheme: light; }\n" +
        "        body { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; padding: 20px; line-height: 1.6; max-width: 1100px; margin: 0 auto; word-wrap: break-word; }\n" +
        "        img { max-width: 100%; }\n" +
        "        pre { background: #f7f7f7; padding: 12px; border-radius: 6px; overflow: auto; }\n" +
        "        code { font-family: Consolas, 'Courier New', monospace; }\n" +
        "        table { border-collapse: collapse; margin-top: 10px; }\n" +
        "        th, td { border: 1px solid #ccc; padding: 8px; }\n" +
        "        th { background-color: #f4f4f4; }\n" +
        "    </style>\n" +
        "</head>\n" +
        "<body>\n" +
        "    [CONTENT_HERE]\n" +
        "    <script>\n" +
        "        (function() {\n" +
        "            var blocks = document.querySelectorAll('code.language-mermaid, code.lang-mermaid');\n" +
        "            blocks.forEach(function(block) {\n" +
        "                var div = document.createElement('div');\n" +
        "                div.className = 'mermaid';\n" +
        "                div.textContent = block.textContent;\n" +
        "                var pre = block.parentNode;\n" +
        "                if (pre.tagName.toLowerCase() === 'pre') {\n" +
        "                    pre.parentNode.replaceChild(div, pre);\n" +
        "                }\n" +
        "            });\n" +
        "            if (window.mermaid) {\n" +
        "                var nodes = document.querySelectorAll('.mermaid');\n" +
        "                if (typeof mermaid.run === 'function') {\n" +
        "                    mermaid.initialize({ startOnLoad: false, securityLevel: 'strict' });\n" +
        "                    mermaid.run({ nodes: nodes });\n" +
        "                } else if (typeof mermaid.init === 'function') {\n" +
        "                    if (typeof mermaid.initialize === 'function') {\n" +
        "                        mermaid.initialize({ startOnLoad: false, securityLevel: 'strict' });\n" +
        "                    }\n" +
        "                    mermaid.init(undefined, nodes);\n" +
        "                }\n" +
        "            }\n" +
        "        })();\n" +
        "    </script>\n" +
        "</body>\n" +
        "</html>";

    private readonly MarkdownPipeline markdownPipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
    private FileSystemWatcher? fileWatcher;
    private string? currentMarkdownFilePath;
    private string currentBaseHref = "about:blank";

    // HTML 書き出しで相対画像の解決に使う。ファイルを開いていない間は null（埋め込みしない）。
    private string? currentMarkdownDirectory;

    private static readonly string[] AllowedLinkSchemes = { "http", "https", "file", "mailto", "tel" };

    // 初期文書と about:blank は通す。http/https と file: は別途処理済み。
    private static readonly string[] AllowedNavigationSchemes = { "about", "mailto", "tel" };

    public MainWindow()
    {
        InitializeComponent();
        InitializeAsync();
    }

    private async void InitializeAsync()
    {
        // ドロップは WebView2 に受理させる（既定の true）。false にすると WebView2 の子ウィンドウが
        // ドロップ不可を返すだけで、親ウィンドウの DragOver / Drop は呼ばれないまま禁止カーソルになる。
        await webView.EnsureCoreWebView2Async(null);

        webView.NavigationStarting += WebView_NavigationStarting;
        webView.CoreWebView2.NewWindowRequested += WebView_NewWindowRequested;
        webView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        webView.CoreWebView2.WebResourceRequested += WebView_WebResourceRequested;

        var mermaidScriptCode = LoadMermaidScriptFromResource();
        await webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(mermaidScriptCode);

        RenderMarkdown(WelcomeMarkdown);
    }

    private const string WelcomeMarkdown =
        "# Markdown/Mermaid Viewer\n\n- .md ファイルをドラッグ＆ドロップ\n- または メニュー > ファイル > 開く\n\nMermaid と PDF 出力はオフラインで利用できます。";

    // WebView2 の描画領域へドロップすると、Chromium は別ウィンドウ要求として扱う（ナビゲーションは発火しない）。
    // 要求を止めて今のビューに読み込み、メニューから開いた時と同じ装飾表示にする。
    private void WebView_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;

        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri) || !uri.IsFile)
        {
            return;
        }

        string filePath = uri.LocalPath;
        if (IsSupportedInputFile(filePath))
        {
            Dispatcher.InvokeAsync(() => LoadMarkdownFile(filePath));
        }
    }

    private void RenderMarkdown(string markdownText)
    {
        string bodyHtml = RenderBodyHtml(markdownText);

        string fullHtml = htmlTemplate
            .Replace("[CONTENT_HERE]", bodyHtml)
            .Replace("[BASE_HREF]", currentBaseHref);

        webView.NavigateToString(fullHtml);
    }

    private string RenderBodyHtml(string markdownText)
    {
        var document = Markdown.Parse(markdownText, markdownPipeline);

        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer) { LinkRewriter = SanitizeLink };
        markdownPipeline.Setup(renderer);
        EscapeRawHtml(renderer);
        renderer.Render(document);
        writer.Flush();

        return writer.ToString();
    }

    private static void EscapeRawHtml(HtmlRenderer renderer)
    {
        for (var i = renderer.ObjectRenderers.Count - 1; i >= 0; i--)
        {
            if (renderer.ObjectRenderers[i] is HtmlBlockRenderer or HtmlInlineRenderer)
            {
                renderer.ObjectRenderers.RemoveAt(i);
            }
        }

        renderer.ObjectRenderers.Add(new EscapedHtmlBlockRenderer());
        renderer.ObjectRenderers.Add(new EscapedHtmlInlineRenderer());
    }

    private static string SanitizeLink(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsFile)
        {
            return url;
        }

        return AllowedLinkSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase) ? url : "#";
    }

    private void LoadMarkdownFile(string filePath)
    {
        string text = File.ReadAllText(filePath, Encoding.UTF8);
        string markdownText = BuildMarkdownForPreview(filePath, text);
        var directoryPath = Path.GetDirectoryName(filePath) ?? AppContext.BaseDirectory;
        currentBaseHref = new Uri(directoryPath + Path.DirectorySeparatorChar).AbsoluteUri;
        currentMarkdownDirectory = directoryPath;
        RenderMarkdown(markdownText);
        currentMarkdownFilePath = filePath;
        SetupHotReload(filePath);
        Title = $"Markdown/Mermaid Viewer - {Path.GetFileName(filePath)}";
    }

    private static string BuildMarkdownForPreview(string filePath, string rawText)
    {
        return IsMermaidFile(filePath)
            ? "```mermaid\n" + rawText + "\n```"
            : rawText;
    }

    private void SetupHotReload(string filePath)
    {
        fileWatcher?.Dispose();

        var directory = Path.GetDirectoryName(filePath);
        var fileName = Path.GetFileName(filePath);

        if (string.IsNullOrWhiteSpace(directory) || string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        fileWatcher = new FileSystemWatcher(directory, fileName)
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
            EnableRaisingEvents = true
        };

        fileWatcher.Changed += MarkdownFileChanged;
        fileWatcher.Renamed += MarkdownFileChanged;
    }

    private void MarkdownFileChanged(object sender, FileSystemEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(currentMarkdownFilePath) || !File.Exists(currentMarkdownFilePath))
        {
            return;
        }

        Dispatcher.InvokeAsync(() =>
        {
            try
            {
                LoadMarkdownFile(currentMarkdownFilePath);
            }
            catch
            {
                // 編集中に一時ロックされることがあるため、失敗時は次回イベントで再試行する。
            }
        });
    }

    private void WebView_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        // NavigateToString は data:text/html の NewDocument として届く。自前の初期文書を許可リストで巻き込まない。
        if (e.NavigationKind == CoreWebView2NavigationKind.NewDocument &&
            e.Uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = e.Uri,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"外部リンクを開けませんでした:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            return;
        }

        if (e.Uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            e.Cancel = true;

            try
            {
                Uri uri = new Uri(e.Uri);
                string filePath = uri.LocalPath;

                if (IsSupportedInputFile(filePath))
                {
                    Dispatcher.InvokeAsync(() => LoadMarkdownFile(filePath));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"ファイルの読み込みに失敗しました:\n{ex.Message}", "エラー");
            }

            return;
        }

        if (!AllowedNavigationSchemes.Contains(GetScheme(e.Uri), StringComparer.OrdinalIgnoreCase))
        {
            e.Cancel = true;
        }
    }

    private static string GetScheme(string uri)
    {
        return Uri.TryCreate(uri, UriKind.Absolute, out var parsed) ? parsed.Scheme : string.Empty;
    }

    private void WebView_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (e.Request.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            e.Request.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            e.Response = webView.CoreWebView2.Environment.CreateWebResourceResponse(
                Stream.Null,
                403,
                "Blocked",
                "Content-Type: text/plain");
        }
    }

    private static string LoadMermaidScriptFromResource()
    {
        var assembly = typeof(MainWindow).Assembly;
        const string resourceName = "MarkdownViewer.Assets.mermaid.min.js";

        using var stream = assembly.GetManifestResourceStream(resourceName);
        if (stream is null)
        {
            throw new InvalidOperationException($"埋め込みリソースが見つかりません: {resourceName}");
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private void OpenFileMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Supported files (*.md;*.markdown;*.txt;*.mmd;*.mermaid)|*.md;*.markdown;*.txt;*.mmd;*.mermaid|All files (*.*)|*.*",
            Title = "ファイルを開く"
        };

        if (dialog.ShowDialog(this) == true)
        {
            try
            {
                LoadMarkdownFile(dialog.FileName);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"ファイルの読み込みに失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void SavePdfMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (webView.CoreWebView2 is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "PDF files (*.pdf)|*.pdf",
            Title = "PDF として保存",
            FileName = string.IsNullOrWhiteSpace(currentMarkdownFilePath)
                ? "document.pdf"
                : Path.GetFileNameWithoutExtension(currentMarkdownFilePath) + ".pdf"
        };

        if (dialog.ShowDialog(this) == true)
        {
            try
            {
                var settings = webView.CoreWebView2.Environment.CreatePrintSettings();
                settings.ShouldPrintBackgrounds = true;
                settings.ShouldPrintHeaderAndFooter = false;
                settings.MediaSize = CoreWebView2PrintMediaSize.Custom;
                settings.PageWidth = 8.27;
                settings.PageHeight = 11.69;

                bool result = await webView.CoreWebView2.PrintToPdfAsync(dialog.FileName, settings);
                if (!result)
                {
                    MessageBox.Show("PDF 出力に失敗しました。", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"PDF 出力に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    private async void SaveHtmlMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (webView.CoreWebView2 is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "HTML files (*.html)|*.html",
            Title = "HTML として保存",
            FileName = string.IsNullOrWhiteSpace(currentMarkdownFilePath)
                ? "document.html"
                : Path.GetFileNameWithoutExtension(currentMarkdownFilePath) + ".html",
            InitialDirectory = string.IsNullOrWhiteSpace(currentMarkdownFilePath)
                ? null
                : Path.GetDirectoryName(currentMarkdownFilePath)
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            HtmlExportResult result = await ExportCurrentDocumentAsync();
            await File.WriteAllTextAsync(dialog.FileName, result.Html, new UTF8Encoding(false));

            if (result.UnrenderedMermaidBlocks > 0)
            {
                MessageBox.Show(
                    $"Mermaid 図 {result.UnrenderedMermaidBlocks} 件を描画済み SVG として埋め込めませんでした。ソースコードのまま保存しています。",
                    "HTML 保存",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show($"HTML の保存に失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    /// <summary>表示中の DOM を自己完結 HTML にする。Mermaid は描画済み SVG として焼き込むため、
    /// 書き出した HTML は mermaid.js なし・ネットワークなしで開ける。</summary>
    private async Task<HtmlExportResult> ExportCurrentDocumentAsync()
    {
        CoreWebView2 core = webView.CoreWebView2
            ?? throw new InvalidOperationException("WebView2 の初期化が完了していません。");

        await WaitForMermaidRenderingAsync(core);

        string json = await core.ExecuteScriptAsync(HtmlExporter.SerializeDomScript);
        string dom = JsonSerializer.Deserialize<string>(json)
            ?? throw new InvalidOperationException("表示中の文書を読み取れませんでした。");

        return HtmlExporter.Finalize(dom, currentMarkdownDirectory);
    }

    private static readonly JsonSerializerOptions ProgressJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    // mermaid.run は非同期なので、描き終えるまで待つ。描画し損ねた図は待っても進まないため上限を設ける。
    private static async Task WaitForMermaidRenderingAsync(CoreWebView2 core)
    {
        const int timeoutMilliseconds = 15000;
        const int pollIntervalMilliseconds = 200;
        var stopwatch = Stopwatch.StartNew();

        while (true)
        {
            // ExecuteScriptAsync は戻り値を JSON の「文字列」として返すため、
            // 一度 string にデシリアライズしてから中身の JSON をパースする。
            string json = await core.ExecuteScriptAsync(HtmlExporter.MermaidProgressScript);
            string progressJson = JsonSerializer.Deserialize<string>(json) ?? "{}";
            MermaidProgress? progress = JsonSerializer.Deserialize<MermaidProgress>(progressJson, ProgressJsonOptions);

            if (progress is null
                || progress.Total == 0
                || progress.Done >= progress.Total
                || stopwatch.ElapsedMilliseconds >= timeoutMilliseconds)
            {
                return;
            }

            await Task.Delay(pollIntervalMilliseconds);
        }
    }

    private void ReloadMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(currentMarkdownFilePath) && File.Exists(currentMarkdownFilePath))
        {
            LoadMarkdownFile(currentMarkdownFilePath);
        }
    }

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasMarkdownFile(e) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;

        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        var file = files[0];
        if (!IsSupportedInputFile(file))
        {
            return;
        }

        try
        {
            LoadMarkdownFile(file);
            e.Effects = DragDropEffects.Copy;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"ファイルの読み込みに失敗しました:\n{ex.Message}", "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private static bool HasMarkdownFile(DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            return false;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files)
        {
            return false;
        }

        foreach (var file in files)
        {
            if (IsSupportedInputFile(file))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSupportedInputFile(string filePath)
    {
        var extension = Path.GetExtension(filePath);
        return extension.Equals(".md", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".markdown", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".txt", StringComparison.OrdinalIgnoreCase)
            || IsMermaidFile(filePath);
    }

    private static bool IsMermaidFile(string filePath)
    {
        var extension = Path.GetExtension(filePath);
        return extension.Equals(".mmd", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".mermaid", StringComparison.OrdinalIgnoreCase);
    }

    protected override void OnClosed(EventArgs e)
    {
        fileWatcher?.Dispose();
        base.OnClosed(e);
    }
}

/// <summary>MermaidProgressScript が返す { total, done } の形。</summary>
internal sealed record MermaidProgress(int Total, int Done);

// Markdig は既定で本文の生 HTML をそのまま HTML へ流し込むため、ブロック・インラインともに「文字列」として描画する。
internal sealed class EscapedHtmlBlockRenderer : HtmlObjectRenderer<HtmlBlock>
{
    protected override void Write(HtmlRenderer renderer, HtmlBlock block)
        => renderer.WriteEscape(block.Lines.ToString());
}

internal sealed class EscapedHtmlInlineRenderer : HtmlObjectRenderer<HtmlInline>
{
    protected override void Write(HtmlRenderer renderer, HtmlInline inline)
        => renderer.WriteEscape(inline.Tag);
}
