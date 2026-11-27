# MarkdownViewer ブラウザ動作化 実現検討

作成日: 2026/11/12（検証実施 22:06〜22:21 JST）
対象: `MarkdownViewer/`（WPF + WebView2）、ブランチ `main`（HEAD `e5f00b8`、`MainWindow.xaml` / `MainWindow.xaml.cs` に未コミット変更あり）

本書で「実測」と書いた値はすべて本リポジトリで実行して得た値、「未検証」は実行していない項目である。

---

## 1. 結論

1. **描画層はそのままブラウザで動く（実測確認済み）**。本体の描画は Markdig が作った HTML を WebView2（=Chromium）に出すだけなので、HTML テンプレート・CSS・`Assets/mermaid.min.js` は変更ゼロでブラウザに載る。実測で Chrome 157 上で `window.mermaid` が生成する flowchart SVG（`aria-roledescription="flowchart-v2"`、`viewBox="-8 -8 452.390625 539.5625"`、`<path>` 10 本）が出た。
2. **移植で失うのは「ファイルシステムへの直接アクセス」だけ**。ホットリロード、Markdown 本文内の相対画像・相対リンクの解決、`file:///` リンクのトラップの 3 つが、ブラウザ単体では成立しない（実測で否定、§5.4 参照）。
3. **PDF は退化しない（実測）**。Chrome の印刷経路は既存 WPF 版 `PrintToPdfAsync` と同じ `MediaBox [0 0 594.95996 841.91998]`（A4）を生成した。違いは「ダイアログなしで指定パスへ出せるか」の 1 点。
4. **推奨は 2 段階**。まず **案 C（ローカルサーバー + Markdig サーバー実行）** で機能完全一致のブラウザ版をつくり、配布用には **案 A（Blazor WASM 静的書き出し）** で Markdown 互換を保ったまま静的ホストに置ける。Markdown の出力互換を最優先するなら Blazor WASM、転送量を最優先するなら JS 置換（案 B）だが、案 B だけ Markdown の再現性リスクが残る。

---

## 2. 現状構成の実測値

| 項目 | 実測値 |
|---|---|
| `MarkdownViewer/MainWindow.xaml.cs` | 388 行 |
| `MarkdownViewer/MainWindow.xaml` | 38 行 |
| `MarkdownViewer/MarkdownViewer.csproj` | 26 行 |
| `MarkdownViewer/App.xaml.cs` | 12 行 |
| TargetFramework | `net10.0-windows` / `UseWPF=true` / `OutputType=WinExe` |
| NuGet | Markdig 1.1.2、Microsoft.Web.WebView2 1.0.3856.49（`obj/project.assets.json`） |
| `Assets/mermaid.min.js` | 3,338,725 B（2,030 行）、gzip 971.6 KB |
| 同バンドル形態 | UMD。先頭が `(QM=globalThis, QM.mermaid=_g())` → `<script src>` だけで `window.mermaid` が出る |
| 同バンドル内包 | KaTeX `version:"0.16.11"`（350 行目に文字列として存在） |
| ビルド | `dotnet build MarkdownViewerDev.sln -c Debug` 成功（22:18、ビルド 1.2 秒） |

Markdown 変換は `new MarkdownPipelineBuilder().UseAdvancedExtensions().Build()` の 1 行で完結しており、Markdig 以外に依存していない。

---

## 3. デスクトップ依存の分解

`MainWindow.xaml.cs` が WebView2 に対して行っていることは 6 件だけ。ブラウザでの代替と判定を下表にまとめる。

