# MarkdownViewer

Markdown / Mermaid ビューア。本体は **WPF + WebView2 のデスクトップアプリ**で、描画は「Markdig が生成した HTML を Chromium（WebView2）に出す」構成になっている。
そのため **HTML に書き出してブラウザで開けば、アプリと同じ表示をそのまま得られる**。本ファイルはその手順を記載する。

| 項目 | 値 |
|---|---|
| 本体 | `MarkdownViewer/`（`net10.0-windows` / `UseWPF` / WebView2 1.0.3856.49） |
| Markdown エンジン | Markdig 1.1.2（`MarkdownPipelineBuilder().UseAdvancedExtensions()`） |
| Mermaid | `MarkdownViewer/Assets/mermaid.min.js`（3,338,725 B・UMD・KaTeX 0.16.11 同梱・CDN 不要） |
| ブラウザ用変換ツール | `tools/mdview.cs`（18,910 B） |
| HTML 書き出しロジック | `MarkdownViewer/HtmlExporter.cs`（9,861 B・`tools/mdview.cs` に同ロジックを複製） |
| 検証環境 | .NET SDK 10.0.201 / Google Chrome 157.0.8103.51 / Microsoft Edge（`--standalone` の headless 描画） |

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

### 2. 出力モード 3 種

| モード | 指定 | 実測サイズ | mermaid の置き場所 | 使いどころ |
|---|---|---|---|---|
| 参照（既定） | なし | 4,323 B | `<script src='file:///…/Assets/mermaid.min.js'>` | 手元で繰り返し見る。リポジトリを移動すると図が消える |
| 単一ファイル | `--inline` | 3,342,971 B | HTML 内に埋め込み | 1 ファイルで配布する。mermaid.js 同梱ぶんの 3.3 MB を含む |
| 自己完結（SVG 焼き込み） | `--standalone` | 15,130 B | 描画済み `<svg>` として焼き込み | 開くだけで図が出る。JS 不要・印刷可・mermaid.js を同梱しない |

`--standalone` は headless の Edge / Chrome で一度描画してから DOM をシリアライズする。ブラウザは `Program Files` → `Program Files (x86)` → `%LOCALAPPDATA%` の順に `msedge.exe` → `chrome.exe` を探し、`--browser <path>` で明示できる。見つからない場合は終了コード 2 で終了する。

`--out <file.html>` で出力先を指定できる（リポジトリ外に出したい場合）。HTML テンプレートは `MainWindow.xaml.cs` の `htmlTemplate`（CSS・`code.language-mermaid → div.mermaid` 変換・`mermaid.run`）を 1:1 で再現し、印刷用に行 `@page { size: A4; margin: 18mm 15mm; }` だけを追加している。

```bat
dotnet run "tools\mdview.cs" "doc\sample-markdown-mermaid.md" "MarkdownViewer\Assets\mermaid.min.js" --standalone --out "%TEMP%\sample-standalone.html"
```

```
out=C:\Users\user\AppData\Local\Temp\mdview-test\sample-standalone.html
bytes=15130 mode=standalone browser=msedge.exe
svg=1 inlinedImages=0 missingImages=0 unrenderedMermaid=0
```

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

## HTML として保存する

表示中の文書を**自己完結 HTML** として書き出す。経路は 2 つある。

| 経路 | 操作 | Mermaid の SVG 取得 |
|---|---|---|
| アプリ | メニュー「ファイル > HTML保存...」 | 表示中の WebView2 の DOM から取る（描画済み SVG をそのまま焼き込む） |
| CLI | `tools/mdview.cs --standalone` | headless の Edge / Chrome で `--dump-dom` |

どちらも同じ `HtmlExporter` のロジック（`MarkdownViewer/HtmlExporter.cs`。`tools/mdview.cs` はファイルベースアプリなので同ロジックを複製してある。片方を変えたらもう片方も直すこと）で仕上げる。

仕上がり:

- `<script>` と `<base>` を**すべて除去**。開いたときに JS が走らず、ネットワークにも行かない
- Mermaid は**描画済み `<svg>`** として焼き込む。`mermaid.js`（3.3 MB）を同梱しなくてよい
- 相対画像は **base64 data URI** として埋め込む。見つからなかった画像と http/https の画像はそのまま残す
- `<base href>` は**出さない**。保存した 1 ファイルだけをどこへ置いても開ける
- 保存先の既定は、開いていた `.md` と同じフォルダの同名 `.html`（アプリの `SaveFileDialog` の既定値）

Mermaid の図を描き損ねた場合は、保存後に警告ダイアログが出る（CLI は `unrenderedMermaid=N` と出力する）。ソースコードのまま保存しているので図は消えないが、図にはならない。

