# Playnite Toolkit (C#) by Kryzalin

This replaces the PowerShell Playnite Toolkit (formerly Playnite Transfer + Window Identity). It keeps the same add-on Id, so it installs over it as an update.

## Build
Double-click `build.bat`. It uses the C# compiler that comes with Windows and looks for Playnite in `C:\Portable Files\Playnite`. Drag the resulting `PlayniteToolkit_<version>.pext` onto Playnite and restart it.

## What it does
The library-wide tools are in one window: Extensions → Playnite Toolkit → *Open Toolkit…*, or the toolbox button in the top bar. Tools for particular games are in the right-click menu under Playnite Toolkit, with the image tools under *Images*.

- **Export games:** right-click game(s) → Playnite Toolkit → *Export* → *Export for another Playnite…* Personal data (playtime, completion, favorite/hidden, score, notes, categories) starts unchecked; *Select all* / *Deselect all* tick or clear all six.
- **Import games:** Open Toolkit → *Import game(s)…*
- **Pack / Unpack theme & settings:** Open Toolkit.
  - Extension data items shown in orange hold sign-ins or API keys (store libraries, Screenshot Gallery). They start unchecked.
  - Items marked **[tracks specific games]** (Listicles, Play Notes, or any add-on whose data mentions games in this library) get a warning when packing: the other Playnite may not have those games and can show "Game not found" messages. You can include them, leave them out, or cancel.
- **Clean up leftover extension data:** Open Toolkit. It lists `ExtensionsData` folders that no installed add-on uses (enabled, disabled or built-in) and moves the ones you tick to the Recycle Bin. By default it first saves a zip backup in `ToolkitBackups` (in the Playnite folder). *Restore extension data from a backup…* puts chosen folders back.
- **Bulk metadata edits with Claude:**
  - *Export for Claude…* (right-click game(s) → *Export*) or Open Toolkit → *Export unfinished games…* saves a JSON file with each game's current values (other store copies of the same game are added automatically and listed under `OtherCopies`), your library's genre/feature/series/tag/company names. The first time, it asks for an exchange folder (pick one Claude can reach, not inside a public repo; change it with *Change export folder for Claude…*).
  - Claude writes an edits file (`"Format": "PlayniteToolkitClaudeEdits"`). Each game lists only the fields to set; each field is replaced as a whole. Fields: Name, SortingName, Genres, Developers, Publishers, Features, Tags, ReleaseDate (`2013`, `2013-11` or `2013-11-08`), Series, CompletionStatus (an existing status name, e.g. Duplicate), CriticScore, CommunityScore (0–100), Version, Description, Links (`[{"Name","Url"}]`, blank name + url = separator). An optional `Note` shows in the preview only.
  - *Apply edits from Claude…* shows old → new for every game and field with checkboxes, warns about names not in your library yet, and never drops a game's local file links. It saves a backup of the old values, applies the changes, and adds the **🔎 Claude - Review** category (optional).
  - *Undo last Claude edits* puts the backed-up values (and categories) back. Backups are in the data folder's `claude-edits\Backups\`.
- **Steam Guides links:** for links whose address is `https://steamcommunity.com/app/<id>/guides` and whose name is one of the three below. A link you name anything else is left alone (use `Steam Guides (Dual Language)` for a guide in English that Steam only tags as another language).
  - `Steam Guides`: at least one guide tagged English.
  - `Steam Guides (No English)`: guides, but none tagged English.
  - `Steam Guides (None)`: no guides.
  - Open Toolkit → *Steam Guides*: *Recheck missing guides*, *Check all guide links*, *Show last report*. Right-click game(s) → *Check Links* → *Check Steam Guides links*.
  - *Add missing guide links…* (Open Toolkit, or right-click game(s) → *Check Links*): for games with no guides link. The Steam app number comes from the Steam library or a Steam/SteamDB link, otherwise from the title (PC games only). The same title apart from punctuation, "the" or an edition name is ticked; a close one (extra words, small spelling difference) shows Steam's title and starts unticked. You review up to 100 at a time. The link goes in the wiki group, and no other link is moved. Unticked games are offered again next time. *Not this game* remembers that a Steam title is wrong for that game name (every copy, right-click included); *Turned-down matches…* in the Toolkit window takes it back.
  - Some adult games' Steam pages are only shown to signed-in accounts, and the Toolkit doesn't sign in. These are listed as not checked and existing links are left as they are. When adding, they start unticked and get a plain `Steam Guides` link.
  - Once a quarter (from Jan 1, Apr 1, Jul 1, Oct 1), the first time Playnite is open, links marked missing are rechecked in the background and a notification says what changed.
  - The Helium Tweaked themes 1.71.5.31 keep all three names, and `Steam Guides (Dual Language)`, in the Community row.
