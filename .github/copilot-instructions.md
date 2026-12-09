# VibeSee Engineering Contract

## Response Style

- Always respond concisely without introductions, explanations, summaries, or narration.
- Only list created or modified files and build/test status unless the user explicitly asks for an explanation.

## 1. Project Identity and Core Philosophy

- VibeSee is a high-performance, crash-free Windows 11 image browser and Viewer for `win-x64`, inspired by classic ACDSee workflows.
- Build VibeSee as a 64-bit C#/.NET WPF application. `VibeSee.csproj` targets `net10.0-windows`, enables WPF, nullable reference types, and `PlatformTarget` `x64`.
- Release scripts publish a self-contained `win-x64` application. Do not introduce a 32-bit, cross-platform, web, or non-WPF UI path.
- Keep the UI in XAML/C# WPF. Prefer the existing code-behind/service patterns; do not introduce a large framework or rewrite into another architecture.
- Navigate the filesystem directly. Never add a database, global image index, or indexing prerequisite.
- Treat filesystem enumeration as authoritative. Surface access, deletion, rename, decode, clipboard, and metadata errors; never silently succeed.
- Preserve the classic Browser composition: folder tree, file list/thumbnails, quick preview, toolbar, menus, and status bar.
- Keep `ViewerWindow` as a separate image-viewing surface with borderless full-screen support.
- Optimize for correctness, responsiveness, bounded memory, and crash prevention over feature churn.
- Never re-encode image pixels during metadata or timestamp work. Metadata operations must preserve user files except for the explicitly requested metadata/timestamp bits.

### 100% English Rule

- All UI labels, dialog text, tooltips, status messages, validation text, errors, code comments, `CHANGELOG.txt`, and documentation MUST be 100% English.
- Do not add Dutch or mixed-language user-facing strings, comments, or release notes.
- Keep existing English wording consistent unless a change is explicitly user-visible and documented.

### Keyboard-First Design

- Keyboard-first operation is the flagship interaction principle.
- Every window, dialog, tab, and scrollable view MUST be immediately operable on open without requiring a mouse click.
- Set a useful initial keyboard focus in every new modal.
- Support applicable `Up`/`Down`, `PageUp`/`PageDown`, `Home`/`End`, `Tab`/`Shift+Tab`, `Ctrl+Tab`/`Ctrl+Shift+Tab`, and `Esc` behavior.
- Preserve normal text editing in focused `TextBox`, `DatePicker`, and similar input controls.
- Do not invent legacy commands from `SPEC.md`; an unresolved historical command ID is not an implemented shortcut.

### No Orphan ScrollViewers (Mandatory Dialog Scroll Rule)

- Every modal dialog, Help window, or tab containing a `ScrollViewer` or other potentially overflowing read-only content MUST attach `Helpers/KeyboardScrollBehavior.cs` at the window level.
- `Up`/`Down`, `PageUp`/`PageDown`, `Home`/`End` MUST scroll the active visible content immediately on open, without requiring a click inside the content area.
- Footer buttons (`Close`, `OK`, `Copy List`, or similar) MUST NEVER trap scrolling keys while visible scrollable content is active; `Tab`/`Shift+Tab` moves between buttons and `Esc` closes or cancels the dialog.
- Interactive controls that own arrow keys keep native behavior, including editable (`!IsReadOnly`) `TextBox`, `PasswordBox`, `ComboBox`, `DatePicker`, `Slider`, `RadioButton`, and list, tree, and data-grid selection controls.
- Read-only `TextBox` values may pass `Up`/`Down` and page scrolling to the outer content while retaining their own `Home`/`End` caret and selection behavior.
- Before completing any new or modified dialog, explicitly verify zero-click keyboard scrolling, native input-control navigation, and `Esc` close or cancel behavior.

## 2. Mandatory Shortcut Audit and Parity Rules

