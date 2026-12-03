---
name: win32-resource-extract
description: Extract grouped icons and bitmap resources from a 32-bit Windows PE file into Assets/OriginalResources using Python 3.14, pefile, and Pillow.
---

# Extract Win32 icons and bitmaps

Use this workflow when the user asks to recover original UI icons or toolbar bitmaps from a 32-bit Windows executable. Parse the PE as data; do not execute the binary. Preserve extracted originals in `Assets/OriginalResources` and report each resource that could not be decoded.

## Requirements

- Run Python with `C:\Python314\python.exe`.
- The interpreter must have `pefile` and `Pillow` installed. Check with:

  ```powershell
  & 'C:\Python314\python.exe' -m pip show pefile Pillow
  ```

- Work from the repository root. Create `Assets\OriginalResources` if needed.
- Confirm the input is a PE32/I386 binary before extracting:
  - `FILE_HEADER.Machine` must be `0x14c`.
  - `OPTIONAL_HEADER.Magic` must be `0x10b`.

## Resource layout

- `RT_GROUP_ICON` is resource type **14**. Each group contains an icon directory and references one or more `RT_ICON` resources by numeric ID.
- `RT_ICON` is resource type **3**. Copy its referenced image bytes into a reconstructed `.ico` file; an icon group is not itself a complete `.ico`.
- `RT_BITMAP` is resource type **2**. Its bytes are normally a packed DIB, without the 14-byte `BITMAPFILEHEADER` that a `.bmp` file needs. Add that header when writing a BMP.
- PE resources can have multiple names and languages. Iterate every language entry instead of assuming one neutral-language resource.

## Extraction procedure

1. Parse the binary with `pefile.PE(path, fast_load=False)` and validate the PE32/I386 fields above.
2. Walk `DIRECTORY_ENTRY_RESOURCE` for types 14, 3, and 2. Read payloads with `pe.get_data(OffsetToData, Size)`.
3. Index `RT_ICON` payloads by `(resource ID, language ID)`. For each `RT_GROUP_ICON`, parse its `GRPICONDIR` header (`<HHH`) followed by `count` entries of 14 bytes (`<BBBBHHIH`). Resolve each entry's `nID` to an `RT_ICON` payload, preferring the same language and otherwise using an available language.
4. Rebuild each icon as a standard ICO: write the six-byte ICO header, then 16-byte ICO directory entries with correct image offsets and lengths, then append each referenced image payload. Preserve PNG-backed icon payloads unchanged.
5. For each `RT_BITMAP`, inspect the DIB header to determine its header size, bit depth, compression, external bit masks, and palette length. Compute `bfOffBits` from those fields; prepend a `BITMAPFILEHEADER` (`BM`, total file size, reserved fields, pixel offset) and write a `.bmp`.
6. Open each reconstructed `.ico` and `.bmp` with Pillow and call `load()` to validate that Pillow can decode it. Keep the extracted ICO/BMP even when Pillow cannot decode a legacy variant; report the validation error rather than silently dropping the resource.
7. Name files deterministically, for example `group_icon_0042_lang_0409.ico` and `bitmap_0017_lang_0409.bmp`. Sanitize named resources before using them in filenames. Do not overwrite an existing output without first checking whether it came from the current extraction.
8. Summarize the input binary, resource IDs/languages written, Pillow validation results, and any missing icon references or unsupported DIB layouts.

## Implementation notes

- A useful resource traversal shape with `pefile` is:

  ```python
  for type_entry in pe.DIRECTORY_ENTRY_RESOURCE.entries:
      if type_entry.id != wanted_type:
          continue
      for name_entry in type_entry.directory.entries:
          for language_entry in name_entry.directory.entries:
              data_entry = language_entry.data
              payload = pe.get_data(
                  data_entry.struct.OffsetToData,
                  data_entry.struct.Size,
              )
  ```

- `GRPICONDIRENTRY` stores a 16-bit resource ID (`nID`) rather than the icon bytes. A missing `RT_ICON` ID is an extraction error; do not create an ICO entry with empty data.
- For a common 40-byte `BITMAPINFOHEADER`, `bfOffBits` is 14 + header size + any external channel masks + the color table. For indexed images, the color table normally has `biClrUsed` entries, or `2 ** biBitCount` entries when `biClrUsed` is zero. Account for 3-byte palette entries in a 12-byte `BITMAPCOREHEADER`. If the DIB uses an unfamiliar header/compression layout, preserve its raw payload as `.dib` and report that it needs a dedicated converter instead of guessing its pixel offset.
- Use Pillow for decode validation, not as a reason to rewrite or discard the original extracted payload.
