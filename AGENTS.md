# VibeSee Project Rules & Guardrails

## Tech Stack & Build
- Target framework: .NET 10 WPF (`net10.0-windows`, `win-x64`).
- Language: C# and WPF XAML (all UI strings and code identifiers in English).
- Always run `dotnet build -c Release` after code or XAML changes and confirm zero build errors.

## Core Architecture & Regression Guardrails (DO NOT BREAK)
- **Image Pipeline:** Do NOT alter image decoding, WIC/bitmap rendering pipelines, zoom/pan logic, or thumbnail caching unless explicitly requested.
- **Lossless JPEG & Metadata:** Preserve lossless JPEG rotation behavior and full 4DOS/ACDSee `descript.ion` file format compatibility. Any file rename, batch rename, move, or delete operation must keep `descript.ion` entries synchronized automatically.
- **Themes & Window Chrome:** Preserve dynamic theme switching (`Windows (Auto)` Light/Dark, `Dark`, `Light`, `Warm`, `High Contrast`, `Nord`, `Midnight`, `Classic`), `DwmTitleBarHelper` title bar synchronization, and `AppSettings` theme persistence.
  - All modal dialogs must use the unified themed header banner and high-contrast foreground brushes across every theme.
  - In the `Classic` theme, keep surfaces neutral classic gray (`#D4D0C8` / `#DFDCD5`) with `#000080` navy highlights—never introduce greenish-beige (`#ECE9D8`) tints on buttons, menus, or headers.
- **Keyboard & UX Conventions:**
  - `F2` triggers inline rename for 1 selected file and opens `BatchRenameDialog` for 2+ selected files.
  - During inline file rename, `Home` and `End` move the text caret within the rename `TextBox` rather than jumping in the file list.
  - Vertical menus, submenus, and context menus support circular `Up`/`Down` wrap-around navigation.
  - Custom confirmation dialogs support `Y` (Yes), `N` (No), `Esc` (Cancel/Close), and `Enter` (Default button) whenever focus is not in a `TextBoxBase`.
  - Never show blank hover tooltips when a file's `Description` is empty or whitespace.
- **Startup & File Operations:** Do NOT break command-line direct photo view startup (`App.xaml.cs`), file list context menu actions, `New Folder`/`New File`, or folder `TreeView` navigation.

## Protected Files & Git Safety
- **NEVER** modify `release_notes_1.5*` files.
- **NEVER** run `git tag` or `git push` unless explicitly instructed by the user.
- Do not modify `.github/workflows/build.yml` or Inno Setup (`.iss`) scripts unless the task specifically targets packaging or CI.

## Response & Output Rules (Strict)
- Be terse and direct. No filler, introductions, explanations, or narration.
- Only list created or modified files and the `dotnet build -c Release` status.