| # | 現実装 | 実装箇所 | ブラウザ代替 | 判定 |
|---|---|---|---|---|
| 1 | `NavigateToString(fullHtml)` | `RenderMarkdown` | `#content` に innerHTML、または `srcdoc` | ○ 等価 |
| 2 | `AddScriptToExecuteOnDocumentCreatedAsync(mermaid全文)` | `InitializeAsync` | `<script src="mermaid.min.js">` を head に | ○ 等価（実測 §5.1） |
| 3 | `NavigationStarting` で http/https を `Cancel` + `Process.Start` | `WebView_NavigationStarting` | `target="_blank" rel="noopener"` | ○ 等価 |
| 4 | `WebResourceRequested` で http/https を 403 | 同 | CSP `default-src 'none'` + 許可列挙 | △ 要検証（§6.3） |
| 5 | `FileSystemWatcher` によるホットリロード | `SetupHotReload` | File System Access API のポーリング、またはサーバーの WebSocket | ✗ 単体では不可 |
| 6 | `PrintToPdfAsync`（A4 8.27×11.69 in） | `SavePdfMenuItem_Click` | `window.print()` + `@page { size: A4 }` | △ 用紙は一致、出力先指定は不可（実測 §5.3） |

UI 外周（WPF の `Menu`、`OpenFileDialog`、`SaveFileDialog`、`Window_Drop`、`MessageBox`）はブラウザの DOM・`<input type=file>`・HTML5 DnD に置き換えるだけで、難易度は低い。

---

## 4. 実機検証に使用した最小構成

`MainWindow.xaml.cs` の `htmlTemplate` と `RenderMarkdown` を 1:1 で再現するコンソアプリ（Markdig 1.1.2）を作り、`doc/sample-markdown-mermaid.md`（1,731 B）から HTML（4,193 B）を生成、それを Chrome の headless で読んだ。WebView2 の `AddScriptToExecuteOnDocumentCreatedAsync` は「ページ本体より前に走るクラシックスクリプト」なので、head に置いた同期 `<script src>` で等価に代替した（実行順序は同じ）。

証跡: `.qwen/tmp/portcheck/`（`Program.cs` / `out.html` / `dom2.html` / `shot.png` / `out3.pdf`）

---

## 5. 検証結果

### 5.1 Mermaid は CDN なしでそのまま動く（PASS）

`<base href>` を実ディレクトリに向けたページを `file://` で読み込み、4 秒後の DOM を取得。

```
DIAG mermaid=object svg=1 paths=10 divMermaid=0 ver=n/a
```

生成 SVG:
```
<svg aria-roledescription="flowchart-v2" role="graphics-document document"
     viewBox="-8 -8 452.390625 539.5625" style="max-width: 452.390625px;" ...>
```

- 外部通信なし（`file://` のローカルファイルのみ）で図が完成 = **オフライン要件はそのまま成立**
- テンプレート内の `code.language-mermaid → div.mermaid` 変換スクリプトも無修正で動作（`<pre>` が置換されたことを DOM で確認）
- 併せて `h2` 4 件・`<table>` 1 件が描画され、Markdown 側も問題なし
- スクリーンショット 1200×2000 PNG 142,917 B（22:08:14）に図が描画済み

### 5.2 `<base href>` の扱いが移植上の落とし穴（実測）

同じ HTML で `<base href='about:blank'>`（= WPF 版がファイル未選択時に使う値）のまま相対 `src` で mermaid を読むと:

```
svg=0  mermaidDiv=1
```

`<base>` が相対サブリソースの基準になるため、スクリプト自体が読み込まれない。WPF 版では mermaid が `<base>` に影響されない注入方式なので表面化していない差。**ブラウザ版は mermaid の URL を絶対パスで置く必要がある**。

### 5.3 PDF は A4 が一致（PASS）

テンプレートに `@page { size: A4; margin: 18mm 15mm; }` を 1 行足して `--print-to-pdf` を実行。

| | 既存 WPF 版（`doc/sample-markdown-mermaid.pdf`） | ブラウザ印刷経路（今回の実測） |
|---|---|---|
| MediaBox | `[0 0 594.95996 841.91998]` | `[0 0 594.95996 841.91998]` |
| ページ数 | 2 | 2 |
| サイズ | 282,344 B | 361,992 B |

