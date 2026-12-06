#:package Markdig@1.1.2
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

string Template = """
    <!DOCTYPE html>
    <html>
    <head>
        <meta charset='utf-8'>
        <meta name='viewport' content='width=device-width, initial-scale=1'>
        <base href='[BASE_HREF]'>
        <style>
            :root { color-scheme: light; }
            body { font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; padding: 20px; line-height: 1.6; max-width: 1100px; margin: 0 auto; word-wrap: break-word; }
            img { max-width: 100%; }
            pre { background: #f7f7f7; padding: 12px; border-radius: 6px; overflow: auto; }
            code { font-family: Consolas, 'Courier New', monospace; }
            table { border-collapse: collapse; margin-top: 10px; }
            th, td { border: 1px solid #ccc; padding: 8px; }
            th { background-color: #f4f4f4; }
            @page { size: A4; margin: 18mm 15mm; }
        </style>
        [MERMAID]
    </head>
    <body>
        [CONTENT_HERE]
        <script>
            (function() {
                var blocks = document.querySelectorAll('code.language-mermaid, code.lang-mermaid');
                blocks.forEach(function(block) {
                    var div = document.createElement('div');
                    div.className = 'mermaid';
                    div.textContent = block.textContent;
                    var pre = block.parentNode;
                    if (pre.tagName.toLowerCase() === 'pre') {
                        pre.parentNode.replaceChild(div, pre);
                    }
                });
                if (window.mermaid) {
                    var nodes = document.querySelectorAll('.mermaid');
                    if (typeof mermaid.run === 'function') {
                        mermaid.initialize({ startOnLoad: false, securityLevel: 'strict' });
                        mermaid.run({ nodes: nodes });
                    } else if (typeof mermaid.init === 'function') {
                        if (typeof mermaid.initialize === 'function') {
                            mermaid.initialize({ startOnLoad: false, securityLevel: 'strict' });
                        }
                        mermaid.init(undefined, nodes);
                    }
                }
            })();
        </script>
    </body>
    </html>
    """;

if (args.Length < 2 || args.Contains("--help") || args.Contains("-h"))
{
    Console.Error.WriteLine("usage: mdview <input.md> <mermaid.min.js> [--out <file.html>] [--inline] [--standalone] [--browser <path>]");
    Console.Error.WriteLine("  --standalone  headless Chrome/Edge で描画し、Mermaid を SVG として焼き込み、");
    Console.Error.WriteLine("                相対画像を base64 埋め込みした自己完結 HTML を出す（--inline より優先）");
    Console.Error.WriteLine("  --browser     --standalone で使うブラウザの実体。省略時は Edge → Chrome の順に探す");
    return 2;
}

string mdPath = Path.GetFullPath(args[0]);
string mermaidPath = Path.GetFullPath(args[1]);
string? outArg = null;
string? browserArg = null;
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--out") outArg = args[i + 1];
    if (args[i] == "--browser") browserArg = args[i + 1];
}
bool inline = args.Contains("--inline");
bool standalone = args.Contains("--standalone");

string mdDir = Path.GetDirectoryName(mdPath)!;
string baseHref = new Uri(mdDir + Path.DirectorySeparatorChar).AbsoluteUri;
string outPath = outArg != null ? Path.GetFullPath(outArg)
    : Path.Combine(mdDir, Path.GetFileNameWithoutExtension(mdPath) + ".html");

string raw = File.ReadAllText(mdPath, Encoding.UTF8);
if (Path.GetExtension(mdPath).ToLowerInvariant() is ".mmd" or ".mermaid")
{
    raw = "```mermaid\n" + raw + "\n```";
}

var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();

// MainWindow.xaml.cs の RenderBodyHtml と同じく、生 HTML は描画せず文字列として出し、リンクはスキームを絞る。
string[] allowedLinkSchemes = { "http", "https", "file", "mailto", "tel" };

string SanitizeLink(string url)
{
    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.IsFile)
    {
        return url;
    }

    return allowedLinkSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase) ? url : "#";
}

var bodyWriter = new StringWriter();
var bodyRenderer = new HtmlRenderer(bodyWriter) { LinkRewriter = SanitizeLink };
pipeline.Setup(bodyRenderer);

