using System;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Markdig;

namespace MarkdownViewer;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        InitializeAsync();
    }

    async void InitializeAsync()
    {
        await webView.EnsureCoreWebView2Async(null);

        // --- 追加: 仮想ホストマッピングの設定 ---
        // Assetsフォルダの物理的なパスを取得
        string assetsPath = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Assets");
        // http://myapp.local という架空のURLを、ローカルのAssetsフォルダに紐づける
        webView.CoreWebView2.SetVirtualHostNameToFolderMapping(
            "myapp.local", 
            assetsPath, 
            CoreWebView2HostResourceAccessKind.Allow);
        // ----------------------------------------
        
        // マークダウン文字列の組み立て（チャットの表示崩れ対策で分割しています）
        string markdownText = 
            "# Mermaidオフライン表示テスト\n" +
            "以下は完全オフラインでのフローチャート描画テストです。\n\n" +
            "```mermaid\n" +
            "graph TD;\n" +
            "    A[開始] --> B{判定};\n" +
            "    B -- Yes --> C[処理成功];\n" +
            "    B -- No --> D[処理失敗];\n" +
            "```\n";

        var pipeline = new MarkdownPipelineBuilder().UseAdvancedExtensions().Build();
        string bodyHtml = Markdown.ToHtml(markdownText, pipeline);

        string fullHtml = $@"
<!DOCTYPE html>
<html>
<head>
    <meta charset='utf-8'>
    <style>
        body {{ font-family: 'Segoe UI', Tahoma, Geneva, Verdana, sans-serif; padding: 20px; line-height: 1.6; }}
    </style>
    <script src='http://myapp.local/mermaid.min.js'></script>
</head>
<body>
    {bodyHtml}

    <script>
        (function() {{
            var blocks = document.querySelectorAll('code.language-mermaid');
            
            blocks.forEach(function(block) {{
                var div = document.createElement('div');
                div.className = 'mermaid';
                div.textContent = block.textContent;
                
                var pre = block.parentNode;
                if (pre.tagName.toLowerCase() === 'pre') {{
                    pre.parentNode.replaceChild(div, pre);
                }}
            }});
            
            mermaid.initialize({{ startOnLoad: true }});
        }})();
    </script>
</body>
</html>";

        webView.NavigateToString(fullHtml);
    }
}