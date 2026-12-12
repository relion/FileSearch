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
- Text search detects the encoding: BOM / UTF-8 / Windows-1255 (Hebrew). Binary files (zip, docx, pdf) are skipped.
- "Case sensitive" applies to the contained text; file name matching is always case-insensitive.
- Settings and history are saved in `%APPDATA%\FileSearch\settings.json`.