- Audit actual handlers and XAML bindings before documenting, changing, or displaying a shortcut.
- **Zero Fabrication Rule:** Never document or display a shortcut that is not implemented and tested in code.
- For every shortcut change, inspect `MainWindow.xaml`, `MainWindow.xaml.cs`, `ViewerWindow.xaml`, and `ViewerWindow.xaml.cs` first.
- `KeyboardShortcutsDialog` in `KeyboardShortcutsDialog.xaml`/`.xaml.cs` is the visible F1 shortcut catalog.
- `KeyboardShortcutsDialog` must remain synchronized with implemented behavior, including conditions and focus restrictions.
- Whenever a shortcut is added, modified, or removed:
  1. Update `KeyboardShortcutsDialog` immediately.
  2. Audit all `InputGestureText`, context menus, and toolbar tooltips in `MainWindow` and `ViewerWindow`.
  3. Update `README.md` shortcut/control tables in the same change.
  4. Verify shortcut conflicts across the Browser, Viewer, dialogs, text inputs, menus, and slideshow mode.
  5. Re-run the actual shortcut paths; do not rely on labels as proof of implementation.
- Keep shortcut descriptions concise and action-oriented. State availability limits such as "JPEG only" or "file-list focus" when relevant.

### Canonical Shortcut Boundaries

- Reserve `F1` for opening/closing `KeyboardShortcutsDialog` and expose it as `Help -> Keyboard Shortcuts...` in both `MainWindow` and `ViewerWindow`.
- The current host windows implement F1-open; the modal currently closes through its cancel/default Close button and `Esc`. Implement close-on-F1 in the dialog before documenting that variant as available.
- `F11` MUST maximize/restore `MainWindow`, retaining the title bar and taskbar.
- `F11` MUST toggle true borderless full screen in `ViewerWindow`.
- `Alt+Enter` MUST open the extensible `PropertiesDialog` on `PropertiesTab.General` in both windows.
- Handle `Key.System`/`SystemKey` for `Alt+Enter` where WPF supplies it, and set `e.Handled = true` to suppress the Windows system ding.
- `Ctrl+T` MUST open `PropertiesDialog` directly on `PropertiesTab.Timestamps` in both windows.
- Preserve the ACDSee Option B clipboard split:
  - `MainWindow`: `Ctrl+C` copies files; `Ctrl+Shift+C` copies image pixels.
  - `ViewerWindow`: `Ctrl+C` copies image pixels, including unsaved visual rotation; `Ctrl+Shift+C` copies the file.
- Preserve `DragDropEffects.Copy` as Explorer effect `1` and `DragDropEffects.Move` as effect `2` through the `"Preferred DropEffect"` clipboard format.
- Preserve the actual Browser navigation/type-ahead, selection, rename/delete, rotation, slideshow, and parent-folder handlers when changing input routing.
- Preserve the actual Viewer navigation, zoom, fit, 1:1, rotation, slideshow, fullscreen, file, and metadata handlers when changing input routing.
- Fit-to-Window MUST preserve aspect ratio and MUST NOT upscale: `min(1.0, viewportWidth / rotatedWidth, viewportHeight / rotatedHeight)`.

### Focus, Menus, and Slideshow Guards

- Never hijack typing when `Keyboard.FocusedElement` is a `TextBox`; the address bar and editable dialogs retain first priority.
- Route other shortcut commands only from the correct context and selection state.
- Suppress non-slideshow commands and context menus while Viewer slideshow mode is active, except explicitly supported slideshow controls.
- Restore/preserve file-list focus after `MainWindow` dialogs, refreshes, renames, deletions, navigation changes, and F11 maximize/restore.
- `Alt+Enter`, F1, F11, clipboard operations, and slideshow guards must not produce duplicate actions from bubbling handlers.
- Right-click an unselected row: select only that row before opening its context menu.
- Right-click an already-selected item in a multi-selection: preserve the full selection.
- Keyboard context-menu opening must receive the same correct selection and enabled states as mouse context-menu opening.
- Keep top menus, context menus, and toolbar buttons synchronized and visually disabled when inapplicable.

## 3. Protected Core Architecture

