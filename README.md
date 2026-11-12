# MarkdownViewer

Markdown / Mermaid ビューア。本体は **WPF + WebView2 のデスクトップアプリ**で、描画は「Markdig が生成した HTML を Chromium（WebView2）に出す」構成になっている。
そのため **HTML に書き出してブラウザで開けば、アプリと同じ表示をそのまま得られる**。本ファイルはその手順を記載する。

| 項目 | 値 |
|---|---|
| 本体 | `MarkdownViewer/`（`net10.0-windows` / `UseWPF` / WebView2 1.0.3856.49） |
| Markdown エンジン | Markdig 1.1.2（`MarkdownPipelineBuilder().UseAdvancedExtensions()`） |
| Mermaid | `MarkdownViewer/Assets/mermaid.min.js`（3,338,725 B・UMD・KaTeX 0.16.11 同梱・CDN 不要） |
| ブラウザ用変換ツール | `tools/mdview.cs`（3,928 B） |
| 検証環境 | .NET SDK 10.0.201 / Google Chrome 157.0.8103.51 |

---

## ブラウザで使う（実測済みの手順）

前提: .NET SDK 10。アプリ本体のビルドは不要。

### 1. 変換して開く

```bat
cd /d C:\work\MarkdownViewerDev
dotnet run "tools\mdview.cs" "doc\sample-markdown-mermaid.md" "MarkdownViewer\Assets\mermaid.min.js" --inline
```

`tools/mdview.cs` は .NET 10 の**ファイルベースアプリ**なので、`.csproj` も `dotnet restore` も不要で、1 行目の `#:package Markdig@1.1.2` で依存が解決される。初回は NuGet 復元が走り、警告 `NU1903`（`Microsoft.DotNet.ILCompiler 10.0.5`）が 2 行出るが、変換は終了コード 0 で成功する（実測）。

出力は既定で入力 `.md` と同じフォルダの同名 `.html`。生成された `.html` はエクスプローラーからダブルクリック、またはブラウザのアドレスバーに `file:///C:/work/MarkdownViewerDev/doc/sample-markdown-mermaid.html` のように入れる。

実測（23:03:07、リポジトリルートから相対パスで実行）:

```
out=C:\work\MarkdownViewerDev\doc\sample-markdown-mermaid.html
bytes=3342971 mode=inline base=file:///C:/work/MarkdownViewerDev/doc/
```

### 2. 出力モード 2 種

| モード | 指定 | 実測サイズ | mermaid の置き場所 | 使いどころ |
|---|---|---|---|---|
| 参照（既定） | なし | 4,323 B | `<script src='file:///…/Assets/mermaid.min.js'>` | 手元で繰り返し見る。リポジトリを移動すると図が消える |
| 単一ファイル | `--inline` | 3,342,971 B | HTML 内に埋め込み | 1 ファイルで配布する。本文が相対画像を参照している場合は画像のフォルダも必要 |

`--out <file.html>` で出力先を指定できる（リポジトリ外に出したい場合）。HTML テンプレートは `MainWindow.xaml.cs` の `htmlTemplate`（CSS・`code.language-mermaid → div.mermaid` 変換・`mermaid.run`）を 1:1 で再現し、印刷用に行 `@page { size: A4; margin: 18mm 15mm; }` だけを追加している。

---

## 実測結果

headless Chrome（`--headless=new --virtual-time-budget=25000`）で `file://` 読み込み。23:03:07〜23:03:21 の実行値。

| 検査 | 結果 |
|---|---|
| Mermaid（外部通信なし） | `svg=1` / `aria-roledescription="flowchart-v2"` / `<path>` 10 本 / `viewBox="-8 -8 452.390625 539.5625"` — **参照・単一の両モードで一致** |
| Markdown 側 | `h2=4` / `table=1` / `language-csharp` 保持 |
| 本文の相対画像 | `complete=true` `naturalWidth=7` `currentSrc=file:///…/tiny.png`（7×5・119 B の PNG を実読み込み） |
| PDF | `MediaBox [0 0 594.95996 841.91998]`（A4） `/Count 2` / 375,427 B |
| 既存 WPF 版の PDF | `doc/sample-markdown-mermaid.pdf` 282,344 B / 2 ページ / **MediaBox 一致** |

`--inline` の DOM を素で数えると同梱スクリプト内の文字列まで拾って `svg=2` `<path>` 12 本になる。上表は `<script>` 本文を除外して数えた値。

---

## PDF に保存する

- **手動**: ブラウザで `Ctrl+P` → 「PDF に保存」。テンプレートの `@page { size: A4; margin: 18mm 15mm; }` により、WPF 版 `PrintToPdfAsync`（8.27 × 11.69 in）と同じ用紙になる。
- **コマンド**:

  ```bat
  chrome --headless=new --disable-gpu --no-sandbox --print-to-pdf="%TEMP%\out.pdf" "file:///C:/work/MarkdownViewerDev/doc/sample-markdown-mermaid.html"
  ```

ブラウザ側から**保存先を指定して書き出すことはできない**（印刷ダイアログを経由する）。無人出力が必要ならサーバー側で headless Chrome を呼ぶ構成が必要。

---

## できること / できないこと（実測にもとづく）

