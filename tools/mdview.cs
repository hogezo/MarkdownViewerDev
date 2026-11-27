#:package Markdig@1.1.2
using System.Text;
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
    Console.Error.WriteLine("usage: mdview <input.md> <mermaid.min.js> [--out <file.html>] [--inline]");
    return 2;
}

string mdPath = Path.GetFullPath(args[0]);
string mermaidPath = Path.GetFullPath(args[1]);
string? outArg = null;
for (int i = 0; i < args.Length - 1; i++)
{
    if (args[i] == "--out") outArg = args[i + 1];
}
bool inline = args.Contains("--inline");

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

string mermaidTag = inline
    ? "<script>" + File.ReadAllText(mermaidPath, Encoding.UTF8) + "</script>"
    : "<script src='" + new Uri(mermaidPath).AbsoluteUri + "'></script>";

string html = Template
    .Replace("[MERMAID]", mermaidTag)
    .Replace("[CONTENT_HERE]", body)
    .Replace("[BASE_HREF]", baseHref);

Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
File.WriteAllText(outPath, html, new UTF8Encoding(false));
Console.WriteLine($"out={outPath}");
Console.WriteLine($"bytes={new FileInfo(outPath).Length} mode={(inline ? "inline" : "ref")} base={baseHref}");
return 0;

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

