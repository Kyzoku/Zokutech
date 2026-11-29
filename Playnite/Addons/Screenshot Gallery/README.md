# Screenshot Gallery (Playnite add-on)

A screenshot viewer for the game details panel. It replaces Screenshot Utilities and its provider add-ons.

- **It never takes focus and never scrolls the details page.** Nothing in the viewer can take keyboard focus, and its "scroll me into view" requests are blocked. The thumbnail strip scrolls on its own without moving the page, and the mouse wheel over the thumbnails scrolls the page. Hold **Shift** to scroll the thumbnails instead.
- **Steam first, then other places.** It tries each source in the order you set in Settings and stops at the first one that has screenshots. You can also turn on combining all sources.
  - **Steam:** uses the game's Steam ID, its Steam or SteamDB link, or a search of the Steam store by name.
  - **GOG:** uses the GOG library ID, a gogdb link, or a catalog search by name.
  - **IGDB:** optional. Needs a free Twitch developer app.
  - **RAWG:** optional. Needs a free API key.
  - **Local folders:** your own screenshot folders, built from patterns like `D:\Screenshots\{Name}` or Steam's `userdata\...\760\remote\{SteamAppId}\screenshots`.
- **Not enough screenshots?** If a source has fewer than a set number (default 4), the next source fills in. Copies of the same picture from two stores are detected and skipped.
- Results are cached for each game, so after the first lookup the viewer appears instantly. Images are saved in the add-on's data folder.
- **Same name, different game:** when a game is found by name, the release year must match Playnite's within a year, so remakes and unrelated games with the same title are skipped. Games without a release date in Playnite skip this check.
- **A site having a bad moment doesn't count as "no screenshots".** It tries again next time, and a lookup where one source failed is re-checked after a day.
- Screenshots of games you remove from Playnite are deleted automatically. Settings shows how much space the cache uses and has a "Clear all" button.
- **Small cache:**
  - Thumbnails and panel images are saved as smaller JPEG copies; they look the same at the size they're shown.
  - Full-size originals are only downloaded for the full-size viewer.
  - A disk space limit (default 2 GB) deletes the screenshots you haven't looked at for the longest.
- **Lookup details:** right-click a game → Screenshot Gallery → *Lookup details*. It shows what every source did: which ID it used, what a name search found, and which keys were refused.
- Click the image to open the full-size viewer:
  - **Browse:** ← →, the mouse wheel, the side arrows, or the thumbnail strip along the bottom.
  - **Zoom:** click the image to zoom to actual size at that spot (2× for small images). Drag to move around, use the wheel to zoom in or out, and click again to see the whole image.
  - **Close:** Esc leaves zoom first, then closes. Right-click also closes. There's also a button to open the file.

## Build (once, about 10 seconds)

You don't need Visual Studio. The script uses the C# compiler that comes with Windows.

1. Put this folder anywhere, e.g. `...\Playnite\Themes\_build\addons\ScreenshotGallery\`.
2. Double-click **`build.bat`**. It looks for Playnite in `C:\Portable Files\Playnite`. To point it somewhere else, run
   `powershell -ExecutionPolicy Bypass -File build.ps1 -PlayniteDir "D:\Other\Playnite"`
3. Drag the resulting `ScreenshotGallery_<version>.pext` onto Playnite to install it, then restart Playnite.

If the build stops with compiler errors, copy the red text back to Claude.

## Put it in the theme

In `Views/DetailsViewGameOverview.xaml`, find the Screenshot Utilities element:

```xml
<ContentControl x:Name="ScreenshotUtilities_ScreenshotViewerControl" ... />
```

and replace it with:

```xml
<ContentControl x:Name="ScreenshotGallery_Viewer" />
```

To hide the whole panel (header included) when a game has no screenshots, bind the panel's `Visibility`:

```xml
Visibility="{PluginSettings Plugin=ScreenshotGallery, Path=HasScreenshots, Converter={StaticResource BooleanToVisibilityConverter}}"
```

Other values themes can use: `ScreenshotCount` and `IsLoading`.

After that, disable or uninstall Screenshot Utilities and its provider add-ons (Add-ons → Extensions).

## Right-click menu (Screenshot Gallery)

| Item | What it does |
|---|---|
| Look up screenshots again | Ignores the cache and searches again. Works on several selected games at once. |
| Set Steam App ID… / Set GOG product ID… | Use these when the name search finds nothing or finds the wrong game. You can paste a store URL. |
| Search using a different name… | For games whose Playnite name differs from the store name. |
| Wrong game? Stop using *Source* for this game | When a name search matched a different game: removes those screenshots and skips that source for this game only. "Use … again" undoes it. |
| Turn off screenshots for this game | Stops looking for screenshots for this game. |
| Delete cached screenshots | Removes the saved list and images for the selected games. |
| Open downloaded images folder | |

Main menu → Extensions → Screenshot Gallery → **Look up screenshots for games that don't have any yet** runs a batch lookup with a progress bar. You can cancel it.

## Settings

Source order, which sources are on, combine sources, Steam name search, auto lookup on select, IGDB and RAWG keys, local folder patterns, cache times, maximum screenshots, image and thumbnail size, the source label, and the "No screenshots found" text.

## Files

- `src/`: C# source (C# 5, so the built-in Windows compiler can build it)
- `extension.yaml`, `icon.png`: the add-on manifest and icon
- Data: `Playnite\Data\ExtensionsData\ca730337-b1a3-497a-b836-49d27b2c880e\` (`cache\`, `images\`, `overrides.json`)
