# VibeSee: A Real-World Vibecoding Case Study

## Why VibeSee Exists

**VibeSee** started with a dual purpose. First, I wanted a fast, lightweight, 64-bit Windows 11 image browser and viewer tailored exactly to my own workflow — inspired by the classic, no-nonsense speed of early ACDSee, modernized on C# / .NET 10 WPF. Second, and just as importantly, VibeSee is an empirical **vibecoding research project**: a real-world test to measure how AI-assisted development compares to traditional handcrafted software engineering when building a complete, shippable desktop application from scratch.

From initial concept to **v1.5.0** — including a multi-pane browser, full-screen viewer, lossless JPEG rotation, 4DOS/ACDSee `descript.ion` support, seven custom themes, vector icons, and a production-grade Windows installer — the entire application was built in roughly **2 to 3 days (~20 hours)**.

---

## Method: Structured Vibecoding, Not Blind Prompting

A common misconception about vibecoding is that it means handing the keyboard to an AI and hoping for the best. In practice, getting a clean, stable desktop application at this speed required strict engineering discipline:

- **Human-led architecture and scope:** Every feature, UI layout, keyboard shortcut, and file-system behavior was specified up front with clear acceptance criteria.
- **Explicit regression guardrails:** Once core components were verified (such as image decoding, lossless JPEG orientation, clipboard handling, and viewer zoom/pan), they were explicitly locked as "do not touch" boundaries in subsequent prompts.
- **Small, verifiable increments:** Changes were scoped into tight, single-purpose tasks, compiled (`dotnet build`), visually and functionally verified on Windows 11, and committed cleanly to Git feature branches.
- **Empirical verification:** Nothing was assumed to work based on generated code alone — every feature, edge case (such as OneDrive paths, file locks, and Windows 11 file associations), and installer build was tested live.

---

## Functional Size: NESMA Global Function Point Analysis (v1.5.0)

To compare this effort objectively against traditional software development, VibeSee **v1.5.0** was sized using a **NESMA Global Function Point Analysis (FPA)**. In a Global FPA, data functions are rated *Low* (ILF = 7 FP, EIF = 5 FP) and transactional functions are rated *Average* (EI = 4 FP, EQ = 4 FP, EO = 5 FP).

| Category | Functional Components in VibeSee v1.5.0 | Count | Weight | Subtotal |
| :--- | :--- | :---: | :---: | :---: |
| **ILF** *(Internal Logical Files)* | `AppSettings`, `RecentFolders`, `descript.ion` metadata files | 3 | 7 FP | **21 FP** |
| **EIF** *(External Interface Files)* | File system (drives, folders, OneDrive), Images & EXIF metadata, Windows Shell / Clipboard / Wallpaper | 3 | 5 FP | **15 FP** |
| **EI** *(External Inputs)* | Open/navigate folder, Open image, Rename (`F2`), Edit Description (`Ctrl+D`), Delete (Recycle Bin), Permanent Delete (`Shift+Del`), Lossless Rotate L/R, Copy/Cut/Paste File, Copy Image, Copy/Move to Folder, Set Wallpaper, Change Timestamp (`Ctrl+T`), External Editor / Shell actions, Save Options & Theme, Clear Recent Folders, Slideshow Settings | 16 | 4 FP | **64 FP** |
| **EQ** *(External Inquiries)* | Folder TreeView (incl. sync), Details view (sort/resize), Descriptions view, Thumbnails view (incl. tooltips), Quick Preview, ViewerWindow (zoom/pan/nav), Properties & EXIF dialog, Keyboard Shortcuts (`F1`), About dialog, Recent Folders menu | 10 | 4 FP | **40 FP** |
| **EO** *(External Outputs)* | Slideshow playback (timed cycling), Status bar aggregations (item/image counts & total MB per selection) | 2 | 5 FP | **10 FP** |
| **Total** | | **34** | | **150 FP** |

### Beyond the 150 Function Points
Standard FPA only measures user-facing functional size. Several non-trivial engineering deliverables were built in the same 2–3 day window without adding a single point to the count above:

