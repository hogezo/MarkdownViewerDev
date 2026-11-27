using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Markdig;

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

    public MainWindow()
    {
        InitializeComponent();
        InitializeAsync();
    }

    private async void InitializeAsync()
    {
        webView.AllowExternalDrop = false;
        await webView.EnsureCoreWebView2Async(null);

        webView.NavigationStarting += WebView_NavigationStarting;
        webView.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        webView.CoreWebView2.WebResourceRequested += WebView_WebResourceRequested;

        var mermaidScriptCode = LoadMermaidScriptFromResource();
        await webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(mermaidScriptCode);

        RenderMarkdown("# Markdown/Mermaid Viewer\n\n- .md ファイルをドラッグ＆ドロップ\n- または メニュー > ファイル > 開く\n\nMermaid と PDF 出力はオフラインで利用できます。");
    }

    private void RenderMarkdown(string markdownText)
    {
        string bodyHtml = Markdown.ToHtml(markdownText, markdownPipeline);

        string fullHtml = htmlTemplate
            .Replace("[CONTENT_HERE]", bodyHtml)
            .Replace("[BASE_HREF]", currentBaseHref);

        webView.NavigateToString(fullHtml);
    }

    private void LoadMarkdownFile(string filePath)
    {
        string text = File.ReadAllText(filePath, Encoding.UTF8);
        string markdownText = BuildMarkdownForPreview(filePath, text);
        var directoryPath = Path.GetDirectoryName(filePath) ?? AppContext.BaseDirectory;
        currentBaseHref = new Uri(directoryPath + Path.DirectorySeparatorChar).AbsoluteUri;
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
        }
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