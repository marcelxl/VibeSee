# VibeSee Copilot Instructions

## Architecture constraints

- Build VibeSee as a **64-bit C#/.NET WPF Windows application**. Keep the UI in WPF and follow the existing MVVM patterns when present.
- Use the Windows Imaging Component (WIC), through WPF imaging APIs such as `BitmapImage`, for image decoding. Decode off the UI thread; use `BitmapCacheOption.OnLoad`, close streams after loading, and freeze decoded `BitmapSource` objects before publishing them to the UI.
- Navigate the filesystem directly. **Do not add a database or require a global image index**. Treat filesystem enumeration as authoritative and surface access, deletion, and decode errors.
- Keep decoded images in a bounded in-memory cache. Prioritize the selected image, then asynchronously decode the immediate previous and next images for look-ahead. Cancel or discard stale work when selection changes; never let background work update the UI with an obsolete result.
- Preserve the classic Browser layout (folder tree, file list/thumbnails, preview) and a separate borderless fullscreen Viewer.
- Preserve the ACDSee 2.44 keyboard compatibility baseline from `SPEC.md`, including context-sensitive input: Browser Enter opens, Backspace goes up one level, F2 renames, Delete deletes, and Ctrl+A/C/V/X act on the file selection; Viewer Space/Backspace navigate next/previous, `+`/`=` zoom in, `-` zoom out, `*` fits, `/` shows actual size, Ctrl+F toggles fullscreen, and F5 reloads. Respect focused text inputs and do not invent behavior for unresolved legacy command IDs.
- Fit-to-Window must preserve aspect ratio and **must not upscale small images**. Use `min(1.0, viewportWidth / imageWidth, viewportHeight / imageHeight)` for the fit scale.

## Python scripts

- Run Python scripts with `C:\Python314\python.exe`. Do not assume `python` resolves to the required interpreter.
- Keep scripts focused, report errors explicitly, and do not hide failures behind success-shaped fallbacks.

## Project reference

Use `SPEC.md` for the fuller functional and technical design. Treat its explicitly identified open verification points as unresolved rather than guessing.
