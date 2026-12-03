# 👁️ VibeSee

> **Een liefdesbrief aan de gouden eeuw van razendsnelle 32-bit Windows-utilities — herbouwd vanaf de grond in native 64-bit .NET 10 WPF met behulp van Ghidra, MCP en AI-gedreven engineering.**

![Platform](https://img.shields.io/badge/Platform-Windows%2011%20(x64)-0078D6?style=flat-square&logo=windows)
![Runtime](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?style=flat-square&logo=dotnet)
![Architecture](https://img.shields.io/badge/Database-Zero%20(Direct%20FS)-2EA44F?style=flat-square)
![Version](https://img.shields.io/badge/Release-v1.0.0-orange?style=flat-square)

---

## 📖 Het verhaal achter VibeSee

Wie eind jaren '90 met digitale foto's, wallpapers of pixel-art werkte, herinnert zich waarschijnlijk **die ene legendarische 32-bit image viewer** uit het Windows 95/98-tijdperk. In een tijd waarin computers nog op enkele tientallen megabytes werkgeheugen draaiden, startte dat programma binnen een fractie van een seconde op, bladerde het zonder enige vertraging door honderden afbeeldingen en liet het je met één druk op de spatiebalk of een draai aan het muiswiel door complete mappen vliegen.

Later werd die klassieke generatie viewers helaas steeds zwaarder: logge SQL-databases, verplichte cloud-koppelingen, trage indexeerders en een overdaad aan menu's namen de plaats in van pure snelheid en eenvoud.

**VibeSee** brengt dat exacte gevoel terug naar **Windows 11 (x64)** — niet als een oppervlakkige kloon, maar als een technisch onderbouwde herrijzenis. Geen achtergrondservices, geen verborgen catalogusbestanden, geen telemetrie. Alleen jij, je bestandssysteem en pure snelheid.

---

## 🔬 Van 32-bit Binary naar Moderne Architectuur: Het Proces

VibeSee is niet gebouwd op basis van vage herinneringen, maar via een gestructureerd **reverse-engineering- en *vibe-coding*-traject** waarbij klassieke binair-analyse en moderne AI-agents samenkwamen.

### Fase 1: Decompilatie & Gedragsanalyse met Ghidra
Om te begrijpen *waarom* een laat-jaren-'90 image viewer zo direct en responsief aanvoelde, is een originele 32-bit Win32-executable uit die periode ontleed in **Ghidra**. In plaats van code klakkeloos over te nemen, lag de focus op het doorgronden van de onderliggende mechanica:
* **De drie-panelen Browser-architectuur:** Hoe de mappenboom, de directe *Quick Preview* en de bestandslijst zonder blokkerende I/O met elkaar synchroniseren.
* **De exacte keyboard- en muisflow:** Waarom toetsen zoals `Space`, `Backspace`, `Enter`, `Esc`, `+`, `-`, `*`, `/` en het muiswiel in de juiste volgorde aanvoelen als een verlengstuk van je hand.
* **De schalingslogica (*Fit to Window*):** Een cruciaal detail uit die tijd: grote foto's worden netjes teruggeschaald naar het scherm, maar kleine iconen of pixel-art worden **nooit** onscherp opgeblazen boven 100% ware grootte.

### Fase 2: GhidraMCP — De Brug tussen Disassembler en AI-Agent
De echte versnelling kwam door **Ghidra** via het **Model Context Protocol (MCP)** rechtstreeks te koppelen aan een AI-agent in Visual Studio Code (`ghidra_mcp`).
* De AI-agent kon zelfstandig functies, Win32-message loops, accelerator-tabellen en UI-command-ID's bevragen in de geopende Ghidra-sessie.
* Alle inzichten werden eerst vastgelegd in een heldere, platformonafhankelijke functiespecificatie (`SPEC.md`). Pas toen het complete gedrag op papier stond, begon de bouw van de nieuwe codebase.

### Fase 3: Extractie & Hertekening naar HiDPI-Vectoren
Oude 16x16 toolbar-bitmaps en iconen uit 1998 zien er op moderne 4K-monitoren met 150% of 200% Windows-schaling al snel korrelig uit.
* Met geautomatiseerde Python-scripts (`pefile` & `Pillow`) zijn de originele UI-iconen en toolbar-strips geanalyseerd om de visuele taal en kleurstelling nauwkeurig in kaart te brengen.
* Vervolgens zijn alle werkbalkknoppen hertekend als haarscherpe **XAML-vectoriconen** (`DrawingImage` en `GeometryDrawing` in `Resources/ToolbarIcons.xaml`) met pixel-alignment, zodat elk icoon op zowel 100% als 200% DPI vlijmscherp rendert.

### Fase 4: Moderne 64-bit .NET 10 WPF Engine
Onder de klassieke motorkap draait een volledig moderne **64-bit .NET 10 WPF-engine** zonder legacy-ballast:
* **Asynchrone WIC-decodering & Look-Ahead Cache:** Terwijl jij naar foto *N* kijkt, decodeert een thread-safe LRU-cache (`ImageCacheService`) op een achtergrond-thread alvast foto *N-1*, *N+1* en *N+2* met `BitmapCacheOption.OnLoad` en `.Freeze()`. Bladeren voelt daardoor instantaan.
* **EXIF-oriëntatie & DPI-normalisatie:** Portretfoto's worden automatisch op basis van EXIF-metadata rechtgezet en afwijkende DPI-headers (zoals 72 of 300 DPI) worden genormaliseerd naar 96 DPI zodat foto's nooit onbedoeld verschuiven of worden afgesneden.

---

## ✨ Belangrijkste Functies (v1.0.0)

* **Klassieke 3-Panelen Browser:** Mappenboom linksboven, directe *Quick Preview* linksonder en een razendsnelle bestandslijst / thumbnail-weergave rechts — zonder database of indexering.
* **Borderless Fullscreen Viewer:** Schakel naadloos tussen Browser, Viewer en een diepzwarte (`#000000`) Fullscreen-modus.
* **Zero-Latency Bladeren:** Razendsnel vooruit en achteruit dankzij multi-threaded look-ahead caching in RAM.
* **Slimme Zoom & Rotatie:** *Fit to Window* zonder upscaling van kleine afbeeldingen, 1:1 ware grootte, traploos in-/uitzoomen en 90° rotatie links/rechts.
* **Brede Formaatondersteuning:** Ondersteunt `.jpg`, `.jpeg`, `.png`, `.bmp`, `.gif`, `.tif`, `.tiff`, `.webp` en `.ico`.
* **Standalone & Lichtgewicht:** Draait als zelfstandige 64-bit Windows-executable zonder externe afhankelijkheden.

---

## ⌨️ Sneltoetsen & Bediening

| Toets / Muisactie | Actie |
| :--- | :--- |
| `Space` / `PageDown` / `Pijl rechts` / `Muiswiel omlaag` | Volgende afbeelding in de map |
| `Backspace` / `PageUp` / `Pijl links` / `Muiswiel omhoog` | Vorige afbeelding in de map |
| `Home` / `End` | Eerste / laatste afbeelding in de map |
| `Enter` / `Dubbelklik` (in Browser) | Open geselecteerde afbeelding in de Viewer |
| `Alt + Enter` / `Dubbelklik` (in Viewer) | Schakel tussen vensterweergave en borderless Fullscreen |
| `Esc` / `Middelste muisknop` | Terug naar de Browser (of sluit Fullscreen) |
| `+` / `-` / `Ctrl + Muiswiel` | In- en uitzoomen |
| `*` / `/` | Wissel tussen *Fit to Window* en *1:1 Ware grootte* |
| `F2` / `Delete` | Bestand hernoemen of verplaatsen naar de Prullenbak |

---

## 🚀 Installatie & Gebruik

Je hebt geen .NET-runtime of extra software nodig om VibeSee te draaien:

1. Ga naar de **[Releases](../../releases)** pagina van deze repository.
2. Download **`VibeSee-Setup-1.0.0.exe`** (voor een volledige Windows-installatie inclusief optionele bestandsassociaties) of **`VibeSee-1.0.0-win-x64-portable.exe`** (direct starten zonder installatie).
3. *(Opmerking bij eerste start: omdat de binaries met een zelf-ondertekend ontwikkelcertificaat zijn gesigneerd, kan Windows SmartScreen eenmalig om bevestiging vragen via **Meer informatie → Toch uitvoeren**.)*

---

## 🛠️ Zelf Bouwen & Release Pijplijn

Wil je zelf verder sleutelen aan VibeSee?

### Vereisten
* Windows 11 (`x64`)
* [.NET 10 SDK](https://dotnet.microsoft.com/)
* [Inno Setup 6](https://jrsoftware.org/isinfo.php) *(alleen voor het genereren van de Windows-installer)*

### Ontwikkelen & Runnen
```powershell
git clone [https://github.com/marcelxl/VibeSee.git](https://github.com/marcelxl/VibeSee.git)
cd VibeSee
dotnet run