- Do NOT modify `Services/ImageDecodeService.cs` or `Services/LosslessJpegOrientationService.cs` unless the user explicitly requests it.
- Reuse shared classes from `Services/` between `MainWindow` and `ViewerWindow`; do not duplicate business logic in window code.
- Current shared services are:
  - `ExifMetadataService`, `FileRenameService`, `FileSystemImageSource`, and `ImageCacheService`.
  - `ImageClipboardService`, `ImageDecodeService`, `ImagePropertiesService`, and `LosslessJpegOrientationService`.
  - `PermanentDeleteService`, `ShellIconService`, `TimestampService`, and `WallpaperService`.
- Current shared models are `BrowserEntry`, `FolderTreeNode`, `ImageEntry`, and `SlideshowOptions`.
- Keep `PropertiesDialog` modular and tab-extensible. Current tabs are `General`, `EXIF & Metadata`, and `Timestamps`, represented by `PropertiesTab`.
- Add future metadata/file-tool tabs through existing services or new single-purpose services; do not grow `PropertiesDialog.xaml.cs` into an unrelated utility layer.
- Preserve `ViewerWindow`'s Canvas-based zoom and pan architecture:
  - Outer viewport Grid: `ClipToBounds="True"`.
  - Canvas: `ClipToBounds="False"`.
  - Image: `ClipToBounds="False"`.
- Preserve bounded cache use and current/prefetch priority in `ImageCacheService`; never retain unbounded decoded images.
- Decode current Viewer imagery first, then asynchronously prefetch immediate neighbors; cancel or discard stale work.
- Do not let background work publish an obsolete image, status, selection, or folder result to the UI.
- Treat filesystem watchers as invalidation hints, not an index. Debounce and re-enumerate the authoritative directory.
- `SPEC.md` remains supporting design context, but implemented handlers and tests win when old specification text conflicts. Unresolved verification points remain unresolved.

## 4. VibeSee Modal Dialog Design System

- Use a dark blue gradient header from `#0D1628` to `#162642`.
- Include a concise title and, when useful, a target filename, path, or contextual subtitle.
- Use the signature accent bar from `#00D4FF` through `#FF8C42` to `#E03E8C`.
- Use a clean white content surface `#FFFFFF`.
- Use a light gray footer `#F3F5F8` for primary/secondary actions and rounded or softly cornered buttons.
- Reuse the visual language of `AboutWindow`, `PropertiesDialog`, `SlideshowSettingsDialog`, `RenameDialog`, and `KeyboardShortcutsDialog`.
- Keep modal behavior consistent: `WindowStartupLocation="CenterOwner"`, an owner, no unnecessary taskbar entry, and predictable close behavior.
- Every destructive confirmation MUST default focus to Cancel and mark Cancel with `IsCancel="True"`.
- For permanent `Shift+Delete` confirmation, accidental `Enter` MUST never confirm destruction.
- Set `IsDefault="True"` only on a safe, non-destructive action.
- Make Tab/Shift+Tab order logical and visible; do not require a pointer to reach primary content or the safe exit.
- Make `Esc` close/cancel only where the dialog defines safe cancel semantics. Explicit custom exceptions must document their choice.
- Keep dialog content scrollable and bounded to reasonable screen dimensions.

## 5. Lock-Free File I/O, Metadata, and Cache Coherency

- Open read-only image/metadata files with `FileShare.ReadWrite | FileShare.Delete` so VibeSee does not lock user files.
- Read EXIF and image headers through WIC with `BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile` and `BitmapCacheOption.None` when pixel buffers are unnecessary.
- Full image decode is required to use `BitmapCacheOption.OnLoad` and must occur off the UI thread, close its stream, and freeze the resulting `BitmapSource`.
- Reuse `ExifMetadataService` for properties metadata and `TimestampService` for EXIF Date Taken; do not add competing readers.
- Do not mutate pixels for EXIF, metadata, display properties, timestamps, or clipboard operations unless the operation explicitly requires a visual transform copy.
- Lossless rotation is allowed only through `LosslessJpegOrientationService`; preserve JPEG scan data and existing timestamps.
- Evict affected exact paths and folder prefixes from both `ImageCacheService` and `ImagePropertiesService` after rename, delete, move, paste, and lossless rotation.
- Use `Invalidate` for a file and `InvalidateDirectory` for folder-prefix effects.
- `FileRenameService` currently invalidates old/new file paths or directory prefixes; preserve and extend this behavior in equivalent file operations.
- After timestamp changes, invalidate or refresh properties and previews even when pixel bytes did not change.
- Keep memory bounded: respect `MaximumImages`/`MaximumBytes`, freeze published bitmaps, and evict deterministically.