実測（2026-12-06・相対画像 1 枚・存在しない画像 1 枚・外部画像 1 枚・Mermaid 図 1 個・生 HTML を混ぜた検査用フィクスチャ）:

| 経路 | 出力 | Mermaid | 相対画像 | 未描画の図 |
|---|---|---|---|---|
| アプリ（WebView2 の DOM） | 12,829 B | `svg=1` / `<path>` 9 | 埋め込み 1 / 未検出 1 | 0 |
| CLI `--standalone`（headless Edge） | 12,922 B | `svg=1` / `<path>` 9 | 埋め込み 1 / 未検出 1 | 0 |

差の内訳は実測で、`<style>` 部分 +57 字（CLI テンプレートにある `@page { size: A4; margin: 18mm 15mm; }` の 1 行ぶん。アプリ側の `htmlTemplate` にはこの行がない）、`<body>` 部分 +21 字。`<svg>` 部分は両経路とも 10,913 字で一致した。検査項目（後述の 12 項目）は両経路とも 12/12 通過した。

---

## できること / できないこと（実測にもとづく）

| | |
|---|---|
| ○ Mermaid が CDN なしで描画される | 上表のとおりの SVG が `file://` だけで出る。オフライン要件はそのまま成立 |
| ○ 本文の相対画像・相対リンク | `<base href>` を .md のフォルダに向けているので、**`file://` で開く限り**解決される |
| ○ A4 の PDF | 用紙寸法は WPF 版と一致 |
| ○ `.mmd` / `.mermaid` | WPF 版 `BuildMarkdownForPreview` と同じくフェンス化して変換 |
| ○ 本文に書かれた生の HTML | `<script>`・`<img onerror>`・`<iframe>` は描画せず**文字列として表示**。`javascript:` / `data:` のリンク（画像 `src` を含む）は `href="#"` へ無効化する。`http/https/file/mailto` と相対・断片リンクはそのまま（2026-11-28 実測） |
| ○ HTML として保存（自己完結） | アプリの「HTML保存...」と CLI の `--standalone`。Mermaid は描画済み `<svg>`、相対画像は base64、`<script>` / `<base>` は除去済み（2026-12-06 実測・12 項目検査 12/12） |
| ✗ ホットリロード | `FileSystemWatcher` は WPF 版のみ。ブラウザ側は再変換するか `F5` |
| ✗ http 配信 | `<base href='file:///…'>` の HTML を http サーバー経由で開くと相対画像が読めない（実測 `naturalWidth=0`、対照群の http base は 7）。`doc/viewer-browser-port-study.md` §5.4 |
| ✗ 単一ファイル版の別マシン持ち出し | 相対画像がある場合、`<base>` が元の絶対パスを指すため画像だけ表示されない（`--standalone` / 「HTML保存...」なら埋め込むので持ち出し可） |
| ✗ PDF の保存先自動指定 | 印刷ダイアログ経由になる |
| ✗ HTML 保存した図の Mermaid ソース復元 | `<svg>` に焼き込むためソースは残らない（実測: 保存後 HTML 内で `flowchart TD` 0 件・`data-mermaid` 0 件）。図の編集は元の `.md` 側で行う |

---

## 改行コードと再現性（`.gitattributes`）

`mdview.cs` の raw string テンプレートが HTML の改行そのものなので、**ソースの改行コードが生成物のバイト数を決める**。実測:

| `tools/mdview.cs` | ソース | 参照モード | `--inline` |
|---|---|---|---|
| LF（コミット時の状態） | 18,910 B / CR 0 | 4,323 B | 3,342,971 B |
| CRLF に変換 | 19,445 B / CR 535 | 4,371 B | 3,343,019 B |

テンプレ 48 行ぶん **HTML が 48 B 増える**（2026-12-06 に `--standalone` 追加後のソースで再実測。増分は 48 B のまま）。このリポジトリは `core.autocrlf=true` で `.gitattributes` を置いていなかったため、そのままだと clone 先が CRLF になり上の実測値が再現しない。`.gitattributes` で固定した:

```
tools/mdview.cs text eol=lf
.gitattributes text eol=lf
```

（2 行目は `.gitattributes` 自体が CRLF 化して警告が出るのを防ぐため）

- `git check-attr text eol -- tools/mdview.cs` → `text: set` / `eol: lf`
- クリーンチェックアウト（`git checkout-index -a -f --prefix=<temp>/`）で `tools/mdview.cs` は **CR=0・sha256 が作業コピーと一致**（2026-12-06 時点の sha256: `42b346cb54f9062d2f54cd46dc571f398b797a2f3ff18c7762684e59927dedb0`）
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