用紙寸法は**一致**（どちらも Chromium の印刷スタックのため）。差分はバイト数のみで、これはフォント埋め込み方式の違いと見られる（原因は未検証）。
失うもの: `SaveFileDialog` で選んだパスへ直接書き出す機能。ブラウザは `window.print()` → ユーザー操作が必須。無人出力が必要ならサーバー側 headless Chrome（§6.1 案 C）が必要。

### 5.4 相対画像・相対リンクは http origin から解決できない（FAIL・negative control 付き）

WPF 版は `<base href='file:///対象ディレクトリ/'>` で本文の相対画像・相対リンクを生かしている。同じことを http サーバー経由でやると:

| base href | `img.naturalWidth` | `currentSrc` |
|---|---|---|
| `file:///C:/work/.../pt/` | **0**（読み込み失敗） | `tiny.png`（解決されず） |
| `http://localhost:5178/pt/`（対照群） | 7（7×5 PNG を取得） | `http://localhost:5178/pt/tiny.png` |

http origin のページは `file://` サブリソースを読めない。つまり**「開いた .md と同じフォルダの画像を表示する」機能は、サーバーを挟まない限り成立しない**。`<input type=file>` で拾った File オブジェクトには絶対パスが付いてこないため、`File System Access API` でフォルダハンドルを取れる Chrome/Edge でも、画像は `URL.createObjectURL()` で 1 枚ずつ差し替える実装になる（この回避策自体は未検証）。

### 5.5 Markdig をブラウザで動かせる（PASS）

- Markdig 1.1.2 の nuspec: `net8.0` / `net10.0` / `netstandard2.1` グループは**依存パッケージゼロ**（`net462`/`netstandard2.0` のみ `System.Memory`）。純マネージド IL なので WASM で動く前提と整合。
- `dotnet new blazorwasm --empty` + Markdig 1.1.2 の復元が `パッケージ 'Markdig' は、プロジェクト のすべての指定されたフレームワークとの互換性があります` で完了。
- `dotnet publish -c Release` 成功（browser-wasm、19.1 秒）。
- Chrome で `http://localhost:5178/` を読むと `#app` が `Hello, world! / Welcome to your new app.` に置換され、**Blazor WASM が起動することを実測**。

### 5.6 転送量（実測）

空の Blazor WASM テンプレート + Markdig の publish 結果（`wwwroot/_framework`、135 ファイル）:

| 種別 | 実測 |
|---|---|
| 生 | 9.23 MB |
| brotli（実際の転送） | **2.77 MB** |
| gzip | 3.56 MB |

内訳（brotli）: `dotnet.native.wasm.br` 953.3 KB / `System.Private.CoreLib.wasm.br` 494.9 KB / `icudt_CJK.dat.br` 243 KB / `Markdig.wasm.br` 149.6 KB / `System.Text.Json.wasm.br` 122 KB / `Microsoft.AspNetCore.Components.wasm.br` 89.2 KB。

これに `mermaid.min.js`（生 3,260.5 KB / gzip 971.6 KB）が載る。案 A の初回ロードは**おおむね 3.7 MB 前後**（brotli 換算の合計と gzip 値から算出。brotli 実測は未取得）。
`InvariantGlobalization=true` にすれば ICU 3 種（brotli 合計 600.6 KB）を落とせるが、日本語カルチャの扱いが変わるため未検証。

### 5.7 Blazor WASM はダブルクリック起動できない（FAIL）

`publish/wwwroot/index.html` を `file://` で読むとローディング表示が残った（`blazorUiHits=0 / loadingPlaceholder=1`）。`index.html` が `<base href="/" />` と `type="importmap"` + ES モジュールに依存するため。**案 A は静的サーバーが必須**（`dotnet run`、静的ホスティング、GitHub Pages 等）。案 B でも ES モジュールを使うと同じ制約が出る。

---

## 6. 実装案の比較