for (int i = bodyRenderer.ObjectRenderers.Count - 1; i >= 0; i--)
{
    if (bodyRenderer.ObjectRenderers[i] is HtmlBlockRenderer or HtmlInlineRenderer)
    {
        bodyRenderer.ObjectRenderers.RemoveAt(i);
    }
}

bodyRenderer.ObjectRenderers.Add(new EscapedHtmlBlockRenderer());
bodyRenderer.ObjectRenderers.Add(new EscapedHtmlInlineRenderer());
bodyRenderer.Render(Markdown.Parse(raw, pipeline));
bodyWriter.Flush();
string body = bodyWriter.ToString();

string mermaidReferenceTag = "<script src='" + new Uri(mermaidPath).AbsoluteUri + "'></script>";

Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);

if (standalone)
{
    // 描画は headless ブラウザに任せる。mermaid.min.js は参照モードのまま読み込み、
    // 出来上がった DOM から SVG を拾って script と <base> を外した 1 ファイルにする。
    string? browser = ResolveBrowser(browserArg);
    if (browser is null)
    {
        return 2;
    }

    string renderPath = Path.Combine(Path.GetTempPath(), "mdview-render-" + Guid.NewGuid().ToString("N") + ".html");
    File.WriteAllText(renderPath, Template
        .Replace("[MERMAID]", mermaidReferenceTag)
        .Replace("[CONTENT_HERE]", body)
        .Replace("[BASE_HREF]", baseHref), new UTF8Encoding(false));

    string dom;
    try
    {
        dom = await RunHeadlessDomDumpAsync(browser, renderPath);
    }
    finally
    {
        File.Delete(renderPath);
    }

    HtmlExportResult result = HtmlExport.Finalize(dom, mdDir);
    File.WriteAllText(outPath, result.Html, new UTF8Encoding(false));

    Console.WriteLine($"out={outPath}");
    Console.WriteLine($"bytes={new FileInfo(outPath).Length} mode=standalone browser={Path.GetFileName(browser)}");
    Console.WriteLine($"svg={CountOccurrences(result.Html, "<svg")} inlinedImages={result.InlinedImages} missingImages={result.MissingImages} unrenderedMermaid={result.UnrenderedMermaidBlocks}");
    return 0;
}

string mermaidTag = inline
    ? "<script>" + File.ReadAllText(mermaidPath, Encoding.UTF8) + "</script>"
    : mermaidReferenceTag;

string html = Template
    .Replace("[MERMAID]", mermaidTag)
    .Replace("[CONTENT_HERE]", body)
    .Replace("[BASE_HREF]", baseHref);

File.WriteAllText(outPath, html, new UTF8Encoding(false));
Console.WriteLine($"out={outPath}");
Console.WriteLine($"bytes={new FileInfo(outPath).Length} mode={(inline ? "inline" : "ref")} base={baseHref}");
return 0;

// Edge / Chrome のどちらでも動く。明示指定があればそれを使い、なければ既知の設置先を順に見る。
string? ResolveBrowser(string? overridePath)
{
    if (!string.IsNullOrWhiteSpace(overridePath))
    {
        string resolved = Path.GetFullPath(overridePath);
        if (!File.Exists(resolved))
        {
            Console.Error.WriteLine($"--browser で指定した実行ファイルが見つかりません: {resolved}");
            return null;
        }

        return resolved;
    }

    string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
    string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    string[] candidates =
    {
        Path.Combine(programFiles, @"Microsoft\Edge\Application\msedge.exe"),
        Path.Combine(programFilesX86, @"Microsoft\Edge\Application\msedge.exe"),
        Path.Combine(programFiles, @"Google\Chrome\Application\chrome.exe"),
        Path.Combine(programFilesX86, @"Google\Chrome\Application\chrome.exe"),
        Path.Combine(localAppData, @"Google\Chrome\Application\chrome.exe")
    };

    foreach (string candidate in candidates)
    {
        if (File.Exists(candidate))
        {
            return candidate;
        }
    }

    Console.Error.WriteLine("--standalone には headless で描画できる Chrome または Edge が必要です。--browser <path> で指定してください。");
    return null;
}

