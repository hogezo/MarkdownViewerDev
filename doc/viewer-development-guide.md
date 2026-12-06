# Markdown/Mermaid Viewer デベロップガイド

## 1. この文書の目的
この文書は、Markdown/Mermaid Viewer のソースコードを修正・拡張する開発者向けガイドです。現在の実装方針、変更時の注意点、ビルドと配布手順をまとめています。

## 2. 対象プロジェクト
- ソリューション: MarkdownViewerDev.sln
- アプリ本体: MarkdownViewer
- 開発環境: Windows 11, .NET SDK, WPF

## 3. 現在の主要機能
- Markdown レンダリング
- Mermaid 図の描画（オフライン、埋め込みリソースから読み込み）
- Markdown ファイルの読み込み
  - ドラッグ＆ドロップ
  - ファイルダイアログ
  - `file:///` リンク
- PDF 出力（A4）
- HTML 出力（自己完結・Mermaid は SVG 焼き込み・相対画像は base64 埋め込み、§5.9）
- ホットリロード（ファイル保存検知）
- 外部リンククリック時の既定ブラウザ起動
- WebView2 内の http/https リソース通信ブロック
- 本文に書かれた生 HTML のエスケープ表示と、リンクのスキーム制限（§5.6）

## 4. 主要ファイル
- MainWindow の UI 定義: MarkdownViewer/MainWindow.xaml
- ビューア本体ロジック: MarkdownViewer/MainWindow.xaml.cs
- HTML 書き出しロジック: MarkdownViewer/HtmlExporter.cs（§5.9）
- ブラウザ用変換ツール: tools/mdview.cs（§5.9 のロジックを複製している）
- プロジェクト設定: MarkdownViewer/MarkdownViewer.csproj
- Mermaid スクリプト素材: MarkdownViewer/Assets/mermaid.min.js

## 5. 実装構成の概要
### 5.1 UI レイヤー
MainWindow.xaml は、メニューと WebView2 を持つシンプルな1画面です。

### 5.2 レンダリングレイヤー
MainWindow.xaml.cs で Markdig により Markdown を HTML 化し、テンプレート HTML に差し込んで WebView2 に表示します。

### 5.3 Mermaid
`mermaid.min.js` は埋め込みリソース（`MarkdownViewer.Assets.mermaid.min.js`）としてアセンブリ内に含めます。起動時に `LoadMermaidScriptFromResource()` で全文を取り出し、`CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync()` で**ドキュメント生成時に実行されるスクリプトとして登録**します。CDN は使いません。

- 一時ファイルへの展開は行いません（旧方式の名残が §11.1 に残っていたため、2026-11-28 に実装へ合わせて更新）。
- `AddScriptToExecuteOnDocumentCreatedAsync` の登録は環境単位で有効なので、`NavigateToString` のたびに 3,338,725 B のスクリプトが再実行されます。ホットリロードを多用する場合のコストは未測定です。
- mermaid 本体の HTML 内での当たり方は `MainWindow.xaml.cs` の `htmlTemplate` 内のスクリプト（`code.language-mermaid` → `div.mermaid` 変換 → `mermaid.run`）が決めます。

補足:
- 「スクリプト全文を HTML へ埋め込み」方式は NavigateToString のサイズ制限で起動直後に例外終了する場合があるため、現在は採用していません。

### 5.6 本文の生 HTML とリンクの扱い
Markdig は既定で、Markdown 本文に書かれた生の HTML（`<script>`、`<img onerror>`、`<iframe>` など）を**そのまま出力 HTML へ流し込みます**。実測（HEAD 版でプローブ用 .md を変換）: `<img src=x onerror` 1 件・`<script>document.title` 1 件・`<iframe` 1 件・`<div onclick` 1 件が素通り。

そこで `RenderBodyHtml()` で次の 2 手をかけています。

1. **生 HTML は描画せず文字列として出す**。`HtmlRenderer.ObjectRenderers` から `HtmlBlockRenderer` と `HtmlInlineRenderer` を除去し、`EscapedHtmlBlockRenderer` / `EscapedHtmlInlineRenderer`（`WriteEscape` を呼ぶだけ）を差し込みます。
   - `HtmlRenderer.EnableHtmlEscape = true` を立てるだけの案は**差分ゼロでした**（プローブの 8 項目すべて変化なし）。このプロパティは生 HTML をエスケープしません。
2. **リンクのスキーム制限**。`HtmlRenderer.LinkRewriter` に `SanitizeLink()` を渡します。`Uri.TryCreate(url, UriKind.Absolute)` が失敗するか `IsFile` ならそのまま（相対リンク・断片・Windows パスを通すため）。absolute になったら `AllowedLinkSchemes`（http/https/file/mailto/tel）に無ければ `#` へ書き換えます。画像 `src` も `LinkInline` 経由なので同じ経路で無効化されます。

