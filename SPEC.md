# VibeSee — functioneel en technisch ontwerp

## 1. Doel en uitgangspunten

VibeSee is een 64-bit Windows-app voor het bladeren door afbeeldingsmappen, het bekijken van afbeeldingen en het tonen van een borderless fullscreen-viewer. De applicatie gebruikt het bestandssysteem als bron van waarheid: er is geen database nodig.

Dit ontwerp is opgesteld op basis van statische analyse in Ghidra van `ACDSee32.exe` (PE, x86 32-bit). Het onderscheidt:

- **Waargenomen:** gedrag, resource-teksten, Win32-aanroepen en accelerator-resourcegegevens die in de binary zijn aangetroffen.
- **Ontwerpbesluit:** voorgestelde implementatie voor VibeSee; dit is niet noodzakelijk identiek aan de interne implementatie van ACDSee.

De binary bevat veel codec-diagnostiek en optionele/menu-afhankelijke functies. De foutmeldingen hieronder zijn de herkenbare applicatie- en decodeercategorieën, niet een letterlijke dump van alle codec-strings.

## 2. Waargenomen legacy-functionaliteit

### 2.1 Opstarten en vensters

- Entry point `004d0f5a` initialiseert de runtime en start `FUN_00402140`, dat de applicatieobjecten maakt en de Win32-berichtenlus uitvoert.
- De hoofdvensters zijn geregistreerd als `ACDBrowser` en `ACDViewer`.
- `ACDBrowser` gebruikt onder andere een `SysTreeView32`-folder tree en `SysListView32`-bestandslijst. De resources tonen ook Favorites, previewposities, toolbar- en statusbarinstellingen.
- De Browser-preview kan links van, onder of rechts van de bestandslijst worden geplaatst. De rechterpositie staat onder de Favorites-lijst.
- `ACDViewer` maakt een apart venster met menu, toolbar en `msctls_statusbar32`. De afbeeldingsweergave is een child-window van klasse `ImageViewWndClass`.
- De command line bevat de optie `/fullscreen`; resources bevatten ook een opdracht om fullscreen te toggelen.
- Browser- en Viewer-status, menu's, accelerator-tabellen, vensterposities en weergavevoorkeuren zijn configureerbaar. De binary gebruikt onder meer registry-instellingen; VibeSee slaat voorkeuren lokaal op in settings, maar niet in een beeldindexdatabase.

### 2.2 Menu's en veelvoorkomende opdrachten

Resource-teksten en menu-items bevestigen de menuhoofden **File**, **Edit**, **View**, **Tools**, **Options** en **About**. De menu's zijn context- en configuratieafhankelijk; de binary verwijdert bij opstarten soms menu-items.

Waargenomen opdrachten omvatten:

- **File:** Open, Preview, Save as, Save sequence as, Close, Close all, Print, Print all, Browse, Exit.
- **Edit:** Copy, Copy image, Paste, Delete, Select All Files, Copy to, Move to, Rename, Describe.
- **View:** Previous/Next Image, pagina's doorlopen, First/Last, Preview, Toolbar, Status Bar, Zoom, Full-screen mode.
- **Tools/Options:** slideshow, thumbnail/background processing, beeldrotatie, Favorites, preview- en bestandsweergave-instellingen.

Menu-resourcevoorbeelden bevestigen onder andere `Open` (Enter), `Preview` (Ctrl+Shift+V), `Save as` (Ctrl+S), `Save sequence as` (Ctrl+Shift+S), `Close` (Ctrl+Q), `Close all` (Ctrl+Shift+Q), `Print` (Ctrl+P), `Print all` (Ctrl+Shift+P), `Rename` (F2), `Delete` (Del), `Toolbar` (Ctrl+Shift+T), `Status Bar` (Ctrl+Shift+B), `Reload` (F5) en `Full-screen` (Ctrl+F).

### 2.3 Sneltoetsen en invoer

De accelerator-tabellen zijn echte PE-resources. Browser-constructie laadt resources `0xCB`, `0xD1`, `0xD4`, `0xCA` en `0xD5`; Viewer laadt `0xD3`. De berichtlus routeert accelerators afhankelijk van de focus naar de Browser, de lijst/tree-controls of de Viewer. De waargenomen route gebruikt `TranslateAcceleratorA`; gewone invoer loopt via `TranslateMessage`/`DispatchMessageA`. Daarom is er niet één globale keymap: dezelfde toets kan per focus/context een andere opdracht activeren.