- **Release date and series check:** Open Toolkit → *Check release dates and series…* lists copies of a game whose dates or series disagree, games that look like they belong to a series but have none, and games with no release date. It changes nothing; tick entries to export them for Claude.
- **App updates:** Open Toolkit → *Apps*. Entries are games in a category containing `Apps (`.
  - *App update sources…*: set each app to `winget:Publisher.Name` (several: `winget:Id; Id2`), `github:owner/repo` or `manual`. *Fill in blanks* suggests them; check them before saving.
  - Sources can also be `steam:appid` (the number in the store link): the version comes from Steam's announcements, or the build number and date (via api.steamcmd.net).
  - *Download installers…* (opens after you apply Winget updates; also right-click game(s) → Playnite Toolkit → *Apps* → *Download installer…*): for Winget apps, downloads into the entry's `Directory` link folder. It replaces `Data\Setup.*` if there is one (leaving a wrapper `Setup.exe` alone), otherwise `Setup.*`. The replaced file moves to `Extras\Old Version`. An entry with several packages names each file: `winget:Id>File.exe; Id2>File2.exe`. With nothing queued, it lists apps whose saved installer is older than the listed release date.
  - *Create app artwork…* (also right-click → Playnite Toolkit → *Apps* → *Create artwork…*): draws a header (the entry's icon) for each age status, a cover and a background from the app's logo and a grey circuit picture, tinted in the logo's color. You preview before applying, and can set each app's color and logo style (Shadow by default, Outline, White edge, Auto, None). Sliders set how big the logo is on the header and on the cover. Click a preview picture to enlarge it. The header changes by itself when the status changes. *Restore previous artwork* puts your earlier images back.
    - Logo: a picture named after the app in *Open logos folder*, otherwise the entry's square icon. 256 px or larger is best.
    - The circuit picture is asked for once. An optional `font.ttf` in the `AppArt` data folder sets the lettering.
    - Don't run *Add or fix image borders* on these: it would cover the status-colored border.
  - *Manual checks due…*: apps set to `manual` (or with no source) that are due: monthly, or once a year after two years without a release. Open the page, type a new version and date or just tick the box, and save. A reminder appears once a month.
  - *Check for app updates*: you tick which new versions to write (Version and Release Date). It also runs on the first start in a new calendar month and notifies you. Winget must be installed and in English. GitHub allows about 60 checks an hour.
- **App ages:** Open Toolkit → *Apps* → *Update app ages…* For games in a category containing `Apps (`, it sets the numbered region (`00. Current` to `24. Discontinued`) and the platform ending (`(Current)` under 6 months, `(Possibly Discontinued)` under 1 year, `(Probably Discontinued)` under 2 years, then `(Discontinued)`) from the release date. You see the changes first. After you accept once, it runs by itself when Playnite starts or updates its library. To stop that, delete `app-ages-on.txt` in the data folder.
- **Image borders** (black 2px inside the picture; icons/headers also get round corners):
  - *Set image…* (right-click one game): pick icon, cover or background, then get a picture from Steam, SteamGridDB, IGDB or a file. Move/size the crop box and check the preview. Each type keeps its own picture (marked ✓), and *Save all chosen* saves them together. Untick the border for a picture that is already finished.
  - *Build a header…* (in *Set image*, icon only): put a logo on a background for games with no header. Get each from a site or a file, drag to move, and size the logo and background with the sliders.
  - *Copy images to other copies…* (right-click one game): gives its icon, cover and background to other games with the same name, such as the same game from another store.
  - *Get images for selected games…*: for each selected game, keeps finished pictures, adds the border to right-shaped ones, and otherwise takes one from a same-named copy, Steam, then SteamGridDB. You review up to 100 games before anything is saved. Unticked ones are remembered and skipped next time. If no site has the exact name, it retries without endings such as "Definitive Edition".
  - *Image sources setup…* (Open Toolkit → Setup): SteamGridDB API key, and optionally a Twitch client ID and secret for IGDB (if empty, the pair saved in Screenshot Gallery is used). Steam needs no key. Keys are encrypted for this Windows account.
  - *Add or fix image borders…* (right-click game(s)): adds the border to current images and redraws the corners of older bordered icons, with a before/after preview. Images of another shape are listed as skipped. A picture whose edges are already black counts as done.
  - Sizes: icon 460×215 (*Add or fix image borders* also shrinks older 920×430 ones), cover 600×900, background 1920×620. Replaced pictures are copied to the data folder's `image-backups\`.
- **Window icon & name:** Open Toolkit. Your earlier icon and name are carried over automatically.
- **Owned games list for SteamGifts:** Open Toolkit → *Owned games upload setup…* (paste a fine-grained GitHub token for this repository with Contents: Read and write, and pick sources; Steam and Offline start unticked). The list is then uploaded to `Userscripts/SteamGifts/Owned Games.csv` when Playnite starts, closes or updates its library, only if it changed. Columns are `Name,Source,GameId`; a game matched to Steam gets an extra `Steam` row with its app ID. A Steam store link on a game overrides the name search. Only new names are looked up (misses are retried after 30 days). *Games with no Steam match…* lists the rest. The token is encrypted for this Windows account and this Playnite folder, so packed copies don't upload.
- **Link helpers for themes:**
  - `{PluginConverter Plugin=PlayniteToolkit, Converter=LinkRowConverter}`: a link's Url → `Files` if it points to a local file or folder, otherwise nothing.
  - `Converter=LinkKindConverter`: Url → one of Folder, Pdf, Image, Video, Audio, Archive, Disc, Document, Spreadsheet, Text, Web page, Program, Ebook, File or Web.
  - `Converter=LinkGlyphConverter`: Url → an IcoFont character for that kind (use it with `FontFamily="{DynamicResource FontIcoFont}"`).
  - Local means the address starts with `{InstallDir}` (or another `{variable}`), a drive letter, `\\server`, `%VAR%` or `file:`.

`.pnexport` and `.pnpack` files from Playnite Transfer and the PowerShell Toolkit still import.

Data folder: `ExtensionsData\d3b6f1a2-6c1e-4f0b-9a57-3e2c8b7d4f10\` (the window icon and name are in `window-identity\`; Claude edits settings and backups in `claude-edits\`).