`tools/mdview.cs` にも同じ 2 手を入れてあります（ブラウザ出力との 1:1 対応がこのツールの目的なので、片方だけ変えると差分検査が壊れます）。

### 5.7 ナビゲーション許可（WebView2 側）
`WebView_NavigationStarting` は http/https を外部ブラウザへ逃がし、file: を自前で開いたあと、残りを `AllowedNavigationSchemes`（about/mailto/tel）で判定してそれ以外を `Cancel` します。

実測しておくことが 2 つあります（2026-11-28、WebView2 ハーネス）。

- **`NavigateToString` は `NavigationStarting` に `data:text/html;charset=utf-8;base64,…`（`NavigationKind=NewDocument`）として見えます。** 素朴な許可リストだと自アプリの初期描画をキャンセルして空白画面になります（実測 `cancelled=True`、`title=""`）。そのため冒頭で `NewDocument` + `data:text/html` を除外しています。
- **`javascript:` の遷移は `NavigationStarting` に現れません**（クリックしてもイベント件数が増えない）。対照では `liveJsLink=true` からクリックで文書が置換され `title` が `"probe-title"` → `""` になったので、**このイベントで `javascript:` は止められません**。実効手段は §5.6 の href 無効化です。

### 5.8 ドロップの受け（降ろす場所で経路が 2 つに分かれる）
2026-11-28 に OLE ドロップ注入ハーネス（別プロセスから `SendInput` で実マウス移動＋離鍵し、`DragDrop.DoDragDrop` を実ウィンドウ上で完結させる）で実測しました。

| 降ろした場所 | 実際に通る経路 | 実測結果 |
| --- | --- | --- |
| WebView2 の描画領域（`Chrome_RenderWidgetHostHWND`） | `CoreWebView2.NewWindowRequested`（`uri=file:///…`、`IsUserInitiated=True`） | `NavigationStarting` / `NavigationCompleted` は **0 件**。`effects=Copy` |
| WPF が描画する領域（下のドロップバー） | `Window_DragOver` → `Window_Drop` → `LoadMarkdownFile` | `effects=Copy`、タイトルが `Markdown/Mermaid Viewer - <file name>` |

- **WebView2 領域へのドロップは「別ウィンドウ要求」になります。** ハンドラを付けないと要求は握り潰され、何も起きませんでした（タイトル変化なし、その pid の可視トップレベルウィンドウは 1 枚のみ、スクリーンショットは Welcome 画面のまま）。`WebView_NewWindowRequested` で `e.Handled = true` にしてから `file:` を `LoadMarkdownFile` へ渡すため、メニューで開いた時と同じ装飾表示になります。
- **ナビゲーション経路の復旧処理は不要なので削除しました。** `NavigationStarting` が `file:` を `Cancel` + `LoadMarkdownFile` しているため、`NavigationCompleted` の `Source` を見て読み直す経路は発火しません（実測 0 件）。
- **Chromium に `file:` の `.md` を通すとプレーンテキストビューで描画します**（`CoreWebView2.Navigate("file:///…md")` の対照で `NavigationCompleted success=True`、`Source=file:///…md`）。上の 2 手（`NavigationStarting` の Cancel と `NewWindowRequested` の Handled）は、このテキストビューが現れるのを同時に止めています。
- **WebView2 側だけでドロップを握る実装は取れません。** ドロップターゲットは `msedgewebview2.exe`（別プロセス）が登録しており、自プロセスからの `RevokeDragDrop` は `0x8001010E` を返します。
- **`AllowExternalDrop = false` は禁止カーソルになるだけ**で、親ウィンドウの `DragOver` / `Drop` も呼ばれません（実測）。既定値 `true` のままにしてください。
- WPF 側にドロップを受けさせるため、ウィンドウ下部に **ドロップバー**（`MainWindow.xaml` の 3 行目 Grid）を置いてあります。メニューバーと同じように WPF が描画する領域です。


### 5.4 ホットリロード
FileSystemWatcher で対象ファイル変更イベントを監視し、保存検知時に再読み込みを行います。

### 5.5 PDF 出力
WebView2 の PrintToPdfAsync を利用し、MediaSize を Custom、PageWidth と PageHeight を A4 相当に固定します。

### 5.9 HTML 書き出し（自己完結 HTML）
メニュー「ファイル > HTML保存...」と `tools/mdview.cs --standalone` の経路は 2 つあります。どちらも `HtmlExporter`（`MarkdownViewer/HtmlExporter.cs`）で仕上げます。

