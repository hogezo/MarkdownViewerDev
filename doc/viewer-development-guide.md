# Markdown/Mermaid Viewer デベロップガイド

## 1. この文書の目的
この文書は、Markdown/Mermaid Viewer のソースコードを修正・拡張する開発者向けガイドです。現在の実装方針、変更時の注意点、ビルドと配布手順をまとめています。

## 2. 対象プロジェクト
- ソリューション: MarkdownViewerDev.sln
- アプリ本体: MarkdownViewer
- 開発環境: Windows 11, .NET SDK, WPF

## 3. 現在の主要機能
- Markdown レンダリング
- Mermaid 図の描画（オフライン、埋め込みリソースから一時ファイルへ展開して読み込み）
- Markdown ファイルの読み込み
  - ドラッグ＆ドロップ
  - ファイルダイアログ
- PDF 出力（A4）
- ホットリロード（ファイル保存検知）
- 外部リンククリック時の既定ブラウザ起動
- WebView2 内の http/https リソース通信ブロック

## 4. 主要ファイル
- MainWindow の UI 定義: MarkdownViewer/MainWindow.xaml
- ビューア本体ロジック: MarkdownViewer/MainWindow.xaml.cs
- プロジェクト設定: MarkdownViewer/MarkdownViewer.csproj
- Mermaid スクリプト素材: MarkdownViewer/Assets/mermaid.min.js

## 5. 実装構成の概要
### 5.1 UI レイヤー
MainWindow.xaml は、メニューと WebView2 を持つシンプルな1画面です。

### 5.2 レンダリングレイヤー
MainWindow.xaml.cs で Markdig により Markdown を HTML 化し、テンプレート HTML に差し込んで WebView2 に表示します。

### 5.3 Mermaid
mermaid.min.js は埋め込みリソースとしてアセンブリ内に含め、起動時に一時フォルダへ展開したファイルを script src で読み込みます。CDN は使用しません。

補足:
- 以前の「スクリプト全文を HTML へ埋め込み」方式は NavigateToString のサイズ制限で起動直後に例外終了する場合があるため、現在は採用していません。

### 5.4 ホットリロード
FileSystemWatcher で対象ファイル変更イベントを監視し、保存検知時に再読み込みを行います。

### 5.5 PDF 出力
WebView2 の PrintToPdfAsync を利用し、MediaSize を Custom、PageWidth と PageHeight を A4 相当に固定します。

## 6. 変更時の設計ルール
- オフライン要件を優先し、外部 CDN 依存は追加しない
- WebView2 内での外部通信許可を安易に緩めない
- 新規機能は既存メニュー構成へ統合し、1画面構成を維持する
- 例外処理はユーザーが原因を判断できるメッセージを出す
- 文字コードは UTF-8 を前提に扱う

## 7. よくある改修ポイント
### 7.1 Markdown スタイル変更
MainWindow.xaml.cs の HTML テンプレート内 style を修正します。

### 7.2 Mermaid 初期化オプション変更
MainWindow.xaml.cs の mermaid.initialize 設定を調整します。

### 7.3 PDF の余白や向き変更
PrintSettings の各プロパティを変更します。

### 7.4 対応拡張子の追加
IsMarkdownLikeFile の判定を更新します。

## 8. ビルド手順
プロジェクトルートで以下を実行します。

1. dotnet restore
2. dotnet build MarkdownViewerDev.sln

## 9. 単一 exe 配布手順
1. dotnet publish MarkdownViewer/MarkdownViewer.csproj -c Release -o MarkdownViewer/bin/Release/publish-single
2. 出力先の MarkdownViewer.exe を配布

補足:
- 実行時に必須でない .pdb や XML ドキュメントが出力される場合があります。
- 必要に応じて csproj の publish 設定で除外を検討してください。

## 10. 動作確認チェックリスト
- .md ファイルをドラッグ＆ドロップして表示できる
- メニューからファイルを開ける
- mermaid コードブロックが図として表示される
- 外部リンククリックで既定ブラウザが起動する
- ファイル上書き保存でプレビューが更新される
- PDF 保存で A4 サイズの PDF が出力される
- オフライン環境で表示機能が成立する

## 11. トラブルシュート
### 11.1 Mermaid が表示されない
- 埋め込みリソース名が一致しているか確認
- 一時フォルダへの書き込み権限があるか確認
- ビルド後の例外メッセージを確認

### 11.2 PDF が出力できない
- ファイル保存先に書き込み権限があるか確認
- WebView2 ランタイムの利用可否を確認

### 11.3 ホットリロードが効かない
- 監視対象ファイルと表示中ファイルが同一か確認
- エディタの保存方式（原子書き換え）によるイベント差分を確認

## 12. 将来拡張の候補
- PDF の詳細設定 UI（余白、縦横、ヘッダー）
- 目次ジャンプ
- テーマ切替
- 最近開いたファイル履歴
