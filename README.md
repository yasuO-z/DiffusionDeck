# DiffusionDeck

**English** | [日本語](README.ja.md) · [User Guide & Tips (EN)](Tips.md) | [使い方・Tips (JA)](Tips.ja.md)

**DiffusionDeck** is a cross-platform, browser-based metadata indexer and gallery viewer for AI-generated images and videos, built with **ASP.NET Core Blazor Server** and **.NET 10** (Linux, Windows, and macOS).

This project started as a hard fork of [RupertAvery/DiffusionToolkit](https://github.com/RupertAvery/DiffusionToolkit), reusing its core scanning, metadata parsing, ComfyUI workflow parsing, and SQLite database libraries while replacing the Windows-only WPF UI with a cross-platform WebUI (`DiffusionDeck.Web`).

> For detailed usage instructions, search query syntax, ComfyUI node filtering, and keyboard shortcuts, see the full guide in [Tips.md](Tips.md) ([日本語版: Tips.ja.md](Tips.ja.md)).

---

## Key Features

- **Media Indexing & Viewer**: Scan and index images (`PNG`, `JPG/JPEG`, `WebP`) and videos (`MP4`, `WebM`) with embedded generation metadata (A1111, ComfyUI, NovelAI, InvokeAI, Fooocus, SwarmUI, `.txt` sidecars, etc.).
- **Video Support**: HTML5 `<video>` playback with HTTP Range seeking, `ffmpeg` WebP thumbnail generation, `ffprobe` metadata fallback, and a dedicated **Videos** view.
- **Real-Time Folder Watching**: Background `FileSystemWatcher` monitoring with debouncing and write-stability checks — automatically ingests newly generated files, preserves ratings/favorites/tags on in-place renames, and updates missing files/subfolders.
- **Advanced Search & Filtering**:
  - Full-text search, detail filter form (size, aspect ratio, steps, CFG, sampler, model/hash, seed range, date range, media type, rating, aesthetic score, flags).
  - **ComfyUI Node-Level Filtering**: Filter by specific ComfyUI node names, input properties, and values with `AND` / `OR` / `NOT` rules, `*` wildcards, live DB autocomplete, and one-click filtering from the metadata panel.
  - **Saved Queries**: Save, rename, and reapply complex searches and filters from the sidebar.
- **Organization & Bulk Actions**:
  - Favorites, 1–5 star ratings, NSFW flagging & blur toggle, keyword-based NSFW auto-tagging, and For-Deletion staging.
  - Albums, Custom Tags (`AND` / `OR` filter modes), and hierarchical Folder Tree navigation.
  - Multi-selection (`Ctrl` / `Shift` / checkboxes) with a Bulk Action Bar for batch rating, tagging, album assignment, copy/move, and trash.
  - Quick Copy / Move to recent folders and **Unavailable / Missing Files** scanning, restoration, and DB cleanup.
- **Prompts & Models Pages**:
  - `/prompts`: Browse and search unique prompts, negative prompts, and ComfyUI prompts with similarity filtering.
  - `/models`: Scan local checkpoint/LoRA folders, import ComfyUI `extra_model_paths.yaml`, compute SHA256 hashes, sync metadata & previews from Civitai (with `civitai.red` fallback and video preview support).
- **Lightbox Preview**: Full-screen image/video preview with keyboard shortcuts (`←`/`→` navigate, `F` favorite, `1`–`5` rate, `N` NSFW, `X` delete mark, `Z` zoom, `Esc` close).
- **Multi-Language UI**: Built-in English (`en-US`) and Japanese (`ja-JP`) interface with quick switching in the top bar.
- **Linux OS Integration**: Server-side directory picker dialog, OS Trash (`gio trash` / FreeDesktop Trash), and Reveal in File Manager (`gdbus` / `xdg-open`).
- **MIT-Friendly Image Pipeline**: Uses `SkiaSharp` for thumbnail generation and image decoding (no `SixLabors.ImageSharp` or `System.Drawing.Common`).

---

## Prerequisites

- **.NET Runtime not required for pre-built releases**: Official release archives are published as **self-contained** packages (`--self-contained true`) and run out of the box without installing .NET.
- **[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** *(Development / Debugging only)*: Install this only if you want to build, develop, or debug from source.
- **Optional (recommended for video support)**: `ffmpeg` and `ffprobe` available in `PATH`
- **Optional (Linux desktop integration)**: `gio` (for moving files to OS Trash) and `xdg-open` / `gdbus` (for revealing files in the file manager)

---

## Run & Build

### Quick Start (Pre-built Releases)

1. Download the archive for your OS (`DiffusionDeck.vX.XX.<os>.zip`) from **GitHub Releases** and extract it.
2. Start DiffusionDeck using the included launch script for your OS:
   - **Windows**: Double-click `start.bat` (or run `start.bat` in Command Prompt / PowerShell)
   - **Linux**: Run `./start.sh`
   - **macOS**: Double-click `start.command` (or run `./start.command` in Terminal)

The launch scripts start the server on `http://127.0.0.1:5050` (configurable via `DIFFUSION_DECK_URL`) and pass `--open-browser` automatically so your default browser opens once the server is ready. The application binaries and runtime libraries are stored neatly inside the `app/` subfolder. To start without opening a browser, pass `--no-open-browser` to the script (e.g. `./start.sh --no-open-browser`) or run `./app/DiffusionDeck.Web` directly.

> **macOS first-run note (Gatekeeper):** Pre-built macOS releases are not Apple-notarized, so macOS attaches a quarantine flag to the binary and bundled `.dylib` files when downloaded via a browser. Before launching for the first time, run the following command once on the extracted folder to remove the quarantine attribute at once:
>
> ```bash
> xattr -dr com.apple.quarantine DiffusionDeck.vX.XX.osx-arm64
> ```

### Build from Source (Development / Debugging)

```bash
git clone https://github.com/yasuO-z/DiffusionDeck.git
cd DiffusionDeck
dotnet build DiffusionDeck.Web/DiffusionDeck.Web.csproj
```

### Run from Source

```bash
dotnet run --project DiffusionDeck.Web/DiffusionDeck.Web.csproj -- --urls http://127.0.0.1:5050
```

Then open `http://127.0.0.1:5050` in your browser (or add `--open-browser` to open it automatically).

### Publish Self-Contained Release Binary

```bash
dotnet publish DiffusionDeck.Web/DiffusionDeck.Web.csproj -c Release --self-contained true -o ./publish
./publish/DiffusionDeck.Web --urls http://127.0.0.1:5050
```

### CLI Options & Environment Variables

| Option / Env Var | Description |
| --- | --- |
| `--urls <url>` | Listening URL(s), e.g. `http://127.0.0.1:5050` (ASP.NET Core default: `http://localhost:5000`) |
| `--open-browser`, `--browser` | Automatically open the default web browser once the server starts listening (disabled by default when omitted; enabled automatically by `start.bat` / `start.sh` / `start.command`) |
| `--no-open-browser`, `--no-browser` | Disable automatic browser launch (useful to override `--open-browser` in the launch scripts) |
| `--console-log`, `-v`, `--verbose` | Mirror application logs to the terminal in addition to the log file |
| `--no-console-log`, `-q`, `--quiet` | Write logs to file only (default) |
| `--debug` | Enable `Debug` level logging |
| `DIFFUSION_DECK_URL` | Override the listening URL used by `start.bat` / `start.sh` / `start.command` (default: `http://127.0.0.1:5050`) |
| `DIFFUSION_DECK_DATA_DIR` | Override the data directory (SQLite DB, `web-config.json`, `thumb-cache/`, `log/`) |

By default on Linux, application data is stored in `~/.config/DiffusionDeck/` (or in portable mode if `config.json` exists in the extracted root folder or next to the binary). Each run writes a session log file under `<DataDir>/log/`.

---

## Supported Media & Metadata Formats

### Media Formats
- **Images**: `PNG`, `JPG` / `JPEG` (EXIF), `WebP`
- **Videos**: `MP4`, `WebM`
- **Sidecars**: `.txt` parameter files

### Metadata Formats
- **ComfyUI** (PNG / WebP / MP4 / WebM workflow JSON & node extraction)
- **AUTOMATIC1111** and compatible tools (Forge, SD.Next, Tensor.Art, etc.)
- **InvokeAI** (`Dream` / `sd-metadata` / `invokeai_metadata`)
- **NovelAI** (including Stealth PNG metadata)
- **Fooocus** / **FooocusMRE** / **RuinedFooocus**
- **EasyDiffusion**, **Stable Swarm / SwarmUI**, **Stable Diffusion**

Images and videos without embedded metadata are still indexed and support ratings, favorites, albums, tags, and folder browsing.

---

## FAQ

### How do I view metadata and open the full preview?
- Click any thumbnail to display its metadata (Prompt, Negative Prompt, Parameters, and ComfyUI Nodes) in the right-hand panel. Toggle the panel with the info (`i`) icon in the top bar.
- Double-click a thumbnail (or click the expand icon in the metadata panel) to open the Lightbox preview.

### What is "Rebuild All Metadata" and when should I use it?
**Folders → Rebuild All Metadata** re-reads metadata for all indexed files without erasing your ratings, favorites, NSFW flags, albums, or tags. Use it after upgrading if metadata parsing has been improved for your workflow format.

### Can I move or rename files/folders outside the app?
- You can move files directly inside the WebUI via **Transfer → Move to Folder**, which updates database paths immediately while preserving ratings, favorites, albums, and tags.
- When **Real-Time Folder Watching** is enabled (Settings + Folder Watch toggle), moving or renaming files and subfolders in your file manager while the app is running is also tracked automatically.
- If files were moved or deleted while the app was closed, use the **Unavailable / Missing Files** dialog (broken-image icon in the top bar) to scan, restore, or purge missing records.

### How do I reset the database or clear caches if something gets stuck?
Open **Settings → Maintenance & Recovery** to clear the thumbnail cache or perform a forced reset of the SQLite DB, `web-config.json`, and cache (with an option to keep your registered root folders). Original media files on disk are never deleted by a reset.

---

## Issues & Feedback

This is a personal hobby project maintained in spare time, so responses to Issues and Pull Requests may be delayed. Thank you for your patience and understanding.

## Acknowledgments

Huge thanks to **David Khristepher Santos** ([RupertAvery](https://github.com/RupertAvery)) and all contributors to the original [DiffusionToolkit](https://github.com/RupertAvery/DiffusionToolkit) project. The core scanning, metadata/ComfyUI workflow parsing, query engine, and database architecture that power this WebUI port would not exist without their work.

## License

Licensed under the [MIT License](LICENSE).