| | 案 A: Blazor WASM（静的） | 案 B: 静的 HTML+JS（Markdig 廃止） | 案 C: ローカルサーバー（Markdig サーバー実行） |
|---|---|---|---|
| Markdown エンジン | Markdig 1.1.2 をそのまま（C#） | markdown-it 等に置換 | Markdig 1.1.2 をそのまま（C#） |
| 出力の再現性 | **現状と一致** | 表・autolink・task list・heading id で差が出る可能性（要パラリティ検査） | **現状と一致** |
| 初回転送量 | 2.77 MB + mermaid ≈ 3.7 MB（実測/算出） | mermaid のみ ≈ 1 MB（gzip 実測） | HTML/CSS/JS のみ（最小） |
| 起動 | 要サーバー（§5.7） | 要サーバー（モジュール化した場合） | 要サーバープロセス |
| ホットリロード | ✗ ポーリング代替のみ | ✗ 同左 | **○ WebSocket で現状と同等** |
| 相対画像 | ✗（§5.4） | ✗（§5.4） | **○ `/file` エンドポイントで解決** |
| PDF | 印刷ダイアログ経由 | 同左 | **○ サーバー headless Chrome で任意パスへ** |
| 既存 C# の流用 | `htmlTemplate` とパイプライン構築部 | 流用なし | 流用範囲が最も広い |
| 難所 | JS interop（`mermaid.run` を `OnAfterRenderAsync` から）、起動時間 | 出力差分の吸収、依存のローカル同梱 | セキュリティ（`localhost` 限定・パストラバーサル対策） |

### 6.1 推奨: 案 C を本体、案 A を配布物に

1. **案 C**（ASP.NET Core 最小ホスト）
   - `GET /render?path=...` が Markdig HTML を返し、静的な `index.html` がそれを表示。`FileSystemWatcher` はそのままサーバーに残し、変更を WebSocket で流す → **ホットリロードと相対画像が両方復旧する**。
   - PDF は `PrintToPdfAsync` の代わりに headless Chrome（`--print-to-pdf`）。§5.3 で用紙が一致することを実証済み。
   - 既存 WPF 版はそのまま残し、「同じ機能のブラウザ版」として併存させられる。
2. **案 A**（Blazor WASM）
   - 案 C で作った C# のレンダラをクラスライブラリに切り出せば、WPF・サーバー・WASM の 3 か所で共有できる。
   - 「サーバーを立ち上げられない端末に配る」用途向け。ホットリロードと相対画像は諦める。

### 6.2 案 B を選ぶ条件

「JS で完結させたい / .NET ランタイムを載せたくない」が明確な要件なら案 B。ただし **Markdig と JS 系パーサの出力差分を検査するハーネスが必須**で、`doc/sample-markdown-mermaid.md` を入力に、WPF 版が生成した HTML との差分（見出しレベル、テーブル構造、コードブロックのクラス名 `language-mermaid`）を照合する手順を先に用意する。`language-mermaid` クラス名が変わるとテンプレートの置換スクリプトが図を拾えなくなる。

### 6.3 CSP の注意（未検証）

現状のテンプレートはインライン `<style>` と `<script>` を使い、mermaid は SVG 内に `<style>` を生成し、`style` 属性を大量に書く。実測した DOM では ` style=` 属性 38 件・`<style>` タグ 2 件（テンプレ 1 + mermaid SVG 内 1）・`<foreignObject>` 24 件だった。したがって CSP は `style-src 'unsafe-inline'` を許す必要があり、`script-src` を詰めるならテンプレのスクリプトを外部ファイル化する。`default-src 'none'` + 許可列挙で外部通信の遮断自体は維持できるが、**この構成で実際に外部読み込みが止まり、かつ図が描画されるかは未検証**。

---

## 7. 移行で失う・変わるもの（一覧）

| 機能 | ブラウザ版での姿 |
|---|---|
| ホットリロード | 案 C で復旧。案 A/B は 1 秒間隔ポーリング or 手動リロード（File System Access API は Chrome/Edge のみ、権限再承認が必要） |
| 相対画像・相対リンク | 案 C で復旧。案 A/B は object URL 回しか不可 |
| `file:///` リンクのトラップ | 案 C で復旧。案 A/B は「カレントフォルダハンドルからの相対」に意味変更 |
| PDF の保存先指定 | 案 C で復旧。案 A/B は印刷ダイアログ経由 |
| 単一 exe 配布 | 静的ファイル群 + 起動スクリプト、または PWA に変更 |
| 対応拡張子 `.mmd/.mermaid` | フェンス化ロジック（`BuildMarkdownForPreview`）を移植すれば維持 |