ユーザーが使う実行 exe は **`release\MarkdownViewer.exe`**（単一ファイル・自己完結）。git に載るのは **`release\MarkdownViewer-win-x64.zip`**（60,382,727 B / 57.6 MiB、解凍すると 144,706,866 B の exe が 1 個）。素の exe は GitHub の 1 ファイル 100 MiB 制限（138.0 MiB ある）を超えるため git 除外です。再生成は次のとおり。

```bat
dotnet publish MarkdownViewer/MarkdownViewer.csproj -c Release -o release
```

`.md` `.markdown` `.txt` `.mmd` `.mermaid` を、メニュー「ファイル > 開く」、ドラッグ＆ドロップ、`file:///` リンクで開ける。メニュー「ファイル > PDF 保存」「ファイル > HTML保存...」は `SaveFileDialog` で選んだパスへ直接書き出す。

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

---

## 検証記録（生 HTML のエスケープとリンク制限、2026-11-28 JST）

| 時刻 | 実施 | 実測 |
|---|---|---|
| 07:41 | `dotnet build MarkdownViewerDev.sln -c Debug`（変更前） | ビルド成功 / 警告 0 / エラー 0 / 経過 1.31 s |
| 07:52 | `dotnet build`（変更後） | ビルド成功 / 警告 0 / エラー 0 / 経過 1.70 s |
| 07:55 | プローブ用 .md を HEAD 版と修正版で変換（`git cat-file -p HEAD:tools/mdview.cs` を別ファイルで対照） | 2,783 B → 2,801 B |
| 07:55 | 生タグ 5 種の出現数（before → after） | `<img src=x onerror` **1→0** / `<script>document.title` **1→0** / `<iframe` **1→0** / `<div onclick` **1→0** / `<b>inline</b>` **1→0** |
| 07:55 | リンク・画像の href/src（before → after） | `href="javascript:` **1→0** / `href="data:` **1→0** / `href="#"` **0→2** / `src="#"` **0→1**（画像も無効化される） / `href="https://example.com/a"` 1→1 / `href="tiny.png"` 1→1 / `href="#section"` 1→1 / `href="mailto:a@example.com"` 1→1 / `src="tiny.png"` 1→1 |
| 07:55 | エスケープ後の文字列として残る量（before → after） | `&lt;img` **0→1** / `&lt;script&gt;` **0→1** / `&lt;iframe` **0→1** / `&lt;div` **0→1** / `&lt;b&gt;` **0→1** |
| 07:56 | 既存サンプルの回帰（`doc/sample-markdown-mermaid.md`） | 4,323 B / 3,342,971 B — **変更前と同一** |
| 07:58 | headless Chrome で DOM（`--virtual-time-budget=25000`、`<script>` 本文を除外して計数） | `svg=1` / `<path>` 10 / `aria-roledescription="flowchart-v2"` 1 / `viewBox="-8 -8 452.390625 539.5625"` / `h2=4` / `table=1` / `language-csharp` 1 — 上段の実測値と一致 |
| 07:58 | クリーンチェックアウト再現（`git checkout-index -a -f`） | 5,669 B / CR=0 / sha256 `871f2cd3…` が作業コピーと一致 |

### WebView2 で実測した 3 点（設計の根拠）

WebView2 のみのハーネス（一時的な検証用で、リポジトリには含めません）で測りました。再実行する場合は、WebView2 を使った WinExe プロジェクトで `NavigateToString` → `NavigationStarting` のログと `ExecuteScriptAsync` による DOM 検査を組み合わせます。

| 実測 | 結果 |
|---|---|
| `NavigateToString` が `NavigationStarting` に出す URI | `data:text/html;charset=utf-8;base64,…` / `NavigationKind=NewDocument`（`NavigationCompleted` の `Source` は `about:blank`） |
| 素朴な許可リスト（http/https/file/about）を適用した場合 | 上記が `cancelled=True` になり**自アプリの初期描画が消える**（`title=""`、本文テキスト検査が false）。そのため `NewDocument` かつ `data:text/html` をポリシーから除外している |
| `javascript:` 遷移は `NavigationStarting` に現れるか | **現れない**（クリックで NavigationStarting の件数は増えない）。対照（未修正 HTML）では `liveJsLink=true` で、クリックすると文書が置換され `title` が `"probe-title"` → `""`。**ナビゲーション側では防げない**ため、レンダリング時に href 側を無効化する |
| 修正後 HTML を同じポリシーで読んだ結果 | `ownDoc=True cancelled=False` / `scripts=2` / `liveJsLink=false` / 本文に `<script>` の文字列が残る / `href="#"` をクリックしても文書はそのまま |

### この変更で未検証のまま残した点

- WPF アプリ本体の GUI 操作（ドラッグ＆ドロップ、メニュー操作、PDF 保存、ホットリロード）は自動化していない。HTML 保存も `SaveFileDialog` 自体は押していない（後述のハーネスが `ExportCurrentDocumentAsync` までを駆動し、その戻り値を検査している）。
- Shift-JIS など UTF-8 以外で書かれた `.md` の表示。
- 大きな `.md`（`NavigateToString` の上限に近づくサイズ）。