// --dump-dom は描画済み DOM を stdout へ出す。--virtual-time-budget は mermaid の非同期描画を待つために必要。
async Task<string> RunHeadlessDomDumpAsync(string browserPath, string htmlPath)
{
    string profileDir = Path.Combine(Path.GetTempPath(), "mdview-profile-" + Guid.NewGuid().ToString("N"));

    try
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = browserPath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };

        startInfo.ArgumentList.Add("--headless=new");
        startInfo.ArgumentList.Add("--disable-gpu");
        startInfo.ArgumentList.Add("--no-sandbox");
        startInfo.ArgumentList.Add("--no-first-run");
        startInfo.ArgumentList.Add("--no-default-browser-check");
        startInfo.ArgumentList.Add("--virtual-time-budget=25000");
        startInfo.ArgumentList.Add("--user-data-dir=" + profileDir);
        startInfo.ArgumentList.Add("--dump-dom");
        startInfo.ArgumentList.Add(new Uri(htmlPath).AbsoluteUri);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"ブラウザを起動できませんでした: {browserPath}");

        // stdout と stderr を同時読みにしないと同じバッファで詰まる。
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();

        string stdout = await stdoutTask;
        string stderr = await stderrTask;

        if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
        {
            throw new InvalidOperationException($"headless 描画に失敗しました (exit={process.ExitCode}): {stderr.Trim()}");
        }

        return stdout;
    }
    finally
    {
        try
        {
            Directory.Delete(profileDir, true);
        }
        catch (IOException)
        {
            // プロファイル掃除の失敗は出力に影響しないので無視する。
        }
    }
}

static int CountOccurrences(string haystack, string needle)
{
    int count = 0;
    int index = 0;
    while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
    {
        count++;
        index += needle.Length;
    }

    return count;
}

// Markdig は既定で本文の生 HTML をそのまま HTML へ流し込むため、ブロック・インラインともに「文字列」として描画する。
sealed class EscapedHtmlBlockRenderer : HtmlObjectRenderer<HtmlBlock>
{
    protected override void Write(HtmlRenderer renderer, HtmlBlock block)
        => renderer.WriteEscape(block.Lines.ToString());
}

sealed class EscapedHtmlInlineRenderer : HtmlObjectRenderer<HtmlInline>
{
    protected override void Write(HtmlRenderer renderer, HtmlInline inline)
        => renderer.WriteEscape(inline.Tag);
}

