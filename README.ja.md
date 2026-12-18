# DiffusionDeck

[English](README.md) | **日本語** · [使い方・Tips (JA)](Tips.ja.md) | [User Guide & Tips (EN)](Tips.md)

**DiffusionDeck** は、**ASP.NET Core Blazor Server** と **.NET 10** で構築された、AI 生成画像・動画向けのクロスプラットフォーム対応・ブラウザベース メタデータインデクサ兼ギャラリービューアです（Linux / Windows / macOS）。

本プロジェクトは [RupertAvery/DiffusionToolkit](https://github.com/RupertAvery/DiffusionToolkit) のハードフォークとして誕生し、スキャン・メタデータ解析・ComfyUI ワークフロー解析・SQLite データベース基盤を活用しつつ、Windows 専用の WPF UI をクロスプラットフォームな WebUI（`DiffusionDeck.Web`）へと置き換えています。

> 詳しい使い方、検索クエリ構文、ComfyUI ノードフィルタ、キーボードショートカットについては [Tips.ja.md](Tips.ja.md)（[英語版: Tips.md](Tips.md)）を参照してください。

---

## 主な機能

- **メディアのインデックス化 & 閲覧**: 画像（`PNG`、`JPG/JPEG`、`WebP`）および動画（`MP4`、`WebM`）に埋め込まれた生成メタデータ（A1111、ComfyUI、NovelAI、InvokeAI、Fooocus、SwarmUI、`.txt` サイドカー等）をスキャンして高速検索できます。
- **動画サポート**: HTTP Range シーク対応の HTML5 `<video>` 再生、`ffmpeg` による WebP サムネイル生成、`ffprobe` によるメタデータ補完、専用の **動画（Videos）** ビューを備えています。
- **リアルタイムフォルダ監視**: デバウンスと書き込み完了チェックを備えた `FileSystemWatcher` により、生成直後のファイルを自動取り込みし、監視フォルダ内のリネームや移動時もお気に入り・評価・タグを保持します。
- **高度な検索 & フィルタリング**:
  - 全文検索、詳細フィルタフォーム（サイズ、縦横比、Steps、CFG、サンプラー、モデル名／ハッシュ、シード範囲、作成日範囲、メディア種別、評価、Aesthetic スコア、各種フラグ）。
  - **ComfyUI ノード単位フィルタ**: 特定の ComfyUI ノード名・入力プロパティ・値で `AND` / `OR` / `NOT` 検索、`*` ワイルドカード、DB オートコンプリート、メタデータパネルからのワンクリックフィルタに対応。
  - **保存クエリ**: 複雑な検索・フィルタ条件をサイドバーに保存し、名前変更や再適用ができます。
- **整理機能 & 一括操作**:
  - お気に入り、1〜5 段階評価、NSFW フラグ＆ぼかし切替、キーワードによる NSFW 自動判定、削除候補ステージング。
  - アルバム、カスタムタグ（`AND` / `OR` 一致切替）、階層型のフォルダツリー表示。
  - 複数選択（`Ctrl` / `Shift` / チェックボックス）と一括操作バーによる評価・タグ付け・アルバム登録・コピー／移動・ごみ箱移動。
  - 最近使ったフォルダへのクイックコピー／移動、および **見つからないファイル管理** による欠損検出・復元・DB 整理。
- **プロンプト集計 & モデル管理ページ**:
  - `/prompts`: プロンプト、ネガティブプロンプト、ComfyUI プロンプトの出現集計と類似度フィルタ検索。
  - `/models`: ローカルの Checkpoint / LoRA フォルダスキャン、ComfyUI `extra_model_paths.yaml` の取り込み、SHA256 ハッシュ計算、Civitai からのメタデータ＆プレビュー同期（`civitai.red` フォールバック、動画プレビュー対応）。
- **ライトボックスプレビュー**: キーボードショートカット対応の全画面プレビュー（`←`/`→` 移動、`F` お気に入り、`1`–`5` 評価、`N` NSFW、`X` 削除候補、`Z` ズーム、`Esc` 閉じる）。
- **多言語 UI**: 英語（`en-US`）と日本語（`ja-JP`）を内蔵し、トップバーから即座に切り替えられます。
- **Linux デスクトップ連携**: サーバー側フォルダ選択ダイアログ、OS ごみ箱移動（`gio trash` / FreeDesktop Trash）、ファイルマネージャで表示（`gdbus` / `xdg-open`）に対応。
- **MIT 互換の画像処理パイプライン**: サムネイル生成と画像デコードに `SkiaSharp` を採用しています（`SixLabors.ImageSharp` や `System.Drawing.Common` は不使用）。

---

## 動作要件

- **配布リリース版は .NET ランタイム不要**: 公式リリースアーカイブは自己完結型（`--self-contained true`）として配布されるため、.NET をインストールせずにそのまま起動できます。
- **[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** *（ソースからの開発・デバッグ時のみ）*: ソースコードからビルド・開発・デバッグを行う場合のみインストールしてください。
- **任意（動画サポート推奨）**: `PATH` 上で利用可能な `ffmpeg` および `ffprobe`
- **任意（Linux デスクトップ連携）**: `gio`（OS のごみ箱へ移動）および `xdg-open` / `gdbus`（ファイルマネージャで表示）

---

## 実行とビルド

### クイックスタート（配布リリース版）

1. **GitHub Releases** からお使いの OS 向けアーカイブ（`DiffusionDeck.vX.XX.<os>.zip`）をダウンロードして展開します。
2. 各 OS 用の起動スクリプトから DiffusionDeck を起動します：
   - **Windows**: `start.bat` をダブルクリック（またはコマンドプロンプト／PowerShell から `start.bat` を実行）
   - **Linux**: `./start.sh` を実行
   - **macOS**: `start.command` をダブルクリック（またはターミナルで `./start.command` を実行）

起動スクリプトは `http://127.0.0.1:5050`（環境変数 `DIFFUSION_DECK_URL` で変更可能）でサーバーを起動し、自動的に `--open-browser` を渡すため、準備が整い次第既定のブラウザが開きます。実行ファイルやランタイム一式は `app/` サブフォルダ内に整理されています。ブラウザを自動で開かずに起動したい場合は、スクリプトに `--no-open-browser` を渡す（例: `./start.sh --no-open-browser`）か、`./app/DiffusionDeck.Web` を直接実行してください。

> **macOS 初回起動時の注意（Gatekeeper）**: 配布版の macOS バイナリは Apple の公証（Notarization）を受けていないため、ブラウザ経由でダウンロードすると実行ファイルや同梱の `.dylib` に隔離属性が付与されます。初回起動前に、展開したフォルダに対してターミナルで以下のコマンドを1回実行すると、フォルダ内の隔離属性を一括で解除できます：
>
> ```bash
> xattr -dr com.apple.quarantine DiffusionDeck.vX.XX.osx-arm64
> ```

### ソースからのビルド（開発・デバッグ向け）

```bash
git clone https://github.com/yasuO-z/DiffusionDeck.git
cd DiffusionDeck
dotnet build DiffusionDeck.Web/DiffusionDeck.Web.csproj
```

### ソースからの起動

```bash
dotnet run --project DiffusionDeck.Web/DiffusionDeck.Web.csproj -- --urls http://127.0.0.1:5050
```

起動後、ブラウザで `http://127.0.0.1:5050` を開きます（`--open-browser` を付けると自動で開きます）。

### 自己完結型リリースの手動ビルド

```bash
dotnet publish DiffusionDeck.Web/DiffusionDeck.Web.csproj -c Release --self-contained true -o ./publish
./publish/DiffusionDeck.Web --urls http://127.0.0.1:5050
```

### CLI オプション & 環境変数

| オプション / 環境変数 | 説明 |
| --- | --- |
| `--urls <url>` | 待受 URL（例: `http://127.0.0.1:5050`。ASP.NET Core の既定は `http://localhost:5000`） |
| `--open-browser`, `--browser` | サーバー起動完了時に既定のブラウザを自動で開く（未指定時は無効。`start.bat` / `start.sh` / `start.command` では自動付与） |
| `--no-open-browser`, `--no-browser` | 自動ブラウザ起動を無効化する（起動スクリプト側の `--open-browser` を上書きしたい場合に使用） |
| `--console-log`, `-v`, `--verbose` | ログファイルに加えてターミナルにもログを出力する |
| `--no-console-log`, `-q`, `--quiet` | ファイルのみにログを書き出す（既定） |
| `--debug` | `Debug` レベルのログ出力を有効にする |
| `DIFFUSION_DECK_URL` | `start.bat` / `start.sh` / `start.command` が使用する待受 URL を上書きする（既定: `http://127.0.0.1:5050`） |
| `DIFFUSION_DECK_DATA_DIR` | データ保存先ディレクトリ（SQLite DB、`web-config.json`、`thumb-cache/`、`log/`）を上書きする |

Linux での既定のデータ保存先は `~/.config/DiffusionDeck/` です（展開先ルートフォルダまたはバイナリと同じ場所に `config.json` が存在する場合はポータブルモードとして動作します）。起動ごとに `<DataDir>/log/` 配下へセッションログが書き出されます。

---

## 対応メディア & メタデータ形式

### メディア形式
- **画像**: `PNG`、`JPG` / `JPEG` (EXIF)、`WebP`
- **動画**: `MP4`、`WebM`
- **サイドカー**: `.txt` パラメータファイル

### メタデータ形式
- **ComfyUI**（PNG / WebP / MP4 / WebM の Workflow JSON およびノード情報抽出）
- **AUTOMATIC1111** および互換ツール（Forge、SD.Next、Tensor.Art など）
- **InvokeAI**（`Dream` / `sd-metadata` / `invokeai_metadata`）
- **NovelAI**（Stealth PNG メタデータを含む）
- **Fooocus** / **FooocusMRE** / **RuinedFooocus**
- **EasyDiffusion**、**Stable Swarm / SwarmUI**、**Stable Diffusion**

埋め込みメタデータを持たない画像・動画もインデックス化され、評価・お気に入り・アルバム・タグ・フォルダ閲覧を利用できます。

---

## よくある質問（FAQ）

### メタデータや拡大プレビューはどうやって見ますか？
- サムネイルをクリックすると、右側のパネルにメタデータ（プロンプト、ネガティブプロンプト、生成パラメータ、ComfyUI ノード一覧）が表示されます。パネルの表示はトップバーのインフォ（`i`）アイコンで切り替えられます。
- サムネイルをダブルクリック（またはメタデータパネルの拡大アイコンをクリック）すると、ライトボックスプレビューが開きます。

### 「メタデータを全件再構築」とは何ですか？いつ使いますか？
**対象フォルダ管理 → メタデータを全件再構築** を実行すると、登録済みファイルのお気に入り・評価・NSFW フラグ・アルバム・タグを消さずにメタデータのみを再解析します。アプリ更新によって新しいワークフロー形式の解析に対応した際などに使用してください。

### アプリ外でファイルを移動・リネームしても大丈夫ですか？
- WebUI 内の **転送 → フォルダへ移動** を使えば、お気に入り・評価・アルバム・タグを保持したまま DB 上のパスも即座に更新されます。
- **リアルタイムフォルダ監視**（設定 + フォルダごとの監視スイッチ）が有効な場合、起動中にファイルマネージャで行った移動・リネームも自動で追従します。
- アプリ停止中にファイルを移動・削除した場合は、トップバーの **見つからないファイルをチェック**（壊れた画像アイコン）から再検出・復元・DB 整理が行えます。

### 動作がおかしいとき、データベースやキャッシュを初期化できますか？
**設定 → メンテナンス & 初期化** から、サムネイルキャッシュの削除や SQLite DB・`web-config.json`・キャッシュの強制初期化を実行できます（登録済みルートフォルダを引き継ぐオプションもあります）。初期化を行ってもディスク上の元画像・動画ファイルが削除されることはありません。

---

## Issue・フィードバックについて

本プロジェクトは個人開発のため、Issue や Pull Request への返信・対応が遅れる場合があります。あらかじめご了承ください。

## 謝辞

本 WebUI 移植の土台となっているスキャン処理、メタデータ／ComfyUI ワークフロー解析、クエリエンジン、およびデータベース設計は、オリジナルの [DiffusionToolkit](https://github.com/RupertAvery/DiffusionToolkit) を開発した **David Khristepher Santos**（[RupertAvery](https://github.com/RupertAvery)）氏およびコントリビュータの皆様の貢献によるものです。心より感謝申し上げます。

## ライセンス

[MIT License](LICENSE) の下でライセンスされています。