---

## 検証記録（HTML 保存の追加、2026-12-06 JST）

時刻はファイルの mtime とコマンド実行時刻の実測。検査スクリプトは 12 項目（`doctype` / `no-script-element` / `no-base-tag` / `png-inlined-as-data-uri` / `remote-image-kept` / `missing-image-kept` / `mermaid-svg-present` / `mermaid-rendered` / `mermaid-paths` / `mermaid-div-present` / `raw-html-escaped` / `no-live-onerror-tag`）を数えて PASS/FAIL する。

| 時刻 | 実施 | 実測 |
|---|---|---|
| 16:54:01 | 検査用フィクスチャの参照モード出力（negative control 用） | 3,277 B |
| 16:56:42 / 17:26 | `HtmlExporter.cs` / `tools/mdview.cs` の最終更新 | 9,861 B / 18,910 B（CR=0・sha256 `42b346cb…`） |
| 17:16:06 | `MainWindow.xaml.cs` の `ExecuteScriptAsync` デシリアライズ修正 | — |
| 17:16:14 / 17:25:25 | **アプリ経路**（WebView2 の DOM → `ExportCurrentDocumentAsync`・2 回実行して再現確認） | 両回とも 12,829 B / `inlined=1` `missing=1` `unrendered=0` / 検査 **12 pass 0 fail** |
| 17:17:00 / 17:26 | **CLI 経路**（`--standalone`・headless Edge） | 両回とも 12,922 B / `svg=1` `inlinedImages=1` `missingImages=1` `unrenderedMermaid=0` / 検査 **12 pass 0 fail** |
| 17:17 / 17:26 | CLI `--standalone` を `doc/sample-markdown-mermaid.md` で | 両回とも 15,130 B / `svg=1` `inlinedImages=0` `missingImages=0` `unrenderedMermaid=0` |
| 17:17 | negative control（参照モード出力 3,277 B に同じ検査） | **6 pass / 6 fail**（`no-script-element` 2 件 / `no-base-tag` 1 件 / `png-inlined-as-data-uri` 0 件 / `mermaid-svg-present` 0 / `mermaid-rendered` false / `mermaid-paths` 0） |
| 17:17 / 17:26 | 既存 2 モードの回帰（`doc/sample-markdown-mermaid.md`・コメント修正の前後で 2 回） | 参照 4,323 B / `--inline` 3,342,971 B — **変更前と同一** |
| 17:17 / 17:26 | CRLF 対照（`tools/mdview.cs` を CRLF 化して再変換） | ソース 19,445 B / CR=535 → 参照 4,371 B / `--inline` 3,343,019 B（増分 +48 B のまま） |
| 17:17:50 | `dotnet publish -c Release -o release` | `release\MarkdownViewer.exe` 144,706,866 B |
| 17:18:21 | 配布 zip の再生成 | `release\MarkdownViewer-win-x64.zip` 60,382,727 B（解凍後 144,706,866 B・1 ファイル） |

### 検証で見つかった実バグ（修正済み）

`MainWindow.WaitForMermaidRenderingAsync` が `ExecuteScriptAsync` の戻り値をそのまま `JsonSerializer.Deserialize<MermaidProgress>` に渡していた。`ExecuteScriptAsync` は戻り値を **JSON の文字列として**返すため、`"{\"total\":1,\"done\":1}"` という二重エンコード済み値になり `JsonException` で落ちていた（`BytePositionInLine: 26`）。一度 `string` にデシリアライズしてからパースするよう修正し、プロパティ名の大文字小文字を無視するオプションを付けた。

このバグは**アプリ経路のハーネスを走らせたときだけ出た**。CLI 経路（headless の `--dump-dom`）は同じロジックを通らないため、CLI 側の検査だけでは検出不可能だった。

### 検証の作り方（再実行する場合）

- アプリ経路: `MainWindow` をリフレクションで駆動する一時的な WinExe ハーネス（リポジトリには含めない）。`new MainWindow()` は WPF のディスパッチループが回り始めてから生成する（`EnsureCoreWebView2Async` はループ開始前だと `InvalidOperationException`）。`NavigateToString` は `NavigationCompleted` を待ち切れないため、**見出しテキストと `typeof window.mermaid` の両方**で描画完了を判定する
- CLI 経路: `dotnet run "tools\mdview.cs" <in.md> <mermaid.min.js> --standalone --out <out.html>`
- negative control: 同じ検査スクリプトを**変更前の出力**（参照モードの HTML）に走らせ、FAIL が出ることで検査の検出能力を確認する