// MarkdownViewer/HtmlExporter.cs と同じロジック。file-based アプリは他のソースファイルを読み込めないため複製している。
// 片方を変えたらもう片方も直すこと（出力の突き合わせは README の検証手順に載せてある）。
static class HtmlExport
{
    private static readonly Regex ScriptElement = new(@"<script\b[^>]*>[\s\S]*?</script\s*>", RegexOptions.IgnoreCase);
    private static readonly Regex BaseElement = new(@"<base\b[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex MermaidDiv = new(@"<div\b[^>]*class\s*=\s*""[^""]*\bmermaid\b[^""]*""[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex ImageTag = new(@"<img\b[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex SourceAttribute = new(@"(?<=\s)src\s*=\s*([""'][^""']*[""'])", RegexOptions.IgnoreCase);

    public static HtmlExportResult Finalize(string domHtml, string baseDirectory)
    {
        string html = RemoveScripts(domHtml);
        html = RemoveBaseTags(html);

        int unrenderedMermaid = CountUnrenderedMermaidBlocks(html);

        if (!html.StartsWith("<!DOCTYPE", StringComparison.OrdinalIgnoreCase))
        {
            html = "<!DOCTYPE html>\n" + html;
        }

        var (inlinedHtml, inlined, missing) = InlineLocalImages(html, baseDirectory);
        return new HtmlExportResult(inlinedHtml, inlined, missing, unrenderedMermaid);
    }

    public static string RemoveScripts(string html)
        => ScriptElement.Replace(html, string.Empty);

    public static string RemoveBaseTags(string html)
        => BaseElement.Replace(html, string.Empty);

    public static int CountUnrenderedMermaidBlocks(string html)
    {
        int total = 0;
        int rendered = 0;

        foreach (Match match in MermaidDiv.Matches(html))
        {
            total++;

            string rest = html[(match.Index + match.Length)..];
            int offset = 0;
            while (offset < rest.Length && char.IsWhiteSpace(rest[offset]))
            {
                offset++;
            }

            if (rest.AsSpan(offset).StartsWith("<svg", StringComparison.OrdinalIgnoreCase))
            {
                rendered++;
            }
        }

        return total - rendered;
    }

    public static (string Html, int Inlined, int Missing) InlineLocalImages(string html, string baseDirectory)
    {
        int inlined = 0;
        int missing = 0;

        if (string.IsNullOrWhiteSpace(baseDirectory) || !Directory.Exists(baseDirectory))
        {
            return (html, inlined, missing);
        }

        MatchCollection matches = ImageTag.Matches(html);
        if (matches.Count == 0)
        {
            return (html, inlined, missing);
        }

        var builder = new StringBuilder();
        int copied = 0;

        foreach (Match match in matches)
        {
            builder.Append(html, copied, match.Index - copied);
            copied = match.Index + match.Length;

            string tag = match.Value;
            string? dataUri = TryBuildDataUri(tag, baseDirectory, out bool fileMissing);

            if (dataUri is null)
            {
                if (fileMissing)
                {
                    missing++;
                }

                builder.Append(tag);
                continue;
            }

            inlined++;
            builder.Append(ReplaceSourceAttribute(tag, dataUri));
        }

        builder.Append(html, copied, html.Length - copied);
        return (builder.ToString(), inlined, missing);
    }

    private static string? TryBuildDataUri(string imgTag, string baseDirectory, out bool fileMissing)
    {
        fileMissing = false;
        Match attribute = SourceAttribute.Match(imgTag);
        if (!attribute.Success)
        {
            return null;
        }

        string source = attribute.Groups[1].Value.Trim('"', '\'');
        if (!TryResolveLocalPath(source, baseDirectory, out string path))
        {
            return null;
        }

        if (!File.Exists(path))
        {
            fileMissing = true;
            return null;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(path);
            return "data:" + MimeTypeFor(path) + ";base64," + Convert.ToBase64String(bytes);
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool TryResolveLocalPath(string source, string baseDirectory, out string path)
    {
        path = string.Empty;

        if (source.Length == 0 || source.StartsWith('#') || source.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (source.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // 絶対 file: URI は LocalPath に戻す。http/https はそのまま残す（埋め込まない）。
        if (Uri.TryCreate(source, UriKind.Absolute, out Uri? absolute) && !absolute.IsFile)
        {
            return false;
        }

        string decoded = Uri.UnescapeDataString(source);
        int fragment = decoded.IndexOf('#');
        if (fragment >= 0)
        {
            decoded = decoded[..fragment];
        }

        int query = decoded.IndexOf('?');
        if (query >= 0)
        {
            decoded = decoded[..query];
        }

        if (decoded.Length == 0)
        {
            return false;
        }

        try
        {
            path = Path.GetFullPath(Path.Combine(baseDirectory, decoded.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (PathTooLongException)
        {
            return false;
        }

        return true;
    }

    private static string ReplaceSourceAttribute(string imgTag, string dataUri)
    {
        Match attribute = SourceAttribute.Match(imgTag);
        int equals = imgTag.IndexOf('=', attribute.Index);
        int open = equals + 1;

        while (open < imgTag.Length && char.IsWhiteSpace(imgTag[open]))
        {
            open++;
        }

        char quote = imgTag[open];
        int close = imgTag.IndexOf(quote, open + 1);
        if (close < 0)
        {
            return imgTag;
        }

        return imgTag.Substring(0, open + 1) + dataUri + imgTag.Substring(close + 1);
    }

    private static string MimeTypeFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".gif" => "image/gif",
        ".svg" => "image/svg+xml",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".ico" => "image/x-icon",
        ".avif" => "image/avif",
        ".apng" => "image/apng",
        ".tif" or ".tiff" => "image/tiff",
        _ => "application/octet-stream"
    };
}

sealed record HtmlExportResult(string Html, int InlinedImages, int MissingImages, int UnrenderedMermaidBlocks);