De belangrijkste expliciet uit resources/menu's afleesbare combinaties:

| Context | Toets | Opdracht / resource-ID |
|---|---|---|
| Browser-bestandslijst | Enter | Open geselecteerd bestand (`0x4EB0`) |
| Browser-bestandslijst | Shift+Enter | Alternatieve open/preview-opdracht (`0x4EBE`) |
| Browser-bestandslijst | Backspace | Up One Level (`0x4E95`) |
| Browser-bestandslijst | Esc | `0x4EBD` |
| Browser-bestandslijst | Ctrl+A, Ctrl+C, Ctrl+V, Ctrl+X | Select All (`0x4EC0`), Copy (`0x4E87`), Paste (`0x4F3E`), Cut (`0x4F3F`) |
| Browser-bestandslijst | F2, Del | Rename (`0x4E88`), Delete (`0x4E89`) |
| Browser-bestandslijst | Num+, Num-, Num* | `0x4EA1`, `0x4EA2`, `0x4EC8` |
| Viewer | `+`, `=`, Num+ | Zoom More (`0x4EB8`) |
| Viewer | `-`, Num- | Zoom Less (`0x4EB9`) |
| Viewer | `*`, Num* | Best Fit (`0x4F09`) |
| Viewer | `/`, Num/, `\` | Actual size (`0x4F0A`) |
| Viewer | Space | Next Image (`0x4F2E`) |
| Viewer | Backspace | Previous Image (`0x4F31`) |
| Viewer | Enter, Esc | `0x4EBA`, `0x4EB2` |
| Viewer | PageUp, PageDown | Previous/Next page (`0x4EB3`, `0x4EB4`) |
| Viewer | F5, Ctrl+F, Alt+X | Reload (`0x4EB7`), Full-screen (`0x4EB5`), Exit (`0x4E93`) |

De Viewer-menuresource bevestigt daarnaast `Numpad +`/`Numpad -` voor More/Less, `Numpad *` voor Best Fit en de opdracht Actual. Er zijn extra accelerator-items voor functietoetsen, navigatietoetsen, numerieke toetsen en modifiercombinaties. Een deel daarvan is alleen als command-ID in de tabellen herkenbaar en heeft geen eenduidig menu-opschrift; behandel die IDs niet als een betrouwbaar productlabel zonder aanvullende functionele verificatie. De implementatie hoort de hierboven genoemde zichtbare menu-shortcuts en toetsvoorbeelden als de compatibiliteitsbaseline te gebruiken.

### 2.4 Bestandsformaten, dialoogvensters en fouten

De Open-dialogresource bevat een afbeeldingsfilter met de volgende extensies:

`.BMP`, `.DCX`, `.DIB`, `.EMF`, `.GIF`, `.IFF`, `.JPG`, `.JPEG`, `.JPE`, `.JIF`, `.JFIF`, `.KDC`, `.PCD`, `.PCX`, `.PIC`, `.PIX`, `.PNG`, `.PSD`, `.SGI`, `.RGB`, `.RGBA`, `.BW`, `.TGA`, `.TIF`, `.TIFF`, `.WMF`.

Ook `.AIS` (image sequence) en `All Files (*.*)` zijn aanwezig. `*.ZZZZZZZ` komt voor in de filterdata; de betekenis ervan is niet vastgesteld en VibeSee mag het niet als ondersteund formaat aannemen. Codec-symbolen en foutstrings bevestigen JPEG, TIFF, PNG en zlib-gerelateerde decodeerpaden; de filter/resources tonen daarnaast BMP-, PCX-, TGA-, GIF-, PCD-, PSD-, SGI- en metafile-extensies. De filterlijst is bewijs van geaccepteerde formaten, geen garantie dat elk bestand van ieder type succesvol decodeert.

Dialog- en foutgevallen die in resources/strings voorkomen:

- Browser/Viewer-venster kon niet worden gemaakt; geen afbeelding geselecteerd voor slideshow; bestandslijst kon niet worden geopend.
- Bestand ontbreekt, is ontoegankelijk, heeft een ongeldig pad, is read-only of kan niet worden geopend.
- Ongeldige/onherkenbare afbeeldingsheader, corrupte of afgekorte JPEG/PNG/TIFF-data, geen afbeeldingsdata.
- Cachebestand kan niet worden geopend, aangemaakt, verwijderd of hernoemd; cache-output kan niet worden geschreven.
- JPEG-rotatie is alleen beschikbaar voor JPEG; printen kan mislukken als printer/driver bitmaps niet ondersteunt.
- Algemene Windows-runtime- en codecdiagnostiek wordt afzonderlijk gelogd/getoond; codecmeldingen mogen niet als gebruikersvriendelijke status worden gepresenteerd zonder vertaling.

### 2.5 Status en afbeeldingsweergave

- De Browser-statusbar gebruikt teksten als `Total %d files (%s)`, `Selected %d files (%s)` en `%s free, %s total`.
- De Viewer-statusbar wordt in meerdere segmenten gevuld. De code toont een volgpositie (huidig item/totaal), bestandsnaam of pad, afbeeldingsafmetingen/-metadata en laadtijd. Voorbeelden uit de resources zijn `Loaded in %d.%01d s`; voor animaties/meerdelige afbeeldingen worden ook frames of pagina's getoond.
- Rendering is opgebouwd rond een eigen afbeeldingsvenster en GDI-paden, met onder meer `CreateDIBSection`, `SetDIBitsToDevice`, `StretchDIBits`/`StretchBlt`, compatible DC's, palettes en image lists. Dit wijst op decoded pixelbuffers die naar een window/DC worden getekend; het is geen bewijs voor een specifieke interne pixelbuffer- of cacheklasse.
- De binary bevat thread-, event- en filesystem-change-notification-API's en thumbnail/cache-gerelateerde voorkeuren en meldingen. Dit ondersteunt achtergrondverwerking en een thumbnailcache. De statische analyse bewijst niet dat de Viewer vorige en volgende volledige afbeeldingen vooraf in RAM decodeert.

## 3. VibeSee-architectuur (C# / .NET WPF x64)

### 3.1 Componenten en verantwoordelijkheden

- **`MainWindow` / `ShellViewModel`:** schakelt tussen Browser en Viewer, bezit de globale command routing en bewaart de huidige selectie.
- **`BrowserView` / `BrowserViewModel`:** folder tree, bestandsthumbnails/lijst en preview in een resizable 3-panelenlayout. Favorites zijn optioneel en mogen geen paneelindeling afdwingen.
- **`ViewerWindow` / `ViewerViewModel`:** aparte WPF-window voor Viewer; fullscreen is borderless, schermvullend en verbergt chrome/toolbars/statusbar volgens de gekozen voorkeur.
- **`FileSystemImageSource`:** enumerateert mappen direct met `System.IO`; geen database of verplichte index. Scheidt directories, bekende afbeeldingsbestanden en niet-afbeeldingsbestanden; ondersteunt annulering, fouten en gewijzigde/verwijderde bestanden.
- **`ImageDecodeService`:** decodeert en leest afmetingen/metadata asynchroon. Gebruik WPF `BitmapImage` met `BitmapCacheOption.OnLoad`, sluit de file stream na decode en `Freeze()` de `BitmapSource` voordat deze naar de UI-thread gaat.
- **`LookAheadImageCache`:** begrensde in-memory LRU-cache met prioriteit voor huidige afbeelding en de directe vorige/volgende afbeeldingen.
- **`StatusViewModel`:** Browser-totalen/selectie en Viewer-bestandsnaam, positie, dimensies, zoom en laadstatus.
- **`SettingsService`:** lokale gebruikersinstellingen (JSON/roaming settings); geen database. Bewaart venstergrootte, zichtbare panelen, thumbnailgrootte, sortering en laatst gebruikte map.

### 3.2 Browser-gedrag

1. Bij openen van een map wordt de folder tree geselecteerd en de mapinhoud vanaf het bestandssysteem geladen.
2. Toon thumbnails/lijstitems met naam, type, grootte, wijzigingsdatum en waar beschikbaar afbeeldingsafmetingen. Laat sorteren en selecteren zonder eerst een globale catalogus te bouwen.
3. Selectie laadt een preview; open/dubbelklik start Viewer met een stabiele lijst van ondersteunde afbeeldingen uit de huidige browsescope.
4. Gebruik `Grid` met `GridSplitter`s voor de klassieke drie gebieden: folder tree, bestandsoverzicht en preview. Ondersteun preview links/onder/naast de lijst als instelbare layout.
5. Gebruik `FileSystemWatcher` alleen als updatehint; debounce events en herlees de actuele mapinhoud om dubbele/verouderde meldingen te vermijden.
6. Bij navigatie naar een andere map of selectie wordt oud achtergrondwerk geannuleerd of genegeerd op basis van een generatie-ID. Toon expliciete foutstatus bij ontoegankelijke mappen.

### 3.3 Viewer-navigatie en look-ahead

- De viewer krijgt een immutable geordende `IReadOnlyList<ImageEntry>` voor de huidige sessie; Previous/Next loopt daarin en verandert niet onverwacht door asynchrone directory-updates.
- Decodeer current met hoge prioriteit. Decodeer daarna `index - 1` en `index + 1` op de achtergrond; geef bij richtingwijziging prioriteit aan het eerstvolgende item.
- Maximaal twee look-ahead-decodes tegelijk (configureerbare interne limiet) en een harde RAM-budgetgrens. Evict minst recent gebruikte entries, maar pin current en directe buren zolang de sessie actief is.
- Cache-key: canonical full path plus file length en last-write timestamp. Bij een gewijzigd bestand invalidatie en opnieuw decoderen; bij verwijdering een expliciete fout/placeholder en navigatie blijft bruikbaar.
- Gebruik `CancellationToken` plus een generation/request-id. Een voltooid decode-resultaat mag alleen worden gepubliceerd als het nog bij de actuele selectie hoort.
- Decodeer thumbnails en Viewer-resolutie waar mogelijk met decoder-subsampling (`DecodePixelWidth/Height`); houd full-resolution decode uit de UI-thread.

## 4. Invoer- en zoomregels voor VibeSee

### 4.1 Sneltoetsen

Implementeer expliciete WPF `InputBinding`s/commands; voorkom dat één keypress zowel een tekstveld als de Viewer-command afhandelt. TextBox- en folder-path-invoer behoudt voorrang waar passend.

Compatibiliteitsbaseline:

| Context | Toets | VibeSee-actie |
|---|---|---|
| Browser | Enter | Open geselecteerde afbeelding/map |
| Browser | F2 | Hernoem selectie |
| Browser | Delete | Verwijderen met bevestiging |
| Browser | Ctrl+A / Ctrl+C / Ctrl+V / Ctrl+X | Selecteer alles / kopieer / plak / knip |
| Browser | Ctrl+Shift+V | Preview geselecteerde afbeelding |
| Viewer | Left / PageUp | Vorige afbeelding |
| Viewer | Right / PageDown | Volgende afbeelding |
| Viewer | Esc | Sluit fullscreen of keer terug naar Browser; sluit de app niet onverwacht |
| Viewer | Space | Volgende afbeelding |
| Viewer | `+` / `=` / Num+ | Zoom in |
| Viewer | `-` / Num- | Zoom uit |
| Viewer | `*` / Num* | Fit to Window |
| Viewer | `/` / Num/ | Actual Size (100%) |
| Viewer | Ctrl+F | Toggle fullscreen |
| Viewer | F5 | Herlaad huidige afbeelding |
| Viewer | Alt+X | Sluit Viewer/keer terug naar Browser |

De accelerator-resourceanalyse koppelt de oorspronkelijke Browser- en Viewer-toetsen aan command-ID's; waar de menu-resource het label geeft, zijn die hierboven vertaald. De Viewer-menuresource bevestigt Space als Next Image, Backspace als Previous Image, en Browser-Backspace als Up One Level. Onbekende command-ID's worden niet stilzwijgend aan nieuwe acties gekoppeld. Als volledige legacy-pariteit met alle zelden gebruikte accelerators vereist wordt, moeten die IDs eerst tegen hun menu-/command-handler worden gemapt en als aanvullende bindings getest.

### 4.2 Zoom en fit

- **Actual Size:** schaalfactor `1.0` (één image pixel per WPF device-independent pixel, rekening houdend met DPI-schaal).
- **Fit to Window:** `scale = min(1.0, viewportWidth / imageWidth, viewportHeight / imageHeight)`. De `1.0`-bovengrens is verplicht: kleine afbeeldingen worden nooit vergroot in Fit-modus.
- Centreer de afbeelding in de viewport; behoud aspect ratio. Bij resize wordt alleen Fit opnieuw berekend.
- Handmatige zoom behoudt het punt onder de cursor als anker; bij keyboard-zoom anker rond het viewportcentrum.
- Clamp handmatige zoom tot een veilige range (initieel 10%–1600%); dit is een VibeSee-beleidskeuze, geen vastgesteld legacy-getal.
- Pan alleen wanneer de gerenderde afbeelding groter is dan de viewport. Bij Fit is panning uitgeschakeld.

## 5. Niet-functionele eisen en foutafhandeling

- Alle bestandstoegang en decode gebeurt buiten de UI-thread; WPF-controls en viewmodels worden alleen vanaf de Dispatcher bijgewerkt.
- Toon voortgang/loading state; behandel decodefouten expliciet met bestandsnaam en bruikbare melding. Geen lege/success-shaped fallback.
- Bestands-I/O errors zijn per item/map zichtbaar en blokkeren niet automatisch het browsen van andere items.
- Houd RAM-gebruik begrensd; cache nooit alle full-resolution afbeeldingen van een map.
- Gebruik x64 build en vermijd Win32-handle/GDI-lifecycleproblemen door WPF `BitmapSource`/`ImageSource` te gebruiken in de app-laag.
- Test minimaal: lege map, ontoegankelijke map, verwijderd bestand tijdens decode, beschadigde afbeelding, snelle Previous/Next tijdens decode, grote afbeelding, Fit op kleine afbeelding, DPI/resize en annuleren van folderenumeratie.

## 6. Open verificatiepunten

1. De originele acceleratorresources bevatten meer contextgebonden combinaties dan de menu-shortcuts in dit ontwerp. Alleen de benoemde bindings en de genoemde command-ID's zijn als functionele compatibiliteitsbaseline vastgesteld; onbekende accelerator-ID's vereisen handlercorrelatie.
2. De aangetroffen image filters bewijzen dat extensies in de UI worden aangeboden, maar niet dat ieder subtype, kleurprofiel of compressievariant volledig wordt ondersteund.
3. De statische analyse toont GDI-rendering en achtergrond-/cache-API's, maar stelt niet exact vast hoe de legacy-thumbnailcache is geserialiseerd of hoe prioritering van eventuele prefetch plaatsvindt. VibeSee gebruikt daarom een expliciet begrensde RAM-look-ahead-cache zoals hierboven beschreven.

## 7. Eerste uitvoerbare WPF-versie

De huidige projectscaffold richt zich op `net10.0-windows` en x64. `MainWindow` biedt de drie Browser-panelen, directe filesystem-navigatie, details- en thumbnailweergave en een quick preview. De lijst toont `.jpg`, `.jpeg`, `.png`, `.bmp`, `.gif`, `.tif`, `.tiff`, `.webp` en `.ico`; decodeerfouten blijven zichtbaar per geselecteerd bestand of thumbnail.

`ImageDecodeService` gebruikt WPF/WIC-decodering met `BitmapCacheOption.OnLoad`, gesloten streams en gefrozen bitmaps. `ImageCacheService` is een thread-safe LRU met maximaal vijf afbeeldingen en een geheugenlimiet van 512 MiB; de Viewer vraagt het huidige beeld en tot twee buren aan weerszijden asynchroon op. Fit begrenst de schaal op 100%, ook voor kleine afbeeldingen. Viewrotatie verandert het bronbestand niet.

De Viewer ondersteunt Space/Right/PageDown/muiswiel omlaag voor volgende, Backspace/Left/PageUp/muiswiel omhoog voor vorige, Home/End voor eerste/laatste, `+`/`=`/Num+ en `-`/Num- voor zoomen, `*` voor Fit, `/`/Num/ voor 1:1, Ctrl+F voor fullscreen, F5 voor herladen en Esc of middelklik om terug te keren naar Browser. Browser ondersteunt Enter, Backspace, F2, Delete en Ctrl+A/C/X/V; Delete verplaatst bestanden naar de Prullenbak.

Een bestandspad als command-line argument opent de betreffende afbeelding; `/fullscreen` start de Viewer schermvullend. Dit biedt de invoer die een Windows-bestandsassociatie nodig heeft, maar de app registreert zelf geen extensies en overschrijft geen bestaande standaard-apps.
