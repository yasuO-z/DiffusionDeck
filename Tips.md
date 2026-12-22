**English** | [日本語](Tips.ja.md) · [README](README.md)

# Table of Contents

* [DiffusionDeck](#diffusiondeck)
* [Features](#features)
* [Getting Started](#getting-started)
   * [Adding Media Folders](#adding-media-folders)
   * [Settings](#settings)
   * [Updates](#updates)
* [Indexing and Updating Your Media](#indexing-and-updating-your-media)
   * [Scan Folders for New Media](#scan-folders-for-new-media)
   * [Real-Time Folder Watching](#real-time-folder-watching)
   * [Rebuild All Metadata](#rebuild-all-metadata)
   * [Unavailable / Missing Files](#unavailable--missing-files)
* [Browsing, Metadata Panel, and Lightbox Preview](#browsing-metadata-panel-and-lightbox-preview)
   * [Sidebar Views](#sidebar-views)
   * [Metadata Panel](#metadata-panel)
   * [Lightbox Preview](#lightbox-preview)
* [Organizing Media](#organizing-media)
   * [Favorite](#favorite)
   * [Rating](#rating)
   * [NSFW](#nsfw)
   * [Custom Tags](#custom-tags)
   * [Albums](#albums)
   * [For Deletion and Trash](#for-deletion-and-trash)
* [Managing Files and Bulk Actions](#managing-files-and-bulk-actions)
   * [Multi-Selection and Bulk Action Bar](#multi-selection-and-bulk-action-bar)
   * [Copying, Moving, and Local OS Integration](#copying-moving-and-local-os-integration)
* [Searching and Filtering](#searching-and-filtering)
   * [Searching by Prompt](#searching-by-prompt)
   * [Detail Filter Dialog and ComfyUI Node Filters](#detail-filter-dialog-and-comfyui-node-filters)
   * [Saved Queries](#saved-queries)
   * [Text Query Parameters](#text-query-parameters)
   * [Supported Parameters](#supported-parameters)
   * [Notes About Search](#notes-about-search)
   * [Searching on Multiple Values](#searching-on-multiple-values)
* [Prompts View](#prompts-view)
* [Models View](#models-view)
* [Keyboard Shortcuts](#keyboard-shortcuts)
* [CLI Options and Data Location](#cli-options-and-data-location)
* [FAQ](#faq)

---

# DiffusionDeck

**DiffusionDeck** is a browser-based media gallery and metadata (prompt / workflow) indexer for AI-generated images and videos, built with ASP.NET Core Blazor Server and .NET 10.

AI image and video generators embed generation parameters (prompts, seeds, samplers, models, or full ComfyUI workflow graphs) inside media files or accompanying `.txt` sidecar files. DiffusionDeck scans your folders and indexes this metadata into a local SQLite database for fast browsing, filtering, and organization.

---

# Features

* **Fast Local Indexing**: Scan thousands of AI-generated images and videos into a local SQLite database.
* **Supported Media Formats**:
  * Images: `PNG`, `JPG` / `JPEG` (EXIF), `WebP`
  * Videos: `MP4`, `WebM` (with HTML5 playback, HTTP Range seeking, `ffmpeg` WebP thumbnails, and `ffprobe` metadata fallback)
  * Sidecars: `.txt` parameter files matching the media filename
* **Supported Metadata Formats**:
  * ComfyUI (including full workflow JSON and node/property extraction for PNG, WebP, MP4, WebM)
  * AUTOMATIC1111 (and compatible forks such as Forge, SD.Next, Tensor.Art)
  * InvokeAI
  * NovelAI (including Stealth PNG alpha-channel metadata)
  * Fooocus / FooocusMRE / RuinedFooocus
  * EasyDiffusion, Stable Swarm / SwarmUI, Stable Diffusion
* **Real-Time Folder Watching**: Automatically indexes newly generated media as soon as your generator finishes writing the file, and tracks in-place renames while preserving ratings, favorites, albums, and tags.
* **Advanced Search & ComfyUI Node Filtering**:
  * Text query syntax (`seed:`, `steps:`, `sampler:`, `model:`, `type:`, `date:`, etc.)
  * Visual Detail Filter dialog with **ComfyUI Node / Property / Value** filtering (`AND` / `OR` / `NOT`, `*` wildcards, live DB autocomplete)
  * **Saved Queries** in the sidebar
* **Organization & Bulk Actions**:
  * Favorites, 1–5 star Ratings, NSFW flagging & blur toggle, keyword-based NSFW Auto-Tagging, For-Deletion staging
  * Albums, Custom Tags (`AND` / `OR` tag filter modes), hierarchical Folder Tree
  * Multi-select (`Ctrl+Click`, `Shift+Click`, checkboxes) with Bulk Action Bar
  * Copy / Move files inside the app, Quick Copy / Move to recent folders, OS Trash (`gio trash` / FreeDesktop Trash), Reveal in File Manager
* **Dedicated Prompts & Models Pages**:
  * `/prompts`: Search unique positive, negative, and ComfyUI prompts with similarity filtering
  * `/models`: Scan local checkpoint/LoRA folders, import ComfyUI `extra_model_paths.yaml`, compute SHA256 hashes, and sync previews/metadata from Civitai
* **Native Installers & In-App Updates**: Distributed via Velopack installers for Windows (`Setup.exe`), macOS (`Setup.pkg`), and Linux (`AppImage`), with background update notifications and user-controlled updates (**Update Now** / **Update on Next Launch**).
* **Bilingual UI**: Switch between English (`EN`) and Japanese (`JA`) directly from the top bar or Settings.

---

# Getting Started

Launch the installed DiffusionDeck app (Windows shortcut, macOS **Applications**, or Linux `./DiffusionDeck-linux-x64.AppImage` after running `chmod +x` once) or run from source (`dotnet run --project DiffusionDeck.Web/DiffusionDeck.Web.csproj`).

By default, DiffusionDeck listens on `http://127.0.0.1:5050`. Installed and AppImage builds automatically open your default browser once ready; launching again while an instance is already running opens the existing instance in your browser instead of causing a port conflict. Use the **Quit** (power) button in the top bar to exit cleanly (on Windows, closing the console window also stops DiffusionDeck).

## Adding Media Folders

Click the **Manage Folders** icon (folder with `+`) in the top bar or the `+` icon next to **Folders** in the sidebar to open the **Manage Media Folders** dialog.

* Enter a folder path directly or click **Browse** to select a directory using the built-in server-side folder picker.
* **Include subfolders**: Recursively scans all nested subdirectories (enabled by default).
* **Watch**: Enables real-time `FileSystemWatcher` monitoring for that root folder when global folder watching is enabled in Settings.
* Click **Add**, then run a scan using the folder's scan button or the **Scan All** icon in the top bar.

## Settings

Click the **Settings** (gear) icon in the top bar to configure:

* **Language**: `Auto` (browser preference), `English (en-US)`, or `日本語 (ja-JP)`. You can also toggle `EN` / `JA` instantly using the button in the top bar.
* **File Extensions**: Comma-separated list of extensions to index (include the leading dot, e.g. `.png, .jpg, .jpeg, .webp, .mp4, .webm`).
* **Items per Page**: Number of thumbnails per page (`20`–`500`, default `100`).
* **Display & Playback**:
  * **Dark Mode**
  * **Blur NSFW** / **Hide NSFW** / **Hide Marked for Deletion**
  * **Show Filenames** under thumbnails
  * **Loop Videos** in the Lightbox preview
* **Indexing & Watching**:
  * **Store ComfyUI Workflow**: Stores parsed ComfyUI nodes and workflow JSON so you can inspect and filter by individual node parameters.
  * **Real-Time Folder Watching**: Globally enables or pauses background folder watchers.
  * **Auto-Refresh Gallery on Watch Events**: Automatically refreshes the active grid when background watchers ingest or update files.
* **NSFW Auto-Tagging**: Enable **Auto-Tag NSFW** and enter one keyword per line. Matching prompts are automatically flagged as NSFW during scans.
* **Civitai API Key**: Optional API key used on the **Models** page when syncing restricted or rate-limited models from Civitai.
* **App Info & Updates**:
  * Displays the current version and last update check timestamp.
  * Toggle **Check for updates automatically on startup**.
  * Click **Check for Updates** to check immediately and trigger **Update Now** or **Update on Next Launch** (available in installer / AppImage builds).
* **Maintenance & Recovery**:
  * Displays active **Data Dir**, **Database**, and current session **Log File** paths.
  * **Clear Thumbnail Cache**: Deletes cached WebP thumbnails so they are regenerated on demand.
  * **Force Reset All Data**: Deletes and recreates the SQLite database, `web-config.json`, and thumbnail cache (with an option to preserve your registered root folders). Your actual media files on disk are never touched.

## Updates

Installed and AppImage builds check GitHub Releases in the background shortly after startup (with a 6-hour cooldown). When a newer version is found, a banner appears below the top bar — downloads never start automatically.

* **Update Now**: Downloads the update, asks for confirmation if a scan or model sync is running, restarts cleanly, and reconnects automatically in the existing browser tab without opening a duplicate tab.
* **Update on Next Launch**: Downloads the update in the background so you can keep working; it is applied automatically the next time DiffusionDeck starts.
* **Later**: Dismisses the banner for the current session.

You can check manually at any time from **Settings → App Info & Updates** (manual checks enforce a 30-second minimum interval to avoid repeated API requests). Pass `--no-update` on the command line to disable the automatic startup check.

> **Linux note:** Keep write permission on your `.AppImage` file so in-app updates can replace it in place.

---

# Indexing and Updating Your Media

## Scan Folders for New Media

Click the **Scan All** (refresh) icon in the top bar to scan all registered folders for new or modified files, or scan an individual root folder from the **Manage Media Folders** dialog. A progress bar appears below the top bar with a **Cancel** button.

## Real-Time Folder Watching

When **Real-Time Folder Watching** is enabled in **Settings** and **Watch** is turned on for a folder:

* Newly generated images and videos are detected automatically with debouncing and write-stability checks (so partially written files are not read prematurely).
* Atomic temporary-file renames (e.g., `.tmp` → `.png`) are handled seamlessly.
* Moving or renaming files or subfolders inside a watched root folder while the app is running updates database paths automatically while keeping your ratings, favorites, albums, and tags intact.
* Deleting files or subfolders marks them as unavailable and hides missing subfolders from the tree immediately.

> **Tip:** If you plan to copy tens of thousands of files into a watched folder at once, temporarily disable **Real-Time Folder Watching** in Settings and run a manual **Scan All** afterward.

## Rebuild All Metadata

In **Manage Media Folders**, click **Rebuild All Metadata** to re-read metadata for every indexed file. Use this after an update that improves metadata parsing (such as new ComfyUI or video metadata support).

Running **Rebuild All Metadata** preserves your existing Favorites, Ratings, NSFW flags, Albums, and Custom Tags.

## Unavailable / Missing Files

If files or folders were moved or deleted while DiffusionDeck was closed, click the **Unavailable Files** (broken-image) icon in the top bar or select **Unavailable** in the sidebar.

From the **Unavailable Files** dialog you can:
* **Scan for missing files** across selected root folders (with an option to include disconnected/unmounted roots).
* Choose how missing files are handled: mark as **Unavailable**, mark as **Unavailable + For Deletion**, or **Remove from Database immediately**.
* **Restore** records whose files have reappeared on disk.
* **Purge** all unavailable records from the database (which also prunes empty missing subfolders from the folder tree).

---

# Browsing, Metadata Panel, and Lightbox Preview

## Sidebar Views

Toggle the left sidebar with the menu icon (`☰`) in the top bar:

* **All Media**: All indexed images and videos matching the current search/filter.
* **Videos**: Dedicated view filtered to video files (`MP4`, `WebM`).
* **Favorites**: Media marked as Favorite.
* **For Deletion**: Staging area for items marked for deletion, with a toolbar button to delete marked files.
* **Unavailable**: Media whose files could not be found on disk.
* **Albums**: Create, rename, delete, and browse custom image/video collections.
* **Tags**: Manage custom tags and filter by multiple tags using **AND** or **OR** mode.
* **Saved Queries**: Reapply, rename, or delete saved search & filter presets.
* **Folders**: Hierarchical folder tree showing your root folders and subfolders.

## Metadata Panel

Click any thumbnail to inspect its metadata in the right-hand panel (toggle visibility with the **Info** `i` icon in the top bar):

* **Quick Actions**: Favorite, NSFW, For Deletion, 1–5 Star Rating, Open Lightbox, Copy Path, Reveal in File Manager, and Copy/Move actions.
* **Quick Custom Tags**: Type a tag name and press `Enter` to assign (or create and assign) a tag immediately.
* **Prompt / Negative Prompt / Generation Parameters**: One-click copy buttons for Prompt, Negative Prompt, Parameters, and Workflow JSON.
* **ComfyUI Nodes**: Lists parsed nodes and their input values. Click a value to copy it, or click the filter icon next to a node/property to immediately filter the gallery by that ComfyUI node.

## Lightbox Preview

Double-click any thumbnail (or click the expand icon in the metadata panel) to open the full-screen **Lightbox Preview**:

* Supports both high-resolution images and HTML5 `<video>` playback (with seeking and optional looping).
* Press `Z` (or click the zoom button) to toggle between fit-to-screen and 100% actual size.
* Keyboard shortcuts work immediately upon opening (no extra click required). See [Keyboard Shortcuts](#keyboard-shortcuts).

---

# Organizing Media

All organizational metadata (Favorites, Ratings, NSFW, Custom Tags, Albums, For Deletion) is stored inside DiffusionDeck's SQLite database without modifying your image or video files.

## Favorite

* Toggle Favorite via the heart icon in the metadata panel, the Bulk Action Bar, or by pressing `F` in the Lightbox Preview.
* Browse all favorited items from **Favorites** in the sidebar or search with `favorite: true`.

## Rating

* Rate media from **1 to 5 stars** via the metadata panel, the Bulk Action Bar, or keys `1`–`5` in the Lightbox Preview (pressing the active star again clears the rating).
* Filter by rating in the Detail Filter dialog or with `rating: >= 4`, `rating: none`, etc.

## NSFW

* Flag media as NSFW via the metadata panel, the Bulk Action Bar, or key `N` in the Lightbox Preview.
* Click the **Blur NSFW** icon in the top bar to toggle blurring of NSFW thumbnails and previews.
* Enable **Hide NSFW** in Settings to exclude NSFW items from results unless explicitly queried with `nsfw: true`.
* Configure **Auto-Tag NSFW** keywords in Settings to tag matching prompts automatically on scan.

## Custom Tags

* Create tags from the sidebar **Tags** section or type directly into the quick-tag input in the metadata panel (`Enter` to add).
* Click one or more tags in the sidebar to filter the gallery, and switch between **AND** (must have all selected tags) and **OR** (any selected tag) matching.

## Albums

* Create an album from the sidebar **Albums** section, then assign media from the metadata panel or Bulk Action Bar.
* Removing an album only deletes the album grouping — the underlying media records and files on disk remain untouched.

## For Deletion and Trash

* Mark items **For Deletion** via the trash icon in the metadata panel, Bulk Action Bar, or `X` / `Delete` in the Lightbox Preview.
* Review staged items in the **For Deletion** sidebar view.
* When deleting files, you can move them to the **OS Trash** (using `gio trash` / FreeDesktop Trash on Linux) or permanently remove them. Always verify before choosing permanent deletion.

---

# Managing Files and Bulk Actions

## Multi-Selection and Bulk Action Bar

Select multiple thumbnails in the gallery using:
* **Checkbox** on each thumbnail card
* **`Ctrl+Click`** to toggle individual items
* **`Shift+Click`** to select a range of items
* **Select All / Deselect All** on the current page in the Bulk Action Bar

When one or more items are selected, the **Bulk Action Bar** appears above the grid allowing batch:
* Favorite / NSFW / For Deletion toggles
* 1–5 Star Rating (or Clear Rating)
* Album assignment / removal
* Custom Tag assignment / removal
* Copy / Move to Folder (and Quick Copy / Move to recently used destinations)
* Move to OS Trash / Remove from Database

## Copying, Moving, and Local OS Integration

* **Move to Folder / Copy to Folder**: Use the in-app **Transfer** actions so DiffusionDeck updates database paths immediately and preserves all favorites, ratings, albums, and tags.
* **Quick Copy / Quick Move**: Recently used destination folders are remembered for one-click transfers.
* **Reveal in File Manager**: Opens your desktop file manager highlighting the file (uses `gdbus` / `xdg-open` on Linux).

---

# Searching and Filtering

Enter a query in the top search bar and press `Enter` (or click **Search**). Results are paginated according to **Items per Page** in Settings and can be sorted by Date Created, Date Modified, Last Viewed, Last Updated, Rating, Aesthetic Score, Prompt, Name, File Size, or Random.

## Searching by Prompt

Type words that appear in the prompt. Commas separate multiple **AND** terms:

```text
1girl, starry night sky, masterpiece
```

This matches prompts containing `1girl` **AND** `starry night sky` **AND** `masterpiece` in any order.

To search for an exact phrase that includes a comma, wrap it in double quotes:

```text
"A man staring into a starry night sky, by Van Gogh"
```

## Detail Filter Dialog and ComfyUI Node Filters

Click the **Filter** button next to the search bar to open the **Detail Filter** dialog without memorizing text syntax. It supports:

* Prompt, Negative Prompt, Steps, Sampler, CFG Scale, Seed (single or range), Size & Aspect Ratio, Media Type (`Image` / `Video`), Model Name / Hash, Aesthetic Score, Date Created range, Rating, Favorite, NSFW, For Deletion, No Metadata, and In Album.
* **ComfyUI Node Filters**:
  * Add one or more rules matching **Node Name**, **Property Name**, and **Value** (with **Contains**, **Equals**, **Starts With**, **Ends With**, and `*` wildcards).
  * Combine multiple node rules with **AND** (`INTERSECT`), **OR** (`UNION`), or **NOT** (`EXCEPT`).
  * Uses live database autocomplete for node names, property names, and values already present in your library.
  * You can also click the filter icon next to any node or input in the right-hand Metadata Panel to populate a ComfyUI node filter in one click.

Active filters are shown as removable chips in the toolbar.

## Saved Queries

After building a search query and/or Detail Filter (including ComfyUI Node Filters), click the **Save Query** (bookmark `+`) icon next to the Filter button to save it under a name.

Saved queries appear in the left sidebar under **Saved Queries**, where you can reapply, rename, or delete them.

## Text Query Parameters

You can also combine prompt text with special `parameter: value` tokens directly in the search bar:

```text
1girl, anime steps: 20 cfg: 7 sampler: Euler a
```

Parameters are combined with **AND**. Each recognized parameter token is parsed and removed; any remaining text is searched as prompt terms.

> **Tip:** Place your prompt text before parameter tokens (especially before `negative:` which consumes the rest of the line).

---

# Supported Parameters

## Negative Prompt

* `negative prompt: <term> [,<term>]`
* `negative_prompt: <term> [,<term>]`
* `negative: <term> [,<term>]`

## Steps

* `steps: <number>`
* `steps: <num1>|<num2>` (e.g. `steps: 20|30`)

## Sampler

* `sampler: <name>`
* `sampler: <name1> | <name2>`
* `sampler: "<name with spaces>"`
* `sampler: <wildcard*>` (e.g. `sampler: dpm++*`)

DiffusionDeck includes built-in multi-word A1111/Forge samplers (such as `Euler a`, `DPM++ 2M Karras`, `DPM++ 2M SDE Karras`, `DPM++ 3M SDE Karras`, `Euler SMEA Dy`, etc.) and automatically registers any additional sampler names found in your database. Single-word ComfyUI samplers (such as `euler_ancestral`, `dpmpp_2m_sde`, `uni_pc`, `lcm`) work without quotes, and any custom name with spaces can always be quoted.

Examples:
* `sampler: Euler a`
* `sampler: DPM++ 2M Karras | uni_pc`
* `sampler: "My Custom Sampler"`

## Classifier-Free Guidance Scale (CFG)

* `cfg: <number>`
* `cfg_scale: <number>`
* `cfg scale: <number>`
* Supports multiple values with `|`, e.g. `cfg: 4.5 | 7 | 9`

## Seed

Supports exact numbers, ranges, and wildcards (`*`, `?`):

* `seed: <number>`
* `seed: <start>-<end>` (e.g. `seed: 10000-20000`)
* `seed: 123*` (starts with `123`)
* `seed: 123456???000` (matches any 3 digits in the middle)

## Size

* `size: <width>x<height>` (e.g. `size: 1024x1024`)
* `size: <width>x?` or `size: ?x<height>` (`?` matches any dimension, e.g. `size: 512x?`)
* `size: portrait` / `size: landscape` / `size: square`
* `size: <w>:<h>` (aspect ratio, e.g. `size: 16:9`)

## Media Type

* `type: image`
* `type: video`

## Model Hash

* `model_hash: <hash>`
* `model hash: <hash>`
* Supports multiple values with `|`, e.g. `model_hash: aabbccdd | 12345678`

## Model Name

Wildcards (`*`, `?`) and quotes for names with spaces are supported:

* `model: <name>`
* `model: "*xl*"`

Also resolves hashes for local models indexed on the **Models** page.

## Aesthetic Score

* `aesthetic_score: [<|>|<=|>=|<>] <number>` (e.g. `aesthetic_score: >= 6.5`)

## Hypernetworks

* `hypernet: <name>` (supports `|`)
* `hypernet strength: [<|>|<=|>=|<>] <number>`

## Favorites

* `favorite: [true|false]`
* `fave: [true|false]`

## Rating

* `rating: <1-5>`
* `rating: [<|>|<=|>=|<>] <1-5>` (e.g. `rating: >= 4`)
* `rating: none` (unrated items)

## NSFW

* `nsfw: [true|false]`

Explicitly specifying `nsfw:` overrides the **Hide NSFW** setting for that query.

## In Album / Album Name

* `in_album: [true|false]`
* `album: <name>` (wrap in quotes if the album name contains spaces, e.g. `album: "Best Portraits"`)

## No Metadata

* `nometa: [true|false]`
* `nometadata: [true|false]`

## For Deletion

* `delete: [true|false]`
* `for deletion: [true|false]`
* `to delete: [true|false]`

## Date Created

Searches by the file's indexed creation date:

* `date: today`
* `date: yesterday`
* `date: 7 days ago` / `date: 2 weeks ago` / `date: 3 months ago`
* `date: between 2026-01-01 and yesterday`
* `date: from 2026-01-01 to 2026-01-31`
* `date: before 2026-01-01`
* `date: since 2026-01-01`

`YYYY-MM-DD` format is recommended for unambiguous parsing across locales.

## Path

Matches the full file path (including filename and subfolders). Supports wildcards (`*`, `?`) or criteria (`starts with`, `contains`, `ends with`):

* `path: /home/user/ComfyUI/output/2026*`
* `path: *img2img*`
* `path: *.mp4`
* `path: starts with /home/user/ComfyUI/output`
* `path: contains "my project"`
* `path: ends with .webp`

## Folder

Limits results to files directly inside a specific folder (unlike `path:`, does not automatically include subfolders):

* `folder: /home/user/ComfyUI/output/2026-01-01`
* `folder: "/home/user/My Outputs"`

---

## Notes About Search

* Parameter keywords are case-insensitive (`steps:`, `Steps:`, `STEPS:` all work).
* Zero or more spaces are allowed **after** the colon (`steps:20`, `steps: 20`), but not before the colon (`steps :20` will not match).
* Wrap values containing spaces in double quotes (`model: "Juggernaut XL"`, `path: contains "my folder"`).

## Searching on Multiple Values

Most numeric/text parameters accept multiple `|`-separated values (combined with **OR**):

* `sampler: Euler a | DPM++ 2M Karras | uni_pc`
* `steps: 20 | 30 | 40`
* `cfg: 4.5 | 7 | 9`
* `model_hash: aabbccdd | deadbeef | 12345678`
* `seed: 10000-20000` (range)

---

# Prompts View

Click the **Prompts** icon in the top bar (or navigate to `/prompts`) to browse unique prompts across your entire library:

* Switch between **Prompts**, **Negative Prompts**, and **ComfyUI Prompts** tabs.
* Displays each unique prompt along with its usage count.
* **Full Text & Similarity Slider**: Enable **Full Text** to match the full prompt string instead of splitting by commas, and adjust the **Similarity** slider for fuzzy matching (useful for dynamic or slightly varied prompts).
* Select any prompt row to inspect matching media thumbnails on the right.

---

# Models View

Click the **Models** icon in the top bar (or navigate to `/models`) to manage and inspect your local checkpoints/LoRAs and library model usage:

* **Local Models Tab**:
  * Add model folders manually or click **Import `extra_model_paths.yaml`** to import ComfyUI's extended model folder definitions directly.
  * Scan local `.safetensors` / `.ckpt` files and compute SHA256 hashes (automatically synced to search so `model:` searches can resolve hashes).
  * **Sync Civitai**: Fetches model descriptions, trigger words, base model info, and preview images/videos (automatically retries via `civitai.red` if a preview cannot be fetched from `civitai.com`; video previews play muted).
* **Library Usage Tab**:
  * Shows models actually referenced by your indexed images and ComfyUI workflows (`ckpt_name`, `unet_name`, `model_name`, `lora_name`) ordered by usage count, with one-click navigation to matching media.

---

# Keyboard Shortcuts

### Gallery & Inputs

| Context | Shortcut | Action |
| --- | --- | --- |
| Search Bar | `Enter` | Execute search |
| Quick Tag Input (Metadata Panel) | `Enter` | Add tag to selected media |
| Thumbnail Grid | `Double-Click` | Open Lightbox Preview |
| Thumbnail Grid | `Ctrl+Click` | Toggle item in multi-selection |
| Thumbnail Grid | `Shift+Click` | Select range of items |

### Lightbox Preview

| Shortcut | Action |
| --- | --- |
| `←` (`ArrowLeft`) | Previous image / video |
| `→` (`ArrowRight`) | Next image / video |
| `F` | Toggle Favorite |
| `1` – `5` | Set Rating (1–5 stars; press same key again to clear) |
| `N` | Toggle NSFW |
| `X` / `Delete` | Toggle For Deletion |
| `Z` | Toggle 100% Actual Size / Fit to Screen |
| `C` | Copy Prompt to Clipboard |
| `Esc` | Close Lightbox Preview |

---

# CLI Options and Data Location

| Option / Environment Variable | Description |
| --- | --- |
| `--urls <url>` | Listening URL(s), e.g. `http://127.0.0.1:5050`. Resolution order: `--urls` → `ASPNETCORE_URLS` → `DIFFUSION_DECK_URL` → `http://127.0.0.1:5050` |
| `--open-browser`, `--browser` | Automatically open the default web browser once the server starts listening (enabled by default in installed/AppImage builds; disabled by default when running from source) |
| `--no-open-browser`, `--no-browser` | Disable automatic browser launch |
| `--no-update` | Disable the automatic startup update check |
| `--console-log`, `-v`, `--verbose` | Mirror logs to the terminal in addition to the log file |
| `--no-console-log`, `-q`, `--quiet` | Write logs to file only (default) |
| `--debug` | Enable `Debug` level logging |
| `DIFFUSION_DECK_URL` | Override the default listening URL (`http://127.0.0.1:5050`) when `--urls` and `ASPNETCORE_URLS` are not set |
| `DIFFUSION_DECK_DATA_DIR` | Override the data directory location |

By default, application data (`diffusiondeck.db`, `web-config.json`, `thumb-cache/`, and session logs under `log/`) is stored separately from the application installation and preserved across updates and uninstalls:

* **Windows**: `%AppData%\DiffusionDeck\` (install location: `%LocalAppData%\DiffusionDeck\`)
* **Linux**: `~/.config/DiffusionDeck/`
* **macOS**: `~/Library/Application Support/DiffusionDeck/`

In standalone builds, placing `config.json` next to the executable activates portable mode and stores data in that directory.

---

# FAQ

### How do I view metadata (PNGInfo / ComfyUI workflow)?
Click any thumbnail to open its metadata in the right-hand panel. If the panel is hidden, click the **Info** (`i`) icon in the top bar.

### Why are video thumbnails or MP4/WebM metadata missing?
Make sure `ffmpeg` and `ffprobe` are installed and available in your system `PATH`. On macOS, Homebrew (`/opt/homebrew/bin` and `/usr/local/bin`) and MacPorts (`/opt/local/bin`) paths are also detected automatically when launching from Finder or Dock. `ffmpeg` generates WebP video thumbnails and `ffprobe` provides fallback metadata extraction for MP4/WebM files.

### When should I use "Rebuild All Metadata"?
Use **Manage Media Folders → Rebuild All Metadata** after updating the application when metadata extraction has been improved, or after enabling **Store ComfyUI Workflow** in Settings. Your favorites, ratings, NSFW flags, albums, and custom tags are kept intact.

### Can I move or rename files outside the app?
* Moving files from inside the WebUI (**Transfer → Move to Folder**) always updates database paths immediately.
* With **Real-Time Folder Watching** enabled, moving or renaming files/subfolders in your file manager while the app is running is also tracked automatically.
* If files were moved or deleted while the app was closed, open **Unavailable Files** (broken-image icon) to scan, restore, or purge stale records.

### Where are my settings, database, and logs stored?
By default they are stored in `%AppData%\DiffusionDeck\` (Windows), `~/.config/DiffusionDeck/` (Linux), or `~/Library/Application Support/DiffusionDeck/` (macOS) — or in the directory set by `DIFFUSION_DECK_DATA_DIR`. Because this directory is separate from the installation folder, your data is preserved across updates and uninstalls. You can check the exact paths at any time in **Settings → Maintenance & Recovery**.

### Something seems stuck — how do I reset without losing my images?
Open **Settings → Maintenance & Recovery** to clear the thumbnail cache or run **Force Reset All Data**. Resetting only deletes the SQLite index, config, and thumbnail cache — your original images and videos on disk are never deleted.