| 経路 | DOM の取り出し | 実装 |
| --- | --- | --- |
| アプリ | 表示中の WebView2 から `HtmlExporter.SerializeDomScript`（`cloneNode(true)` → `script` / `base` 除去 → `outerHTML`） | `MainWindow.ExportCurrentDocumentAsync` |
| CLI | headless の Edge / Chrome に `--dump-dom`（`--virtual-time-budget=25000`） | `tools/mdview.cs` の `RunHeadlessDomDumpAsync` |

`HtmlExporter.Finalize` が次を行います。

1. `<script>` と `<base>` の除去（開いたときに JS が走らず、ネットワークにも行かない）
2. `<!DOCTYPE html>` の付与
3. 相対画像の base64 埋め込み（`InlineLocalImages`）。http/https とファイルが無い画像はそのまま残し、件数を `InlinedImages` / `MissingImages` で返す
4. `class` に `mermaid` を持つ div のうち直後に `<svg>` が続かない数を数えて `UnrenderedMermaidBlocks` として返す（アプリは警告ダイアログ、CLI は `unrenderedMermaid=N`）

注意点:

- **`tools/mdview.cs` は .NET 10 のファイルベースアプリなので、他のソースファイルを読み込めません。** そのため `HtmlExporter` と同じロジックが `tools/mdview.cs` 内に複製されています（`static class HtmlExport`）。**片方を変えたらもう片方も直してください。** 直さないままにすると CLI とアプリで出力が食い違い、差分検査が壊れます。
- **Mermaid の描画完了は同期的には待ちません。** `mermaid.run` は非同期なので、`HtmlExporter.MermaidProgressScript`（`.mermaid` の総数と `<svg>` を描き終えた数）を 200 ms 間隔でポーリングし、15 s で打ち切ります。
- **`CoreWebView2.ExecuteScriptAsync` の戻り値は JSON の「文字列」です。** `JSON.stringify({...})` を返すスクリプトでも `"{\"total\":1,\"done\":1}"` と二重にエンコードされるため、一度 `string` にデシリアライズしてからパースします（ここを素通しにすると `JsonException` で落ちます。2026-12-06 に実際に踏みました）。
- **`<base href>` は出しません。** 保存した 1 ファイルだけをどこへ置いても開けるためです。相対画像は base64 で埋め込むので `<base>` が要りません。
- アプリ経路では `currentMarkdownDirectory`（`LoadMarkdownFile` で設定）を相対画像の解決元にします。ファイルを開いていない間は `null` で、埋め込みは行われません。

## 6. 変更時の設計ルール
- オフライン要件を優先し、外部 CDN 依存は追加しない
- WebView2 内での外部通信許可を安易に緩めない
- 新規機能は既存メニュー構成へ統合し、1画面構成を維持する
- 例外処理はユーザーが原因を判断できるメッセージを出す
- 文字コードは UTF-8 を前提に扱う
- 本文の生 HTML とリンクの扱いは Markdown → HTML の生成側で決める。WebView2 の `NavigationStarting` では `javascript:` を検出できない（§5.7）
- WebView2 領域へのドロップは `NewWindowRequested` で受ける。`NavigationStarting` / `NavigationCompleted` では受け取れない（§5.8）
- 描画方針を変えるときは `MainWindow.xaml.cs` と `tools/mdview.cs` を同時に変える（片方だけ変えるとブラウザ出力との差分検査が無効になる）
- HTML 書き出しの仕上げ（`script` / `base` の除去・base64 埋め込み・未描画 Mermaid の数え上げ）は `HtmlExporter` に集約してあります。`tools/mdview.cs` 内の複製も必ず同時に直してください（§5.9）

## 7. よくある改修ポイント
### 7.1 Markdown スタイル変更
MainWindow.xaml.cs の HTML テンプレート内 style を修正します。

### 7.2 Mermaid 初期化オプション変更
MainWindow.xaml.cs の mermaid.initialize 設定を調整します。

### 7.3 PDF の余白や向き変更
PrintSettings の各プロパティを変更します。

### 7.4 対応拡張子の追加
`IsSupportedInputFile` の判定を更新します。`.mmd` / `.mermaid` は `IsMermaidFile` に分離してあり、`LoadMarkdownFile` 内の `BuildMarkdownForPreview` で mermaid フェンスへ包んでいます。拡張子を足したら、`OpenFileMenuItem_Click` のダイアログフィルタ・`tools/mdview.cs` の拡張子判定・取扱説明書 §10 の一覧も同じにしてください（3 者の不一致がこの文書の旧記述で実際に起きました）。

