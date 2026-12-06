using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace MarkdownViewer;

/// <summary>
/// 描画済み DOM を「自己完結 HTML」へ仕上げる処理。
/// script と &lt;base&gt; を外し、相対画像を base64 として埋め込むため、保存した 1 ファイルだけで開ける。
/// tools/mdview.cs の --standalone と同じ手順。file-based アプリは他のソースファイルを読み込めない
/// ため、このロジックは両方に複製されている（片方を変えたらもう片方も直すこと）。
/// WPF にも WebView2 にも依存しない純粋ロジックにしてあり、検証用ハーネスが直接コンパイルできる。
/// </summary>
internal static class HtmlExporter
{
    /// <summary>
    /// ライブ DOM をシリアライズする。script と base を取り除いた documentElement.outerHTML を返す。
    /// cloneNode するのでライブページは改写されない。
    /// </summary>
    public const string SerializeDomScript = """
        (function () {
            var clone = document.documentElement.cloneNode(true);
            var scripts = clone.querySelectorAll('script');
            for (var i = 0; i < scripts.length; i++) { scripts[i].parentNode.removeChild(scripts[i]); }
            var bases = clone.querySelectorAll('base');
            for (var i = 0; i < bases.length; i++) { bases[i].parentNode.removeChild(bases[i]); }
            return clone.outerHTML;
        })();
        """;

    /// <summary>.mermaid 要素の総数と、そのうち svg を描き終えた数を JSON で返す。</summary>
    public const string MermaidProgressScript = """
        (function () {
            var nodes = document.querySelectorAll('.mermaid');
            var done = 0;
            for (var i = 0; i < nodes.length; i++) {
                if (nodes[i].querySelector('svg')) { done++; }
            }
            return JSON.stringify({ total: nodes.length, done: done });
        })();
        """;

    private static readonly Regex ScriptElement = new(@"<script\b[^>]*>[\s\S]*?</script\s*>", RegexOptions.IgnoreCase);
    private static readonly Regex BaseElement = new(@"<base\b[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex MermaidDiv = new(@"<div\b[^>]*class\s*=\s*""[^""]*\bmermaid\b[^""]*""[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex ImageTag = new(@"<img\b[^>]*>", RegexOptions.IgnoreCase);
    private static readonly Regex SourceAttribute = new(@"(?<=\s)src\s*=\s*([""'][^""']*[""'])", RegexOptions.IgnoreCase);

    /// <summary>script / base を外し、DOCTYPE を付け、相対画像を base64 化する。</summary>
    public static HtmlExportResult Finalize(string domHtml, string? baseDirectory)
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

    /// <summary>&lt;script&gt; 要素を丸ごと除去する。パース済み DOM では script の本文に
    /// &lt;/script&gt; が含まれないため、非貪欲一致で安全。</summary>
    public static string RemoveScripts(string html)
        => ScriptElement.Replace(html, string.Empty);

    public static string RemoveBaseTags(string html)
        => BaseElement.Replace(html, string.Empty);

    /// <summary>class に mermaid を持つ div のうち、直後に &lt;svg&gt; が続かないものを数える
    /// （= Mermaid が描画し損ねた図）。正常なら 0。</summary>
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

    /// <summary>&lt;img&gt; の src がローカルファイルなら data: URI に置き換える。
    /// 戻り値は (置き換え後の HTML, 埋め込んだ数, 見つからなかった数)。</summary>
    public static (string Html, int Inlined, int Missing) InlineLocalImages(string html, string? baseDirectory)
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

/// <summary>自己完結 HTML の保存結果。InlinedImages は埋め込んだ画像数、
/// MissingImages は base64 化できなかった（ファイルが無い）画像数、
/// UnrenderedMermaidBlocks は Mermaid が描画し損ねた図の数。</summary>
internal sealed record HtmlExportResult(string Html, int InlinedImages, int MissingImages, int UnrenderedMermaidBlocks);