| | |
|---|---|
| ○ Mermaid が CDN なしで描画される | 上表のとおりの SVG が `file://` だけで出る。オフライン要件はそのまま成立 |
| ○ 本文の相対画像・相対リンク | `<base href>` を .md のフォルダに向けているので、**`file://` で開く限り**解決される |
| ○ A4 の PDF | 用紙寸法は WPF 版と一致 |
| ○ `.mmd` / `.mermaid` | WPF 版 `BuildMarkdownForPreview` と同じくフェンス化して変換 |
| ✗ ホットリロード | `FileSystemWatcher` は WPF 版のみ。ブラウザ側は再変換するか `F5` |
| ✗ http 配信 | `<base href='file:///…'>` の HTML を http サーバー経由で開くと相対画像が読めない（実測 `naturalWidth=0`、対照群の http base は 7）。`doc/viewer-browser-port-study.md` §5.4 |
| ✗ 単一ファイル版の別マシン持ち出し | 相対画像がある場合、`<base>` が元の絶対パスを指すため画像だけ表示されない |
| ✗ PDF の保存先自動指定 | 印刷ダイアログ経由になる |

---

## 改行コードと再現性（`.gitattributes`）

`mdview.cs` の raw string テンプレートが HTML の改行そのものなので、**ソースの改行コードが生成物のバイト数を決める**。実測:

| `tools/mdview.cs` | ソース | 参照モード | `--inline` |
|---|---|---|---|
| LF（コミット時の状態） | 3,928 B / CR 0 | 4,323 B | 3,342,971 B |
| CRLF に変換 | 4,027 B / CR 99 | 4,371 B | 3,343,019 B |

テンプレ 48 行ぶん **HTML が 48 B 増える**。このリポジトリは `core.autocrlf=true` で `.gitattributes` を置いていなかったため、そのままだと clone 先が CRLF になり上の実測値が再現しない。`.gitattributes` で固定した:

```
tools/mdview.cs text eol=lf
.gitattributes text eol=lf
```

（2 行目は `.gitattributes` 自体が CRLF 化して警告が出るのを防ぐため）

- `git check-attr text eol -- tools/mdview.cs` → `text: set` / `eol: lf`
- クリーンチェックアウト（`git checkout-index -a -f --prefix=<temp>/`）で `tools/mdview.cs` は **CR=0・3,928 B・sha256 `6de05baf2f6848d94df727f3c4530ad5bf3a3578e3d20e9b13dbdd731f753c99`** が作業コピーと一致
- negative control（規則の対象外）は CRLF 化を確認: `.gitignore` CR=27 / `doc/viewer-development-guide.md` CR=108

---

## 機能完全一致のブラウザ版（未実装）

ホットリロード・相対画像・PDF 出力先指定までブラウザで再現するには、ローカルサーバーを挟む（案 C: ASP.NET Core 最小ホスト + `FileSystemWatcher` → WebSocket + `/file` エンドポイント）。
Blazor WASM 静的配布（案 A、brotli 2.77 MB + mermaid で約 3.7 MB、静的サーバー必須）、JS パーサへの置換（案 B、Markdig との出力差分検査が必須）を含む比較表・移行で失うもの・未検証リストは **[`doc/viewer-browser-port-study.md`](doc/viewer-browser-port-study.md)** にまとめる。

---

## アプリ本体（WPF 版）

```bat
dotnet build MarkdownViewerDev.sln -c Debug
dotnet run --project MarkdownViewer -c Debug
```

`.md` `.markdown` `.txt` `.mmd` `.mermaid` を、メニュー「ファイル > 開く」、ドラッグ＆ドロップ、`file:///` リンクで開ける。メニュー「ファイル > PDF 保存」は `SaveFileDialog` で選んだパスへ直接書き出す。

- 使い方: [`doc/viewer-user-manual.md`](doc/viewer-user-manual.md)
- 開発ガイド: [`doc/viewer-development-guide.md`](doc/viewer-development-guide.md)

### 生成物を git に載せない

`mdview.cs` の実行で `tools/` にファイルは増えない（ビルド中間物はリポジトリ外の一時領域へ出る）。実測: `dir /b tools` は `mdview.cs` のみ、`git status --untracked-files=all tools` は `?? tools/mdview.cs` のみ。
一方 `.html` は .md と同じフォルダに生成される。`.gitignore` に `*.html` を追加するか、`--out "%TEMP%\..."` でリポジトリ外に出す。

---

## 検証記録（この README の手順、2026-11-12 JST）

| 時刻 | 実施 | 実測 |
|---|---|---|
| 22:43:17 / 22:43:29 | 初回変換（参照 / 単一） | 4,323 B / 3,342,971 B |
| 22:43:59 / 22:44:00 | headless Chrome で DOM 取得 | 両モード `svg=1` `<path>` 10 |
| 22:44:09 | `--print-to-pdf` | 375,427 B / A4 / 2 ページ |
| 22:45:16 | 相対画像プローブ | `true/7/file:///…/tiny.png` |
| 23:00:08 | LF / CRLF 比較 | +48 B（4,371 B / 3,343,019 B） |
| 23:01 | チェックアウト一致・ignore 確認 | sha256 一致 / 対照群 CR=27・108 |
| 23:03:07〜23:03:21 | `tools\mdview.cs` で README 記載どおりのコマンド | 3,342,971 B・4,323 B・両モード `svg=1` `<path>` 10 |

検証に使った一時ファイル（`%TEMP%\mdview\` ほか）は削除済みで、リポジトリには置いていない。