### 7.5 HTML 書き出しの挙動変更
`HtmlExporter.Finalize` の手順（§5.9）を変えます。`tools/mdview.cs` 内の `HtmlExport` クラスも同時に直してください。CLI 側は headless ブラウザの `--dump-dom` を使うため、アプリ側のようにライブ DOM を直接叩くことはできません（Mermaid の描画完了待ちも `--virtual-time-budget` に任せています）。

## 8. ビルド手順
プロジェクトルートで以下を実行します。

1. dotnet restore
2. dotnet build MarkdownViewerDev.sln

Release は csproj の条件付きプロパティで `RuntimeIdentifier=win-x64` / `SelfContained=true` / `PublishSingleFile=true` / `IncludeNativeLibrariesForSelfExtract=true` になります。

- `dotnet build MarkdownViewerDev.sln -c Release` は**単一ファイルになりません**（実測 2026-11-28: `bin\Release\net10.0-windows\win-x64\` に 252 ファイル / 136.5 MB、`MarkdownViewer.exe` は 162,304 B の apphost）。単一 exe は §9 の `dotnet publish` でのみ生成されます。

## 9. 単一 exe 配布手順
1. dotnet publish MarkdownViewer/MarkdownViewer.csproj -c Release -o release
2. `release\MarkdownViewer.exe` を zip にしてコミットする → **`release\MarkdownViewer-win-x64.zip`**
   - exe 本体は 144,706,866 B（138.0 MiB・2026-12-06 実測）で **GitHub の 1 ファイル 100 MiB 制限を超える**ため git 除外。zip は 60,382,727 B（57.6 MiB）で収まります
   - `.gitignore` は `/release/*` で除外し `!/release/MarkdownViewer-win-x64.zip` だけ戻します（`/release/` とディレクトリ自体を除外すると、配下の再包含指定は効きません）
   - `.gitattributes` の `*.zip binary` で、`core.autocrlf=true` でも改行変換されないようにします
3. 受け取り側は zip を解凍して `MarkdownViewer.exe` を実行する（1 ファイルで自己完結）

補足:
- 実行時に必須でない .pdb や XML ドキュメントが出力される場合があります。
- 必要に応じて csproj の publish 設定で除外を検討してください。
- **配布前に exe の更新日時を確認してください。** 旧配布先 `MarkdownViewer\bin\Release\publish-single\` は 2026-04-05 00:06 の exe のまま更新されておらず、そのまま配ると修正入りの Debug 版より古い binaries になっていました。配布先を `release\` に一本化し、旧配布物（`publish-single\`、`package-min\`、`package-min-runtime\`、`MarkdownViewer-win-x64-*.zip` 2 本、計 590,330,212 B）は 2026-11-28 に削除済みです。
- 実行時に `MarkdownViewer.exe.WebView2`（WebView2 のユーザーデータ）が **exe と同じフォルダに作られます**。書き込めない場所（Program Files 等）に置く場合は配置場所を変えるか、ユーザーデータフォルダを指定してください。
- `SelfContained=true` なので .NET ランタイムは不要です。空のフォルダへ exe 1 個だけコピーして起動できることを実測しています（2026-11-28、窓が出るまで 1.0 s、ドロップ表示も動作）。**WebView2 Runtime は自己完結に含まれないため、配布先マシンに別途必要です（未検証・前提）**。

### 9.1 実測（2026-11-28）

| 項目 | 実測値 |
| --- | --- |
| `dotnet build -c Release` | 成功 / 警告 0 / エラー 0 / 経過 5.73 s（09:06） |
| `dotnet publish -c Release`（既定出力） | 成功 / `bin\Release\net10.0-windows\win-x64\publish\MarkdownViewer.exe` 144,690,482 B（09:06） |
| `dotnet publish -c Release -o ...\publish-single` | 成功 / 144,690,482 B（09:09） |
| `release\MarkdownViewer.exe` | 144,690,482 B（09:09 ビルド、09:17 配置）/ `git check-ignore -v` で `.gitignore:7:/release/*` にマッチ（git 除外） |
| `release\MarkdownViewer-win-x64.zip` | 60,380,973 B（09:26）/ `check-ignore` は `.gitignore:8:!/release/MarkdownViewer-win-x64.zip` にマッチ＝**追跡対象** / 圧縮 6.7 s |
| zip からの復元 | `Expand-Archive` で 144,690,482 B がそのまま出て、窓表示 1.0 s・`effects=Copy`・タイトル変化（09:27） |
| 単一 exe の窓表示 | 起動から 1.0 s（5 回実測: 1.0 / 0.5 / 1.0 / 1.0 / 1.0 s） |
| 単一 exe へのドロップ | 表示領域・ドロップバーとも装飾表示。Mermaid は SVG 箱線図として描画（スクリーンショット確認）。`release\` 版でも `effects=Copy` → タイトル変化（09:17） |

### 9.2 実測（2026-12-06・HTML 保存機能追加後の再 publish）

| 項目 | 実測値 |
| --- | --- |
| `dotnet publish -c Release -o release` | 成功（17:17:50） |
| `release\MarkdownViewer.exe` | 144,706,866 B（138.0 MiB） |
| `release\MarkdownViewer-win-x64.zip` | 60,382,727 B（57.6 MiB・解凍後 144,706,866 B・エントリ 1 個） |
| Release アセンブリに新しいメンバが入っているか | `SaveHtmlMenuItem_Click` / `ExportCurrentDocumentAsync` / `WaitForMermaidRenderingAsync` / `HtmlExporter` がすべて検出 |

HTML 書き出し機能の検証記録（検査項目・negative control・見つかったバグ）は README の「検証記録（HTML 保存の追加、2026-12-06 JST）」にまとめてあります。

## 10. 動作確認チェックリスト
- .md ファイルをドラッグ＆ドロップして表示できる（表示領域とドロップバーの両方。§5.8）
- メニューからファイルを開ける
- mermaid コードブロックが図として表示される
- 外部リンククリックで既定ブラウザが起動する
- ファイル上書き保存でプレビューが更新される
- PDF 保存で A4 サイズの PDF が出力される
- HTML 保存で `<script>` / `<base>` を含まず、Mermaid が `<svg>` として残り、相対画像が `data:image/...;base64,` になる（§5.9）
- オフライン環境で表示機能が成立する
- 本文に `<script>` を書いた .md を開くと、実行されず書いたとおりの文字列として表示される
- `javascript:` / `data:` のリンクを押しても何も起きない（出力 HTML の `href` が `#` になっている）
- 相対リンク（同じフォルダの画像など）と `mailto:` は従来どおり機能する

HTML 生成までを自動化する場合は、`tools/mdview.cs` が同じテンプレートと変換を再現しているので、生成 HTML に対して検査を回せます。README の検証記録にある headless Chrome 検査（`svg=1`・`<path>` 10 本など）がそのまま使えます。

## 11. トラブルシュート
### 11.1 Mermaid が表示されない
- 埋め込みリソース名（`MarkdownViewer.Assets.mermaid.min.js`）が一致しているか確認
- `AddScriptToExecuteOnDocumentCreatedAsync` の登録が完了しているか確認（`EnsureCoreWebView2Async` の完了後に行っている）
- `htmlTemplate` 内の `code.language-mermaid` → `div.mermaid` 変換と `mermaid.run` が走っているか確認
- ビルド後の例外メッセージを確認

### 11.2 PDF が出力できない
- ファイル保存先に書き込み権限があるか確認
- WebView2 ランタイムの利用可否を確認

### 11.3 ホットリロードが効かない
- 監視対象ファイルと表示中ファイルが同一か確認
- エディタの保存方式（原子書き換え）によるイベント差分を確認

### 11.4 HTML 保存で Mermaid が図にならない
- 「Mermaid 図 N 件を描画済み SVG として埋め込めませんでした」という警告が出る場合、`HtmlExporter.CountUnrenderedMermaidBlocks` が `class` に `mermaid` を持つ div の直後に `<svg>` を見つけられなかった状態です。ソースコードのまま保存されるので図は消えていません
- CLI の `--standalone` は headless の Edge / Chrome を `Program Files` → `Program Files (x86)` → `%LOCALAPPDATA%` の順に探します。見つからない場合は終了コード 2 で終わるため、`--browser <path>` で指定してください
- Mermaid の描画待ちは 15 s 上限です。大きな図では `MainWindow.WaitForMermaidRenderingAsync` の `timeoutMilliseconds` を上げてください

### 11.5 HTML 保存で画像が埋め込まれない
- 相対画像の解決元は開いた `.md` のフォルダです（`currentMarkdownDirectory`）。ファイルを開いていない状態では埋め込みません
- 埋め込み対象外: `data:` URI、`#` 始まり、`//` 始まり、http/https の絶対 URL。これらはそのまま残ります。ファイルが存在しない相対画像もそのまま残りますが、`MissingImages` に数えられます

## 12. 将来拡張の候補
- PDF の詳細設定 UI（余白、縦横、ヘッダー）
- 目次ジャンプ
- テーマ切替
- 最近開いたファイル履歴
