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
- **Native Installers & In-App Updates**: Distributed via Velopack native installers for Windows (`Setup.exe`), macOS (`Setup.pkg`), and Linux (`AppImage`), with background update notifications and user-controlled updates (**Update Now** / **Update on Next Launch**).
- **Linux OS Integration**: Server-side directory picker dialog, OS Trash (`gio trash` / FreeDesktop Trash), and Reveal in File Manager (`gdbus` / `xdg-open`).
- **MIT-Friendly Image Pipeline**: Uses `SkiaSharp` for thumbnail generation and image decoding (no `SixLabors.ImageSharp` or `System.Drawing.Common`).

---

## Prerequisites

- **.NET Runtime not required for pre-built releases**: Official releases are published as **self-contained** native installers / AppImage (`--self-contained true`) and run out of the box without installing .NET.
- **[.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)** *(Development / Debugging only)*: Install this only if you want to build, develop, or debug from source.
- **Optional (recommended for video support)**: `ffmpeg` and `ffprobe` available in `PATH` (on macOS, Homebrew `/opt/homebrew/bin` / `/usr/local/bin` and MacPorts `/opt/local/bin` are also detected automatically when launched from Finder or Dock)
- **Linux AppImage requirement**: `libfuse2` (on Ubuntu 22.04+ / Debian: `sudo apt install libfuse2t64` or `sudo apt install libfuse2`)
- **Optional (Linux desktop integration)**: `gio` (for moving files to OS Trash) and `xdg-open` / `gdbus` (for revealing files in the file manager)

---

## Run & Build

### Quick Start (Pre-built Releases)

Download the package for your OS from **GitHub Releases**:

- **Windows (x64 / ARM64)**: Download and run `DiffusionDeck-win-x64-Setup.exe` (or `DiffusionDeck-win-arm64-Setup.exe`). It installs to `%LocalAppData%\DiffusionDeck` and creates desktop and Start Menu shortcuts.
- **Linux (x64)**: Download `DiffusionDeck-linux-x64.AppImage`, grant execute permission once, and run it (keep write permission on the file so in-app updates can replace it):
  ```bash
  chmod +x DiffusionDeck-linux-x64.AppImage
  ./DiffusionDeck-linux-x64.AppImage
  ```
- **macOS (Apple Silicon / ARM64)**: Download and open `DiffusionDeck-osx-arm64-Setup.pkg` to install into `/Applications`, then launch **DiffusionDeck**.

DiffusionDeck listens on `http://127.0.0.1:5050` by default (configurable via `--urls`, `ASPNETCORE_URLS`, or `DIFFUSION_DECK_URL`) and automatically opens your default browser once ready. Launching DiffusionDeck while another instance is already running opens the existing instance in your browser instead of failing with a port conflict. To exit cleanly, click the **Quit** (power) button in the top bar (on Windows, closing the console window also stops DiffusionDeck).

> **Platform notes (unsigned builds):**
> - **Windows**: Because the installer is unsigned, SmartScreen may warn on first run — click **More info → Run anyway**. A console window stays open while the server runs; closing it exits DiffusionDeck.
> - **macOS**: Because the `.pkg` is unsigned and unnotarized, Gatekeeper blocks it by default. On macOS 15+, allow it via **System Settings → Privacy & Security → Open Anyway**.
> - **Linux**: Running the AppImage requires `libfuse2` (e.g. `sudo apt install libfuse2t64` or `libfuse2`).

#### Updates

Installed and AppImage builds check GitHub Releases in the background shortly after startup (with a 6-hour cooldown) and show a notification banner when a newer version is available. Downloads never start automatically.

- **Update Now**: Downloads the update, restarts cleanly (without opening a duplicate browser tab), and reconnects in the existing tab.
- **Update on Next Launch**: Downloads the update now and applies it automatically the next time DiffusionDeck starts.
- **Later**: Dismisses the banner for the current session.

You can also check manually or toggle automatic startup checks in **Settings → App Info & Updates**.

### Build from Source (Development / Debugging)

```bash
git clone https://github.com/yasuO-z/DiffusionDeck.git
cd DiffusionDeck
dotnet build DiffusionDeck.Web/DiffusionDeck.Web.csproj
```

### Run from Source

```bash
dotnet run --project DiffusionDeck.Web/DiffusionDeck.Web.csproj
```

DiffusionDeck listens on `http://127.0.0.1:5050` by default. Open that URL in your browser (or pass `-- --open-browser` to open it automatically, or `-- --urls http://...` to change the address).

### Publish Self-Contained Release Binary

```bash
dotnet publish DiffusionDeck.Web/DiffusionDeck.Web.csproj -c Release --self-contained true -o ./publish
./publish/DiffusionDeck.Web --urls http://127.0.0.1:5050
```

### CLI Options & Environment Variables

| Option / Env Var | Description |
| --- | --- |
| `--urls <url>` | Listening URL(s), e.g. `http://127.0.0.1:5050`. Resolution order: `--urls` → `ASPNETCORE_URLS` → `DIFFUSION_DECK_URL` → `http://127.0.0.1:5050` |
| `--open-browser`, `--browser` | Automatically open the default web browser once the server starts listening (enabled by default in installed/AppImage builds; disabled by default when running from source) |
| `--no-open-browser`, `--no-browser` | Disable automatic browser launch |
| `--no-update` | Disable the automatic startup update check |
| `--console-log`, `-v`, `--verbose` | Mirror application logs to the terminal in addition to the log file |
| `--no-console-log`, `-q`, `--quiet` | Write logs to file only (default) |
| `--debug` | Enable `Debug` level logging |
| `DIFFUSION_DECK_URL` | Override the default listening URL (`http://127.0.0.1:5050`) when `--urls` and `ASPNETCORE_URLS` are not set |
| `DIFFUSION_DECK_DATA_DIR` | Override the data directory (SQLite DB, `web-config.json`, `thumb-cache/`, `log/`) |

By default, application data is stored separately from the installation directory and is preserved across updates and uninstalls:

- **Windows**: `%AppData%\DiffusionDeck\` (install location: `%LocalAppData%\DiffusionDeck\`)
- **Linux**: `~/.config/DiffusionDeck/`
- **macOS**: `~/Library/Application Support/DiffusionDeck/`

In standalone builds, placing a `config.json` file next to the executable activates portable mode (storing data in that directory instead). Each run writes a session log file under `<DataDir>/log/`.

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
