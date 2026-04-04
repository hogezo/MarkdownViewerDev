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
        
        string markdownText = @"
# Mermaid表示テスト
以下はフローチャートのテストです。

```mermaid
graph TD;
    A[開始] --> B{判定};
    B -- Yes --> C[処理成功];
    B -- No --> D[処理失敗];
```";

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
<script src='https://cdn.jsdelivr.net/npm/mermaid@10/dist/mermaid.min.js'></script>
</head>
<body>
{bodyHtml}

<script>
    document.addEventListener('DOMContentLoaded', function() {{
        var blocks = document.querySelectorAll('code.language-mermaid');
        
        blocks.forEach(function(block) {{
            var div = document.createElement('div');
            div.className = 'mermaid';
            div.textContent = block.textContent;
            
            var pre = block.parentNode;
            pre.parentNode.replaceChild(div, pre);
        }});
        
        mermaid.initialize({{ startOnLoad: true }});
    }});
</script>
</body>
</html>";

    webView.NavigateToString(fullHtml);
    }
}