## 6. WPF Lifecycle, Concurrency, and Win32 Crash Prevention

### Startup Event Guards

- For every WPF window/dialog with XAML-wired `Checked`, `Unchecked`, `TextChanged`, `SelectedDateChanged`, or `SelectionChanged`, guard handlers with `if (!_isInitialized) return;` when they can fire during control population.
- Set `_isInitialized` only after `InitializeComponent()` and initial control population/selection are complete.
- `PropertiesDialog` is the verified reference pattern; preserve its guard around timestamp and tab events.
- Do not add more startup flags when a control-level or event-semantics fix is sufficient.

### Race and Collection Safety

- Keep `MainWindow`'s monotonic `_navigationVersion` and discard stale async or Dispatcher continuations during rapid startup, navigation, refresh, and keyboard input.
- Capture a generation/version before asynchronous work and re-check it after every awaited or dispatched boundary before mutating UI state.
- Guard tree synchronization with the current `_syncingTree` flag.
- Iterate collection snapshots with `.ToList()` when mutating observable collections or folder-tree children.
- Guard against null visual containers, including `ContainerFromItem`, `ContainerFromIndex`, hit-test results, and absent selected items.
- Prefer cancellation and generation checks over broad catches that hide stale-work bugs.

### Cancellation and Async Safety

- Capture each `CancellationToken` before asynchronous work; re-check cancellation after await and before publishing.
- Do not dispose a `CancellationTokenSource` while pending tasks still read it without a verified ownership/lifetime pattern.
- `async void` is reserved for event handlers; wrap it so cancellation, `ObjectDisposedException`, I/O failures, and expected Win32 failures cannot escape to the WPF Dispatcher.
- Do not use fire-and-forget tasks without explicit cancellation, stale-result checks, and surfaced expected errors.
- Use `ConfigureAwait(false)` in service/background paths where no UI context is required; resume UI work through the Dispatcher.

### Win32, P/Invoke, and GDI Safety

- Use explicit `[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]` for Unicode native structures.
- Use `Marshal.SizeOf<T>()` and initialize native `cbSize`/equivalent members before calls.
- Check `hIcon != IntPtr.Zero` before `Imaging.CreateBitmapSourceFromHIcon`.
- Destroy native icons in `finally`; never leak `HICON` handles.
- Freeze every `BitmapSource` before caching, cross-thread publication, or long-lived shell-icon use.
- Never block the WPF UI thread for drives, UNC paths, offline/disconnected network shares, or slow shell/icon operations.

### Defensive Metadata and Clipboard Handling

- Wrap each WIC metadata query independently; one malformed property must not suppress all usable metadata.
- Trim trailing `\0` from metadata strings.
- Decode WIC unsigned/signed bit-packed rationals with checked unsigned/signed interpretation and zero-denominator guards.
- Reject EXIF date strings beginning with the invalid sentinel `0000:`.
- Clamp supported NTFS/file timestamp years to `1601` through `9999`.
- Keep clipboard writes inside `ImageClipboardService` with a short retry loop for `COMException` such as `CLIPBRD_E_CANT_OPEN`.
- Never retry indefinitely or block the UI long enough to freeze the application.

## 7. Browser Selection, Virtual Views, and Menu Invariants