---

## 8. 副次発見: ドキュメントと実装の乖離

実装調査中、既存ドキュメント 3 か所が現行コードと食い違っていた。ブラウザ化の設計前に直しておきたい。

1. `doc/viewer-development-guide.md` §5.3・§11.1 は「mermaid を一時フォルダへ展開して `script src` で読む」と記載。現行コードは `LoadMermaidScriptFromResource()` の全文を `AddScriptToExecuteOnDocumentCreatedAsync` で注入しており、**一時ファイルは作っていない**。
2. 同 §7.4 は `IsMarkdownLikeFile` を参照するが、未コミット変更で `IsSupportedInputFile` に改名済み（存在しないメソッド名）。
3. `doc/viewer-user-manual.md` §9 の対応拡張子が `.md / .markdown / .txt` の 3 種。コードは `.mmd` `.mermaid` も受け付ける（`IsSupportedInputFile`）。

---

## 9. 未検証リスト

- Blazor WASM の実機起動時間・初回描画までの ms（headless の仮想時間では測れない）
- Firefox / Safari の動作（File System Access API、`@page` の効き、印刷 PDF の用紙）
- CSP `default-src 'none'` + `'unsafe-inline'` 構成での mermaid 描画可否
- File System Access API による相対画像の object URL 差し替え
- `InvariantGlobalization=true` が日本語本文の表示に与える影響
- 案 C の `--print-to-pdf` 出力と `PrintToPdfAsync` 出力の見た目差分（用紙一致のみ実証）

---

## 10. 検証記録（実施時刻 JST・証跡）

いずれも `.qwen/tmp/` 配下のスクラッチで、**成果物ではない**。そのまま削除してよい（`.gitignore` に `.qwen/` が無いので `git status` には出てくる）。

| 時刻 | 実施内容 | 証跡 |
|---|---|---|
| 22:06:10〜22:06:27 | Markdig 1.1.2 でテンプレ再現 → HTML 生成（1,731 B → 4,193 B） | `.qwen/tmp/portcheck/Program.cs` / `out.html` |
| 22:06:44 | Chrome headless（base=about:blank）→ `svg=0` | `.qwen/tmp/portcheck/dom.html`（4,310 B） |
| 22:08:13 | Chrome headless（base=実ディレクトリ）→ `mermaid=object svg=1 paths=10` | `dom2.html`（17,095 B） |
| 22:08:14 | スクリーンショット 1200×2000 | `shot.png`（142,917 B） |
| 22:09:18 | `@page A4` + `--print-to-pdf` → MediaBox 594.96×841.92 / 2 ページ | `out3.pdf`（361,992 B） |
| 22:09:37〜22:17:10 | Blazor WASM 雛形 + Markdig、`dotnet publish` 成功 | `.qwen/tmp/bw/publish/` |
| 22:17:26 | 転送量測定（生 9.23 MB / brotli 2.77 MB / gzip 3.56 MB） | `.qwen/tmp/bw/measure.ps1` |
| 22:18 | `dotnet build MarkdownViewerDev.sln -c Debug` 成功 | — |
| 22:19:53〜22:20:01 | 起動試験（`file://` 失敗 / `http://` 成功） | `dom-file.html` / `dom-http.html` |
| 22:21:29〜22:21:30 | `file://` base の画像解決試験（naturalWidth 0 / 対照 7） | `dom-basefile.html`（542 B）/ `dom-basehttp.html`（534 B） |

使用ブラウザ: Google Chrome 157.0.8103.51 / 実行フラグ: `--headless=new --disable-gpu --no-sandbox --virtual-time-budget=25000`
