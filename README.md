<table>
  <tr>
    <td><img src="Assets/VibeSeeLogo.png" alt="VibeSee logo" width="96"></td>
    <td>
      <h1>VibeSee</h1>
      <p><em>Fast, lightweight, keyboard-first 64-bit image browser and viewer for Windows 11</em></p>
    </td>
  </tr>
</table>

![Platform](https://img.shields.io/badge/Platform-Windows%2011%20(x64)-0078D6?style=flat-square&logo=windows)
![Runtime](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square&logo=dotnet)
![Architecture](https://img.shields.io/badge/Database-Zero%20(Direct%20FS)-2EA44F?style=flat-square)
![Version](https://img.shields.io/badge/Release-v1.6.1-2EA44F?style=flat-square)

[Jump to Installation](#installation)

VibeSee is a focused Windows 11 image browser that reads the filesystem directly. It combines a classic folder tree, file-list or thumbnail Browser, Quick Preview, and a separate high-performance Viewer without a database, catalog, indexing prerequisite, background service, or cloud connection.

## Highlights in v1.6.1

- Added theme-aware Batch Rename with live previews, find and replace, numbering, conflict detection, and `descript.ion` synchronization.
- Added Explorer-style file-list menus, New Folder and New File, and full-filename inline rename with extension-change confirmation.
- Open supported images directly in the Viewer from Windows Explorer, with navigation through the parent folder.
- Added the Windows (Auto) theme and refined dialog headers, Classic colors, native title bars, and selection contrast across themes.
- Added JFIF image support and separate `.jpeg`, `.jfif`, `.tif`, and `.tiff` installer associations. All offered image associations are selected by default and can be individually disabled.
- Added structured GitHub issue forms and a Help menu action for reporting issues.
- Made `VibeSee.csproj` the source of the application, installer, UI, and release-package version.
- Replaced legacy Browser and Viewer toolbar artwork with modern, theme-aware vector icons across all seven themes.
- Added `File -> Recent Folders`, `Select Images Only` (`Ctrl+Shift+A`), `Invert Selection` (`Ctrl+I`), richer thumbnail tooltips and status details, a visible Thumbnails `..` entry, and mouse-drag column resizing in Details and Descriptions.
- Disabled `Set Wallpaper` for non-images and polished modal dialogs with fixed, `NoResize` layouts.
- Modernized the Inno Setup installer with per-user/all-user installation, Explorer `Browse with VibeSee`, Windows 11 Default Apps and `DefaultIcon` registration, `App Paths`, automatic close prompting, post-install launch, optional uninstall cleanup, and `lzma2/ultra64` compression.
- Optimized Release publishing with no PDB files in releases, ReadyToRun compilation, English-only satellite resources, and single-file compression.
- Asynchronous, direction-aware Viewer neighbor image pre-fetching backed by a bounded in-memory cache, with in-flight decode deduplication, stale-file validation, cancellation, and immediate invalidation after file changes.
- An Options -> Viewer toggle for enabling or disabling adjacent-image pre-fetching on systems with different performance or memory needs.
- Non-blocking, cancellable large-folder loading: directory enumeration and active-column sorting run off the UI thread, and the Browser updates in one collection swap.
- Progressive, header-only image metadata enrichment with bounded concurrency and batched UI updates, keeping keyboard navigation and recycling-virtualized Details scrolling fluid in folders with thousands of files.
- Debounced, cancellable Quick Preview updates with lock-free 512-pixel decoding, EXIF orientation, background-thread freezing, and a small 50-entry signature-validated LRU cache for fluid arrow-key browsing.
- Explorer-style Browser address navigation with Back, Up, Refresh, Browse, editable path navigation, folder history, `Alt+Left`, `File -> Open folder...`, and synchronized TreeView selection.
- `F5` folder refresh and persistent Details, Descriptions, and Thumbnail view cycling with `Ctrl+Shift+M` or `Ctrl+Mouse Wheel`.
- 4DOS/ACDSee-compatible `descript.ion` descriptions, a persistent Descriptions file-list view, and inline description editing with `Ctrl+D`; `F2` renames filenames inline in Details and Descriptions views.
- Direct Browser slideshow launch with `Pause`, selected-image launch with `Shift+F5`, and `Ctrl+L` access to Slideshow settings; Options also provides a Start Slideshow action.
- Keyboard-first Browser and Viewer workflows with an in-app `F1` shortcut catalog.
- Seven fixed themes: Light, neutral Windows 11 Dark, Warm, High Contrast, Nord, Midnight, and Classic, plus a System mode that tracks Windows.
- Live theme selection across the Browser and Viewer, instant Options preview with safe revert when canceled, and matching Windows 11 title bars.
- Theme-aware Browser and Viewer delete confirmations with keyboard mnemonics and clean Esc or close-button cancellation.
- Reusable themed information, warning, error, and confirmation dialogs instead of native message boxes.
- A polished Browser with slim scrollbars, refined toolbars and address bar, rounded rows, a Quick Preview card, and improved status information.
- Optional hidden and system file visibility across the folder tree, file list, and Viewer sequence.
- Details, Descriptions, and thumbnail views, type-ahead selection, parent navigation, a virtual Computer view, and direct filesystem enumeration.
- Copy to Folder and Move to Folder with recent destinations, conflict handling, and multi-selection support.
- Properties with General, EXIF & Metadata, and Timestamps tabs; batch timestamp updates support specific dates, relative shifts, and EXIF Date Taken.
- Tools and shell actions for File Explorer, an external editor, the default application, Windows Properties, and wallpaper control.
- Lock-free read paths for image decoding and metadata, bounded look-ahead caching, stale-work cancellation, and native shell icons.
- Canvas-based Viewer zoom and pan, no-upscale Fit to Window, 1:1 viewing, visual and lossless JPEG orientation, and support for saving pending JPEG rotation.
- Fullscreen slideshow with configurable interval, loop, shuffle, pause/resume, cursor hiding, and keyboard navigation.
- Clipboard support for files and full-resolution pixels, including the visual rotation currently shown in the Viewer.
- Persistent Options for Theme, window bounds, last-folder startup, Viewer background and zoom defaults, hidden files, and an external editor.
- JPEG, JFIF, PNG, BMP, GIF, TIFF, WebP, and ICO display support.

See [CHANGELOG.txt](CHANGELOG.txt) for the full release history.

## The Vibecoding Experiment

Beyond being a fast, tailored 64-bit Windows image viewer, **VibeSee** is a hands-on research project exploring how structured AI-assisted development ("vibecoding") compares to traditional handcrafted software engineering. Built from scratch to **v1.5.0** in roughly 20 hours over 2–3 days, a NESMA Global Function Point Analysis sizes the application at **150 Function Points** — work that would traditionally take a fast senior solo developer 600–900 hours (a 30×–45× speedup). Read the full breakdown, methodology, and benchmark comparison in **[VIBECODING.md](VIBECODING.md)**.

## Inspiration

VibeSee is inspired by the speed, simplicity, and keyboard-first workflow of classic **ACDSee32 v2.4** (1999) — an era when image viewers opened instantly and stayed completely out of your way.

- [ACDSee32 2.4 in action on Windows 95 (YouTube)](https://www.youtube.com/watch?v=3ZfGoQ23UiY)

VibeSee is an independent, modern WPF implementation. 

## Keyboard Shortcuts

### File Browser

| Key or mouse action | Action |
| :--- | :--- |
| `Enter` / double-click | Open the selected folder, supported image, or associated file |
| `Enter` in the address bar | Navigate to the typed path |
| `Up` / `Down`, `PageUp` / `PageDown`, `Home` / `End` | Move the file-list selection |
| `Shift + navigation key` | Extend the current multi-selection from the stable selection anchor |
| Letter or digit | Type ahead to a matching item or drive |
| `Alt + Left` | Go back to the previous folder |
| `Alt + Up` / `Backspace` | Go to the parent folder, or from a drive root to Computer |
| `Ctrl + A` | Select all entries |
| `Ctrl + Shift + A` | Select only supported images |
| `Ctrl + I` | Invert the selection, excluding the parent-folder entry |
| `Ctrl + C` / `Ctrl + X` / `Ctrl + V` | Copy, cut, or paste files |
| `Ctrl + Shift + C` | Copy selected image pixels |
| `Alt + C` / `Alt + M` | Copy or move selected files and folders to a destination folder |
| `Ctrl + Shift + V` | Open the selected image in the Viewer |
| `Ctrl + F` | Open the selected image in the full-screen Viewer |
| `Ctrl + H` | Show or hide hidden and system files outside editable text fields |
| `Ctrl + Shift + M` | Cycle forward through the available Browser view modes outside editable text fields and modal dialogs |
| `Ctrl + Scroll` over the file list | Cycle forward with wheel up or backward with wheel down through the available Browser view modes |
| Drag a Details or Descriptions column divider | Resize that file-list column |
| `Ctrl + O` | Open Options |
| `Ctrl + L` | Open Options on the Slideshow tab |
| `Ctrl + E` | Open the single selected image in the configured external editor |
| `Ctrl + Shift + E` | Show the single selected item in File Explorer |
| `F2` / slow second click on a Name cell | Rename one item; `F2` opens Batch Rename for multiple selected files |
| `Ctrl + D` in Descriptions view | Edit the selected item's `descript.ion` description inline |
| `Delete` / `Shift + Delete` | Move to the Recycle Bin or confirm permanent deletion |
| `Alt + Enter` / `Ctrl + T` | Open Properties on General or Timestamps |
| `Ctrl + Shift + Left` / `Ctrl + Shift + Right` | Rotate the selected JPEG left or right |
| `F5` | Refresh the current folder and preserve the selected item when it still exists; ignored while a text box has focus |
| `Pause` | Start the folder slideshow immediately; ignored while a text box has focus |
| `Shift + F5` | Start the slideshow from the selected image, safely falling back to the first supported image; ignored while a text box has focus |
| `F11` | Maximize or restore the Browser |
| `F1` | Open Keyboard Shortcuts |

### Image Viewer

| Key or mouse action | Action |
| :--- | :--- |
| `Space`, `Right`, `PageDown`, mouse wheel down | Show the next image |
| `Backspace`, `Left`, `PageUp`, mouse wheel up | Show the previous image |
| `Home` / `End` | Show the first or last image |
| `F5` / `S` | Start or stop the slideshow |
| `Shift + F5` | Start the slideshow from the current image when no slideshow is active |
| `Pause` | Start the slideshow from the current image, or pause/resume an active slideshow |
| `Space` during slideshow | Pause or resume |
| `Left` / `Right` during slideshow | Step backward or forward |
| `+` / `=` / `Num+` and `-` / `Num-` | Zoom in or out |
| `Ctrl + mouse wheel up` / `Ctrl + mouse wheel down` | Zoom in or out |
| `*` / `Num*` | Fit to Window without upscaling |
| `/` / `\` / `Num/` | Show actual size (1:1) |
| `Ctrl + Shift + Left` / `Ctrl + Shift + Right` | Rotate the current JPEG left or right |
| `Ctrl + C` | Copy full-resolution image pixels, including unsaved visual rotation |
| `Ctrl + Shift + C` | Copy the current image file |
| `Alt + C` / `Alt + M` | Copy or move the current image file to a destination folder |
| `F2` / `Delete` / `Shift + Delete` | Rename, move to the Recycle Bin, or confirm permanent deletion |
| `Alt + Enter` / `Ctrl + T` | Open Properties on General or Timestamps |
| `Ctrl + O` | Open Options when no slideshow is active |
| `Ctrl + L` | Open Options on the Slideshow tab when no slideshow is active |
| `Ctrl + E` | Open the image in the configured external editor when no slideshow is active |
| `Ctrl + Shift + E` | Show the image in File Explorer when no slideshow is active |
| `Enter` / `Ctrl + F` / `F11` | Toggle true borderless full screen when focus is not in a control that owns `Enter` and no modal dialog is open |
| `F1` | Open Keyboard Shortcuts |
| `Esc` | Stop slideshow, leave full screen, or close the Viewer, in that order |

While Options is open, `Pause` saves the current settings and starts the slideshow when supported images are available; it is ignored while a text box has focus.
| Middle mouse button | Return to the Browser / close the Viewer |

Drag inside a zoomed image to pan it. A middle-button click closes the Viewer.

### Dialogs

| Key or mouse action | Action |
| :--- | :--- |
| `Up` / `Down` | Scroll active Help, Properties, or Options content |
| `PageUp` / `PageDown` | Scroll active content by one page |
| `Home` / `End` | Scroll to the start or end when an editable control does not own the key |
| `Left` / `Right` on a tab header | Select the previous or next tab |
| `Ctrl + Tab` / `Ctrl + Shift + Tab` | Select the next or previous tab |
| `Tab` / `Shift + Tab` | Move focus forward or backward |
| `Enter` | Activate the dialog's safe/default action |
| `F1` in Keyboard Shortcuts | Close Keyboard Shortcuts |
| `Esc` | Close or cancel a dialog that defines a cancel action |
| `Down` from Copy/Move destination | Focus the recent destination list |
| `Delete` in Copy/Move recent folders | Remove the selected recent folder |
| `Alt + B` in Copy/Move | Browse for a destination folder |

## Installation

Portable and installer artifacts do not require a separately installed .NET runtime.

1. Open this repository's [Releases](../../releases) page.
2. Download `VibeSee-Setup-1.6.1.exe` for installation, `VibeSee-v1.6.1-win-x64.zip` for the portable build, or the unsigned `VibeSee-1.6.1-x64.msix` for Microsoft Store submission.
3. Download `SHA256SUMS.txt` from the same release and verify the selected artifact.

The installer supports current-user or all-user installation, image-file associations selected by default (individually optional), an optional desktop shortcut, the Explorer `Browse with VibeSee` folder command, Windows 11 Default Apps registration, and launching VibeSee after installation. Windows may require choosing VibeSee in Default Apps. Uninstall can also remove VibeSee settings and recent-folder history when that cleanup is explicitly confirmed.

VibeSee releases are currently unsigned open-source builds compiled from this repository. GitHub Actions also produces unsigned build artifacts. The MSIX package remains unsigned for Microsoft Store submission. Verify every downloaded artifact against `SHA256SUMS.txt` from the same release before running it. Because the binaries are unsigned, Windows SmartScreen may display a warning. After verifying the checksum, select **More info**, then **Run anyway** if you choose to run the download.

```powershell
$artifact = '.\VibeSee-v1.6.1-win-x64.zip'
$artifactName = Split-Path -Leaf $artifact
$checksumLine = Select-String -Path .\SHA256SUMS.txt -Pattern ([regex]::Escape($artifactName) + '$')
if (-not $checksumLine) { throw 'Artifact not found in SHA256SUMS.txt.' }
$expected = ($checksumLine.Line -split '\s+')[0]
$actual = (Get-FileHash -LiteralPath $artifact -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw 'SHA-256 checksum mismatch.' }
'Checksum verified.'
```

## Requirements and Building from Source

Requirements:

- Windows 11 (`win-x64`)
- .NET 10 SDK for development
- Inno Setup 6 only when building the Windows installer

```powershell
git clone https://github.com/marcelxl/VibeSee.git
cd VibeSee
dotnet build VibeSee.csproj
dotnet run --project VibeSee.csproj
```

Create a self-contained Release publish matching the project release settings:

```powershell
dotnet publish VibeSee.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\publish-standalone
```

The installer, portable ZIP, unsigned MSIX package, and checksums can be produced from the repository root:

```powershell
.\scripts\package-release.ps1
```

The complete versioned release in `release\v<version>` can be produced with:

```powershell
.\build-release.ps1
```
## Disclaimer

VibeSee is provided **"AS IS"**, without warranty of any kind, express or implied. Back up important files before performing destructive or file-modifying operations, including Delete, Move, timestamp changes, metadata operations, and lossless JPEG rotation. You are responsible for verifying the result of those operations.

## Release Verification

VibeSee binaries are currently unsigned open-source builds. Release packaging is defined in this repository and verifies the portable ZIP and installer with SHA-256 hashes published in `SHA256SUMS.txt`. A matching checksum verifies download integrity, but it does not identify a publisher certificate.

VibeSee is a local Windows desktop application. It does not collect, store, or transmit personal data or telemetry. See [PRIVACY.md](PRIVACY.md).

## License

VibeSee is licensed under the [MIT License](LICENSE).
