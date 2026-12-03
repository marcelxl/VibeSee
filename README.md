<table>
  <tr>
    <td><img src="Assets/VibeSeeLogo.png" alt="VibeSee logo" width="96"></td>
    <td>
      <h1>VibeSee</h1>
      <p><em>Fast, lightweight 64-bit image viewer for Windows 11</em></p>
    </td>
  </tr>
</table>

![Platform](https://img.shields.io/badge/Platform-Windows%2011%20(x64)-0078D6?style=flat-square&logo=windows)
![Runtime](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square&logo=dotnet)
![Architecture](https://img.shields.io/badge/Database-Zero%20(Direct%20FS)-2EA44F?style=flat-square)
![Version](https://img.shields.io/badge/Release-v1.1.0-orange?style=flat-square)

---

## The story behind VibeSee

Anyone who worked with digital photos, wallpapers, or pixel art in the late 1990s may remember a legendary 32-bit image viewer from the Windows 95/98 era. When computers had only a few dozen megabytes of memory, it started in a fraction of a second, browsed hundreds of images without delay, and moved through entire folders with a press of Space or a turn of the mouse wheel.

Over time, that generation of viewers grew heavier: cumbersome SQL databases, mandatory cloud connections, slow indexers, and crowded menus took the place of speed and simplicity.

**VibeSee** brings that responsive feel to **Windows 11 (x64)**—not as a superficial clone, but as a carefully engineered revival. No background services, hidden catalog files, or telemetry. Just you, your filesystem, and speed.

---

## From a 32-bit binary to a modern architecture

VibeSee was built through a structured **reverse-engineering and *vibe-coding* process**, combining classic binary analysis with modern AI agents.

### Phase 1: Decompilation and behavior analysis with Ghidra

To understand why a late-1990s image viewer felt so immediate and responsive, an original 32-bit Win32 executable from that era was analyzed in **Ghidra**. Rather than copying code, the work focused on understanding its underlying behavior:

* **Three-panel Browser architecture:** How the folder tree, immediate *Quick Preview*, and file list stay in sync without blocking I/O.
* **Keyboard and mouse behavior:** How keys such as `Space`, `Backspace`, `Enter`, `Esc`, `+`, `-`, `*`, `/`, and the mouse wheel make browsing feel natural.
* **Fit-to-Window scaling:** Large photos are scaled down to fit, while small icons and pixel art are **never** blurred by being enlarged beyond their 100% native size.

### Phase 2: GhidraMCP — connecting a disassembler to an AI agent

The analysis accelerated when **Ghidra** was connected to an AI agent in Visual Studio Code (`ghidra_mcp`) through the **Model Context Protocol (MCP)**.

* The agent could inspect functions, Win32 message loops, accelerator tables, and UI command IDs in the open Ghidra session.
* Findings were first captured in a clear, platform-independent feature specification (`SPEC.md`). Implementation began only after the behavior had been documented.

### Phase 3: Extracting and redrawing HiDPI vector assets

Original 16×16 toolbar bitmaps and icons from 1998 can look pixelated on modern 4K monitors at 150% or 200% Windows scaling.

* Automated Python scripts (`pefile` and `Pillow`) analyzed the original UI icons and toolbar strips to map their visual style and colors.
* Toolbar buttons were then redrawn as crisp **XAML vector icons** (`DrawingImage` and `GeometryDrawing` in `Resources/ToolbarIcons.xaml`) with pixel alignment, so they render sharply at both 100% and 200% DPI.

### Phase 4: A modern 64-bit .NET 10 WPF engine

Under the classic exterior is a modern **64-bit .NET 10 WPF engine**, without legacy baggage:

* **Asynchronous WIC decoding and look-ahead cache:** While you view image *N*, a thread-safe LRU cache (`ImageCacheService`) decodes images *N-1*, *N+1*, and *N+2* on a background thread, using `BitmapCacheOption.OnLoad` and `.Freeze()`. Browsing feels immediate.
* **EXIF orientation and DPI normalization:** Portrait photos are automatically oriented using EXIF metadata. Unusual DPI headers, such as 72 or 300 DPI, are normalized to 96 DPI so images do not shift or get clipped unexpectedly.

---

## Features

### Features in VibeSee 1.1.0

* **Fullscreen slideshow:** Start with `F5` or `S`; configure the interval, loop, and shuffle options. Press `Space` to pause or resume. The cursor hides automatically during playback.
* **Lossless JPEG EXIF rotation:** Save rotations while preserving metadata and file timestamps. Rotation is limited to JPEG files, and a save confirmation prompt lets you save or discard changes (`Esc` selects No).
* **Smooth zoom and pan:** Canvas-based rendering prevents zoomed images from clipping at the viewport edges.
* **Descriptive toolbar tooltips:** Hover over toolbar buttons to see their descriptions and keyboard shortcuts. Disabled rotation buttons are visibly muted.
* **Automatic folder refresh:** A `FileSystemWatcher` refreshes the file list after cut or external move operations, so moved files disappear cleanly without preview errors.
* **Correct copy and cut behavior:** Copy (`Ctrl+C`) leaves the original file in place; Cut (`Ctrl+X`) moves it.
* **Reset rotation on navigation:** Moving to another image no longer carries over the previous image's rotation state.
* **Updated branding and About dialog:** The stylized eye logo is used for the application, taskbar, installer, and About dialog. The redesigned About dialog shows runtime details and a clickable GitHub link.
* **Version in the window title:** The main window displays the application version; the application and installer are versioned `1.1.0`.

### Features in VibeSee 1.0.0

* **Classic three-panel Browser:** Folder tree at the upper left, immediate *Quick Preview* at the lower left, and a fast file list or thumbnail view on the right, with no database or indexing.
* **Borderless fullscreen Viewer:** Switch between the Browser, Viewer, and a deep-black (`#000000`) fullscreen mode.
* **Look-ahead image cache:** Multithreaded caching of nearby images keeps browsing responsive.
* **EXIF orientation and DPI normalization:** Automatically orient photos using EXIF metadata and normalize unusual DPI headers to 96 DPI.
* **File operations:** Select, copy, cut, paste, rename, and move files to the Recycle Bin.
* **Zoom and rotation:** Fit to Window without enlarging small images, view at 1:1 native size, zoom continuously, and rotate 90° left or right.
* **Broad format support:** Supports `.jpg`, `.jpeg`, `.png`, `.bmp`, `.gif`, `.tif`, `.tiff`, `.webp`, and `.ico`.
* **Standalone Windows application and installer:** A self-contained 64-bit Windows executable runs without an installed .NET runtime; the Windows installer supports optional file associations.

See [CHANGELOG.txt](CHANGELOG.txt) for the full release history.

---

## Keyboard shortcuts and controls

### Browser

| Key or mouse action | Action |
| :--- | :--- |
| `Enter` / double-click | Open the selected file, folder, or image |
| `Backspace` | Go up one folder |
| `F2` / `Delete` | Rename the selected file / move it to the Recycle Bin |
| `Ctrl + A` | Select all files |
| `Ctrl + C` / `Ctrl + X` / `Ctrl + V` | Copy / cut / paste files |
| `Alt + C` / `Alt + M` | Copy / move selected files or folders to a destination folder |
| `Ctrl + F` | Open the full-screen Viewer |
| `Ctrl + O` | Open Options |
| `Ctrl + E` | Open the single selected image in the external editor |
| `Ctrl + Shift + E` | Show the single selected file or folder in File Explorer |
| `Alt + Enter` / `Ctrl + T` | Open Properties / open the Timestamps tab |
| `F5` | Start a slideshow |
| `F11` | Maximize / restore the Browser window |
| `F1` | Open Keyboard Shortcuts |
| `Ctrl + Shift + Left` / `Ctrl + Shift + Right` | Rotate the selected JPEG left / right |

### Viewer

| Key or mouse action | Action |
| :--- | :--- |
| `Space` / `PageDown` / `Right Arrow` / mouse wheel down | Next image |
| `Backspace` / `PageUp` / `Left Arrow` / mouse wheel up | Previous image |
| `Home` / `End` | First / last image |
| `F5` / `S` | Start or stop the slideshow |
| `Space` (during a slideshow) | Pause or resume |
| `+` / `-` / `Ctrl + mouse wheel` | Zoom in / out |
| `*` / `/` | Fit to Window / 1:1 native size |
| `Ctrl + Shift + Left` / `Ctrl + Shift + Right` | Rotate a JPEG left / right |
| `Alt + C` / `Alt + M` | Copy / move the current image file to a destination folder |
| `Ctrl + F` / `F11` | Toggle full screen |
| `Ctrl + O` | Open Options when no slideshow is active |
| `Ctrl + E` | Open the current image in the external editor when no slideshow is active |
| `Ctrl + Shift + E` | Show the current image in File Explorer when no slideshow is active |
| `Alt + Enter` / `Ctrl + T` | Open Properties / open the Timestamps tab |
| `F1` | Open Keyboard Shortcuts |
| `Esc` / middle mouse button | Return to the Browser or close fullscreen |

### Dialogs

| Key or mouse action | Action |
| :--- | :--- |
| `Up` / `Down` | Scroll active Help or Properties content |
| `PageUp` / `PageDown` | Scroll active Help or Properties content by one page |
| `Home` / `End` | Scroll to the start / end when a read-only text box is not focused |
| `Left` / `Right` | Switch tabs when a tab header has focus |
| `Ctrl + Tab` / `Ctrl + Shift + Tab` | Switch to the next / previous tab |
| `Tab` / `Shift + Tab` | Move between dialog controls |
| `Down` from a destination path / `Delete` in recent folders | Move into recent destinations / remove the selected recent folder in Copy/Move |
| `Alt + B` | Browse for a destination folder in Copy/Move |
| `F1` | Close Keyboard Shortcuts |
| `Esc` | Close or cancel a dialog that defines a cancel action |

---

## Installation and verification

You do not need the .NET runtime or other additional software to run VibeSee:

1. Go to this repository's **[Releases](../../releases)** page.
2. Download **`VibeSee-Setup-1.1.0.exe`** for a full Windows installation with optional file associations, or **`VibeSee-1.1.0-win-x64.zip`** for the portable version. Extract the ZIP and run `VibeSee.exe`.
3. Download **`SHA256SUMS.txt`** from the same release to verify the artifact you selected.

VibeSee is an independent open-source release without a commercially trusted code-signing certificate. Your browser may show a warning when downloading it, and Windows SmartScreen may show a warning the first time you run it. If you trust the release, select **More info** > **Run anyway**. If Windows blocks a downloaded file, right-click it in File Explorer, select **Properties**, then on the **General** tab select **Unblock** (if shown) and **Apply**. For a portable download, you can unblock the ZIP before extracting it.

### SHA256 Checksum Verification

Run this in PowerShell from the folder containing the downloaded ZIP and `SHA256SUMS.txt`:

```powershell
$artifact = '.\VibeSee-1.1.0-win-x64.zip'
$artifactName = Split-Path -Leaf $artifact
$checksumLine = Select-String -Path .\SHA256SUMS.txt -Pattern ([regex]::Escape($artifactName) + '$')
if (-not $checksumLine) { throw 'Artifact not found in SHA256SUMS.txt.' }
$expected = ($checksumLine.Line -split '\s+')[0]
$actual = (Get-FileHash -LiteralPath $artifact -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw 'SHA-256 checksum mismatch.' }
'Checksum verified.'
```

Change `$artifact` to the installer filename to verify the installer instead.

---

## Build and release

To work on VibeSee, you will need:

* Windows 11 (`x64`)
* [.NET 10 SDK](https://dotnet.microsoft.com/)
* [Inno Setup 6](https://jrsoftware.org/isinfo.php) (only to build the Windows installer)

### Develop and run

```powershell
git clone https://github.com/marcelxl/VibeSee.git
cd VibeSee
dotnet run
```

### Package release artifacts

Run the packaging script from the repository root. It creates a self-contained `win-x64` portable ZIP and `SHA256SUMS.txt` in `release/`. If Inno Setup 6 is installed, it also builds and includes the Windows installer.

```powershell
.\scripts\package-release.ps1
```

### Build a signed release

Run the release script from PowerShell. It publishes the self-contained `win-x64` application, signs it, and builds and signs the installer:

```powershell
.\build-release.ps1
```

---