- Treat the virtual `Computer` root and `..` parent entry as navigation-only virtual entries.
- Disable copy, cut, paste, rename, timestamp, properties, wallpaper, and destructive actions when the active virtual entry cannot be operated on.
- Silently strip `..` and other non-mutable virtual entries from multi-selection batches.
- Extended multi-selection is the Browser contract in both Details and Thumbnail modes; keep `Ctrl`/`Shift` behavior native and predictable.
- Refresh menu, toolbar, and context-menu states on selection changes, folder changes, refresh completion, and `ContextMenuOpening`.
- Preserve user multi-selection during right-click on an already-selected item.
- Refocus and reselect a valid Browser entry after rename/delete/refresh where a continuation exists.
- Keep `Computer` drive ordering, drive-letter type-ahead, unready-drive handling, and parent navigation to the virtual root intact.
- Validate any restored/persisted window bounds against `SystemParameters.VirtualScreenLeft`, `VirtualScreenTop`, `VirtualScreenWidth`, and `VirtualScreenHeight`.
- That multi-monitor validation is a required future invariant; it is not evidence of an existing service or persistence feature until implemented and tested.
- Do not add a settings/database subsystem merely to satisfy the window-bounds rule. A future window-state service, if needed, must remain local and optional.

## 8. Documentation, Build, and Git Workflow

### Release & Documentation Hygiene

- For every new feature or performance improvement implemented on a `feature/vX.Y` branch:
  1. Ensure the project version in `VibeSee.csproj` and every UI version display match the active branch version as `X.Y.0`.
  2. Add or update the feature under `Version X.Y.0 (in development)` at the top of `CHANGELOG.txt` without modifying released historical sections.
  3. Update `README.md` so the active version highlights and shortcut/feature documentation remain synchronized with the implemented behavior.
- Keep `CHANGELOG.txt` as strict plain text with 100% English content.
- Do NOT use Markdown `#` headings in `CHANGELOG.txt`.
- Add every user-facing change under the active `Version ... (in development)` section.
- Always preserve the `## Inspiration` section in `README.md`, including the ACDSee32 2.4 link `https://www.youtube.com/watch?v=3ZfGoQ23UiY`.
- Keep `README.md` shortcut/control tables synchronized with `KeyboardShortcutsDialog` and actual code.
- Preserve an "AS IS" warranty/liability disclaimer and license notice in public release documentation. Audit their presence before release; do not claim the repository already contains absent text.
- Update directly related documentation when behavior or shortcuts change.
- When preparing future releases (v1.6.0+), append a new row to the `Version & Sizing Log` table in `VIBECODING.md` and keep `VIBECODING.md` included in release packages.
- Run Python scripts only with `C:\Python314\python.exe` when explicitly needed; do not assume `python` is correct.
- Keep scripts focused and fail loudly. Never hide a failure behind a success-shaped fallback.

### Verification Gate

- Before finishing a code or XAML change, ensure no stale `VibeSee.exe` process is running.
- From the repository root, run `dotnet build VibeSee.csproj`.
- Require exactly 0 errors and 0 warnings.
- For shortcut changes, also manually verify F1 catalog parity, menu/context labels, toolbar tooltips, text-input priority, and slideshow guards.
- For XAML lifecycle changes, verify clean startup with event handlers guarded and no Dispatcher exception.
- Report the exact build command and final result. Do not declare completion for a suppressed, partial, or failed build.

### Git Safety

- NEVER automatically run `git add`, `git commit`, `git push`, `git reset`, `git checkout --`, or any destructive Git command unless the user explicitly requests it.
- Do not stage, commit, amend, push, or rewrite history as part of implementation unless explicitly authorized.
- Preserve unrelated worktree changes; never revert user edits.
- Use non-destructive, read-only Git inspection for status and diff verification.

## Output Style
- Be concise. Skip step-by-step narration between tool calls.
- Do not repeat unchanged code or restate the prompt.
- End with max 3 bullet points: what changed, files touched, and `dotnet build` result.
- Be terse. Do not narrate steps or explain obvious changes.
- Report only: modified files (bullet list), build/test result, and any errors.