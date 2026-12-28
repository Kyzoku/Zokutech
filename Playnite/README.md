# Playnite

Kryzalin's add-ons and theme for [Playnite](https://playnite.link/).

**Latest release:** [playnite-toolkit-v8.9](https://github.com/Kyzoku/Zokutech/releases/tag/playnite-toolkit-v8.9) (Playnite Toolkit 8.9). The Helium Tweaked themes 1.71.5.47 are in [helium-tweaked-v1.71.5.47](https://github.com/Kyzoku/Zokutech/releases/tag/helium-tweaked-v1.71.5.47). Screenshot Gallery 1.3.1 is in [playnite-2026.11.29](https://github.com/Kyzoku/Zokutech/releases/tag/playnite-2026.11.29). All releases: [Releases page](https://github.com/Kyzoku/Zokutech/releases).

## Installing

1. Download the `.pext` add-ons and `.pthm` themes you want from the releases above.
2. Drag each file onto Playnite (or double-click it), confirm, and restart Playnite when asked.
3. Themes: install [NunitoBlack.ttf](Themes/NunitoBlack.ttf) first: open it, click the download button, then right-click the file → *Install for all users*. Without it, the title falls back to Segoe UI Black. Then pick the theme in *Settings → Appearance → Desktop theme*.
4. Upgrading a theme over a newer version of itself: delete `Data\Themes\Desktop\<theme Id>` in your Playnite folder first.
5. Screenshot Gallery: IGDB and RAWG are optional and need your own keys (see its README). Keys stay in your Playnite data folder.

The themes have their own Ids, so they install alongside stock Helium and Helium updates won't overwrite them.

## What's here

| Folder | What it is |
|---|---|
| `Addons/Playnite Toolkit/` | Move games, theme and settings between Playnite installs; clean up leftover extension data; set the window icon and name; keep software entries' versions, ages and installer backups up to date; update portable apps with a preview, a backup and undo; save game images as much smaller WebP files; list what it changed and when; link helpers for themes. See its [README](Addons/Playnite%20Toolkit/README.md). |
| `Addons/Screenshot Gallery/` | Screenshot viewer for the game details page, pulling from Steam, GOG, IGDB, RAWG or local folders. See its [README](Addons/Screenshot%20Gallery/README.md). |
| `Themes/_build/` | Scripts that build **Helium Tweaked** and **Helium Tweaked (Pastel)** from the base theme. |
| `Themes/Helium Tweaked - Base.pthm` | Helium (kkcd fork) 1.71.5 with my layout tweaks merged in. Input for the build script; don't install it. |
| `Themes/NunitoBlack.ttf` | Title font used by the themes (SIL Open Font License, see `Nunito - OFL license.txt`). Right-click → *Install for all users*. |

## Building

**Add-ons:** double-click `build.bat` in the add-on's folder. It uses the C# compiler that comes with Windows (.NET Framework 4.x) and Playnite's SDK from `C:\Portable Files\Playnite`. For a different Playnite folder:

```
powershell -ExecutionPolicy Bypass -File build.ps1 -PlayniteDir "D:\Path\To\Playnite"
```

The `.pext` is written next to `build.bat`.

**Themes:** needs Python 3. In `Themes\_build`, bump the version in `variants` inside `build_theme.py`, then run:

```
python build_theme.py
```

The two `.pthm` files are written to `Themes\`. Optional contrast check on the unzipped themes:

```
python contrast_scan.py <regular theme folder> <pastel theme folder>
```

## Credits

- The themes are based on [Helium (kkcd fork)](https://github.com/kushagr-m/Helium) by KKCD, originally created by [darklinkpower](https://github.com/darklinkpower/Helium). MIT License, see `Themes/HELIUM-LICENSE.txt`.
- Nunito by Vernon Adams and contributors, SIL Open Font License 1.1.
