# FileSearch

A file search tool in the style of FileSearchEX / the classic Windows XP search window, with **folder exclusion rules**.

## Build and run

```
dotnet build -c Release
bin\Release\net5.0-windows\FileSearch.exe [start folder]
```

## Exclude folders

One rule per line (or several separated by `;`):

| Rule | What it excludes |
|---|---|
| `node_modules` | Every folder with that name, anywhere |
| `bak*`, `*_old` | Wildcard on the folder name (`*` and `?` do not cross `\`) |
| `src\bin` | Every folder whose path ends with `src\bin` |
| `C:\Windows` | That exact folder |
| `D:\**\cache` | `**` crosses several folder levels |
| `re:\\\.git$` | A regular expression on the full folder path |
| `# text` | A comment |

Excluded folders are not entered at all, so the search is faster too.
In the results list, right-click → **Exclude This Folder From Search** adds a folder to the list.

## Explorer right-click menu

Tools → Settings… → "Show "Search via FileSearch" in the right-click menu".
When it is on, the item appears on a folder, on a drive, and in the empty area inside a folder, and opens FileSearch with "Look in" already filled in.
It is written under `HKCU\Software\Classes` (current user only, no administrator rights needed). Turning it off removes it.
If the exe is moved, the path is updated the next time the program starts.

## Notes
- Text search detects the encoding: BOM / UTF-8 / Windows-1255 (Hebrew). Other binary files (zip, pdf, …) are skipped.
- **Documents**: "Containing text" also searches inside:
  - `.docx` (and `.docm`, `.dotx`) and `.doc` (Word 97-2003), including headers, footers and footnotes. No Word or library needed (`DocumentText.cs`, `WordBinary.cs`). Word 6/95 and password-protected files are skipped.
  - `.pdf`, using [PdfPig](https://github.com/UglyToad/PdfPig) (Apache-2.0). Hebrew that a PDF stores in visual (reversed) order is still found, and so is text in fonts that map a letter to a private-use character (common with the David font, where נ is lost). Scanned PDFs (images only) have no text to search.
  - When the search text has no niqqud, niqqud in the document is ignored ("הרחק" finds "הַרְחֵק").
  - Can be turned off in Advanced Options → "Search inside doc, docx and pdf files".
- "Case sensitive" applies to the contained text; file name matching is always case-insensitive.
- Settings and history are saved in `%APPDATA%\FileSearch\settings.json`.
