# Playnite Toolkit (C#) by Kryzalin

This replaces the PowerShell Playnite Toolkit (formerly Playnite Transfer + Window Identity). It keeps the same add-on Id, so it installs over it as an update.

## Build
Double-click `build.bat`. It uses the C# compiler that comes with Windows and looks for Playnite in `C:\Portable Files\Playnite`. Drag the resulting `PlayniteToolkit_<version>.pext` onto Playnite and restart it.

## What it does
- **Export games:** right-click game(s) → Playnite Toolkit → *Export for another Playnite…* Personal data (playtime, completion, favorite/hidden, score, notes, categories) starts unchecked; *Select all* / *Deselect all* tick or clear all six.
- **Import games:** Extensions → Playnite Toolkit → *Import game(s)…*
- **Pack / Unpack theme & settings:** Extensions → Playnite Toolkit.
  - Extension data items shown in orange hold sign-ins or API keys (store libraries, Screenshot Gallery). They start unchecked.
  - Items marked **[tracks specific games]** (Listicles, Play Notes, or any add-on whose data mentions games in this library) get a warning when packing: the other Playnite may not have those games and can show "Game not found" messages. You can include them, leave them out, or cancel.
- **Clean up leftover extension data:** Extensions → Playnite Toolkit. It lists `ExtensionsData` folders that no installed add-on uses (enabled, disabled or built-in) and moves the ones you tick to the Recycle Bin. By default it first saves a zip backup in `ToolkitBackups` (in the Playnite folder). *Restore extension data from a backup…* puts chosen folders back.
- **Window icon & name:** Extensions → Playnite Toolkit. Your earlier icon and name are carried over automatically.
- **Link helpers for themes:**
  - `{PluginConverter Plugin=PlayniteToolkit, Converter=LinkRowConverter}`: a link's Url → `Files` if it points to a local file or folder, otherwise nothing.
  - `Converter=LinkKindConverter`: Url → one of Folder, Pdf, Image, Video, Audio, Archive, Disc, Document, Spreadsheet, Text, Web page, Program, Ebook, File or Web.
  - `Converter=LinkGlyphConverter`: Url → an IcoFont character for that kind (use it with `FontFamily="{DynamicResource FontIcoFont}"`).
  - Local means the address starts with `{InstallDir}` (or another `{variable}`), a drive letter, `\\server`, `%VAR%` or `file:`.

`.pnexport` and `.pnpack` files from Playnite Transfer and the PowerShell Toolkit still import.

Data folder: `ExtensionsData\d3b6f1a2-6c1e-4f0b-9a57-3e2c8b7d4f10\` (the window icon and name are in `window-identity\`).