- **Seven complete themes and custom vector iconography** (`Themes/*.xaml`, `Resources/Icons.xaml`).
- **Multi-tier asynchronous performance architecture** (`ImageDecodeService`, `ImageCacheService`, `QuickPreviewCacheService`, `ImagePrefetchCacheService`).
- **True lossless JPEG rotation** without re-encoding.
- **Production Windows distribution pipeline:** Inno Setup installer with per-user/all-users support, Windows 11 Default Apps & `DefaultIcon` registration, Explorer *"Browse with VibeSee"* context menu, `App Paths`, ReadyToRun native compilation, and automated SHA-256 release packaging.

---

## Vibecoding vs. Traditional Handcrafted Development

Using industry productivity benchmarks (ISBSG averages for .NET desktop applications vs. an experienced solo developer working without corporate meeting overhead), 150 Function Points translates as follows:

| Approach | Benchmark Productivity | Estimated Effort (150 FP) | Indicative Cost (€95/hr) |
| :--- | :--- | :--- | :--- |
| **Traditional Enterprise Team** *(ISBSG .NET average)* | 8 – 12 hrs / FP | **1,200 – 1,800 hours** *(7.5 – 11 person-months)* | €114,000 – €171,000 |
| **Fast Senior Solo Developer** *(handcrafted, no overhead)* | 4 – 6 hrs / FP | **600 – 900 hours** *(3.5 – 5.5 months full-time)* | €57,000 – €85,500 |
| **VibeSee (Structured Vibecoding)** *(~20 hrs over 2–3 days)* | ~0.13 hrs / FP | **~20 hours** *(2 – 3 days)* | ~€1,900 |

In this case study, structured vibecoding delivered roughly a **30× to 45× speedup** compared to a fast senior developer coding by hand, and **60×+** compared to a conventional project team.

## Benchmark: VibeSee v1.5.0 vs. Classic ACDSee32 (v2.44)

| Product | NESMA Global FPA | Estimated effort / implementation |
| :--- | :--- | :--- |
| **Classic ACDSee32 v2.44** | **203 FP** across 46 functions: 4 ILF (28 FP), 4 EIF (20 FP), 24 EI (96 FP), 11 EQ (44 FP), 3 EO (15 FP) | **2,000–3,000 hours** in C/C++ Win32 |
| **VibeSee v1.5.0** | **150 FP** — about **74%** of ACDSee32's functional scope | Built in **~20 hours** on C# / .NET 10 WPF |

The remaining **53 FP** in ACDSee32 cover Batch Rename, Batch Convert/Save As, Find/Search, Favorites, Printing/Contact Sheets, TWAIN acquire, ZIP browsing, and MAPI email. VibeSee instead adds modern capabilities including **seven themes, vector icons, native OneDrive sync, and Windows 11 Default Apps integration**.

---

## Key Takeaways

1. **AI eliminates implementation friction, not engineering judgment.** The biggest time savings came from WPF/XAML styling, theme consistency, Win32 shell interop, dialog wiring, and Inno Setup scripting — tasks that are tedious and time-consuming by hand.
2. **Architecture and guardrails are the force multiplier.** Without clear separation of services, strict "do not touch" boundaries, and immediate manual testing, velocity quickly degrades into regression loops.
3. **Custom personal software is viable again.** Software tailored to exact personal preferences — once economically unrealistic to build from scratch — can now be designed, built, packaged, and shipped over a weekend.

---

## Version & Sizing Log

This document evolves alongside VibeSee. Future releases will append their functional delta here.

| Version | Date | Functional Size (NESMA Global FPA) | Notes |
| :--- | :--- | :---: | :--- |
| **v1.5.0** | Dec 2026 | **150 FP** | Baseline full-application count (v1.0.0 → v1.5.0 built in ~20 hours over 2–3 days) |
| **v1.6.1** | Dec 2026 | Not yet assessed | Batch Rename, Explorer integration, theme refinements, and expanded image associations; no updated FPA has been performed. |
