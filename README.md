# GeoLookup

[![Release](https://img.shields.io/github/v/release/kreaton/GeoLookup)](https://github.com/kreaton/GeoLookup/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
![Windows](https://img.shields.io/badge/platform-Windows-lightgrey)
![.NET 10](https://img.shields.io/badge/.NET-10-lightgrey)
![WPF](https://img.shields.io/badge/UI-WPF-lightgrey)
[![GitHub stars](https://img.shields.io/github/stars/kreaton/GeoLookup?style=flat&logo=github&color=yellow)](https://github.com/kreaton/GeoLookup/stargazers)

⭐ If GeoLookup earns a place on your machine, [star it on GitHub](https://github.com/kreaton/GeoLookup) — it's free, made by one developer, and stars are how other people find it.

**Place names to coordinates and back, and where your photos were taken.**

Type a place name and get its coordinates, or give a position and get the nearest places, with distance and direction, all on a map. Point it at a folder of photos and it lists where each one was taken, with filters by date, country, region and place. Everything runs offline on [GeoNames](https://www.geonames.org) data, using a k-d tree, so a lookup among a million places takes well under a millisecond.

## Install

**[Download the installer](https://github.com/kreaton/GeoLookup/releases/latest/download/GeoLookup-win-Setup.exe)** and run it. If your PC doesn't have the .NET 10 Desktop Runtime yet, the installer adds it.

The installer isn't code-signed, so Windows may warn you about it. To continue, choose **More info → Run anyway**.

The app checks for a newer version each time it starts, downloads it in the background and installs it when you close the app. To update right away, choose **Help → About GeoLookup → Check for updates**. To remove the app, use **Settings → Apps → Installed apps** in Windows.

## Place data

GeoLookup ships without place data. On first start it offers to download a starter set from GeoNames: every town with 1000 or more inhabitants worldwide, with region and country names (about 12 MB, into `%LOCALAPPDATA%\GeoLookup\Data`).

For every village, farm, hill and lake in a country, add that country's file, such as `DK.zip`, under **Settings → Download from GeoNames**, or download files yourself from [download.geonames.org/export/dump](https://download.geonames.org/export/dump/) and add them under **Settings → GeoNames sources and index**:

- Add folders, `.zip` downloads or `.txt` files. Zips are read directly, without unpacking them to disk.
- Every file is recognised by itself: place tables (`DK.txt`, `cities1000.txt`, `allCountries.txt` …), `admin1CodesASCII.txt` (region names) and `countryInfo.txt` (country names). The window lists what each source holds, and warns when region or country names are missing.
- The order is the priority: a place found in several sources is taken from the first.

The index (k-d tree and name index) is built once and saved to `%LOCALAPPDATA%\GeoLookup\index.bin`, so later starts load in about half a second. It is rebuilt by itself when a source file changes, and **Settings → Rebuild index now** forces it.

`allCountries.zip` holds about 13 million places and needs 10 GB of memory or more; country files or `cities500.zip` are usually a better choice. Note that `export/zip/allCountries.zip` on GeoNames is the *postal code* file, which GeoLookup doesn't use.

## Using it

**Name → Lat/Lon**: type a name. Matches come as you type, exact names first, then names that start with it, then names that contain it. Alternate names count, and so do spellings without Danish and other letters: `kobenhavn`, `koebenhavn` and `copenhagen` all find København. Tick **Populated places only** to leave out hills, lakes and farms.

**Lat/Lon → Name**: type a position, such as `55.6761, 12.5683`, or click the map. You get the nearest places with distance and compass direction.

**Photos**: choose a folder of JPEG and HEIC photos and click **Scan**. Each photo with a GPS position gets the nearest place, region and country, and shows as a dot on the map.

- Filter by date taken (the last year by default), country, region and place, or show only photos with GPS.
- Click a column header to sort.
- Right-click for full screen (on the screen you choose, with rotate), open in the default program, show in File Explorer, copy, move, or delete to the Recycle Bin, for one photo or a whole selection.
- **Refresh** (F5) rescans the folder and keeps the filters and selection. **Export CSV** saves the list, in Excel's format for your region or as standard CSV.
- Files that are still in iCloud, OneDrive or another cloud are skipped by default, so a scan never downloads them.

| Key | Action |
| --- | --- |
| Enter | Full screen |
| Double-click | Open in the default program |
| Delete | Delete to the Recycle Bin |
| Ctrl+C | Copy the files |
| F5 | Refresh the photo folder |
| F1 | About GeoLookup |

In full screen: ← → (or the mouse wheel, Space, Page Up/Down) step through the photos, R and L rotate, I shows the info bar, Esc or a double-click closes.

## Privacy

Lookups run on your PC. The map tiles come from openstreetmap.org, so the part of the map you look at goes there. The data download contacts download.geonames.org, and the update check contacts GitHub when the app starts. Nothing else leaves the PC. The map needs the WebView2 runtime that comes with Windows 11.

## Credits

Made by Per Hejndorf, with Claude (Anthropic). The same credits are in **Help → About GeoLookup**.

- Place data from [GeoNames](https://www.geonames.org), licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), downloaded at run time
- [NGeoNamesCore](https://github.com/Hypnotoad08/NGeoNamesCore) (MIT), a fork of [NGeoNames](https://github.com/RobThree/NGeoNames) by Rob Janssen, for reading GeoNames files
- [MetadataExtractor](https://github.com/drewnoakes/metadata-extractor-dotnet) by Drew Noakes (Apache-2.0), for EXIF in JPEG and HEIC
- [Leaflet](https://leafletjs.com) by Volodymyr Agafonkin (BSD-2-Clause), for the map page
- Map data © [OpenStreetMap](https://www.openstreetmap.org/copyright) contributors
- WebView2 by Microsoft, for the map
- [Velopack](https://velopack.io), for installs and updates

© 2026 Per Hejndorf

---

## For developers

| Project | Description |
| --- | --- |
| `GeoLookup.Core` | GeoNames sources (folders, zips, txt), the k-d tree over unit-sphere (x, y, z) vectors, the name index and its cache, photo scanning, CSV export and file actions, with no UI |
| `GeoLookup.Wpf` | The app |
| `GeoLookup.Tests` | xUnit tests of the core, on small generated GeoNames files |

The repository holds no GeoNames data. Use the app's download, or point it at your own files.

### How the lookup works

Every (latitude, longitude) becomes a point (x, y, z) on the unit sphere. Straight-line (chord) distance between those points orders places exactly as distance along the Earth's surface does, so an ordinary 3D k-d tree finds the nearest places without special cases at the poles or the date line. The chord is turned into kilometres with 2·asin(c/2)·R at the end. The tree is balanced and stored in flat arrays, and the cache saves it as is.

### Build and run

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project GeoLookup.Wpf
```

```bash
dotnet test GeoLookup.Tests
```

### Releases

Every push to `main` runs the tests, builds the app on GitHub Actions and publishes a new release, one patch version higher than the last (`.github/workflows/release.yml`). To push without releasing, add `[skip ci]` to the commit message. You can also start a release by hand from the repository's Actions tab, or run `GeoLookup.Wpf\BuildRelease.ps1` locally. Add `-LocalOnly` to build without uploading.

The repository must stay public, because the update check reads its releases without logging in.

## Changelog

See [CHANGELOG.md](https://github.com/kreaton/GeoLookup/blob/changelog/CHANGELOG.md) for what changed in each release. It is rebuilt from the commit history after every release (`.github/workflows/changelog.yml`).

## License & Authorship

This project is distributed under the terms of the [MIT License](LICENSE).

**AI authorship note:** Most of the source code in this repository was generated with AI coding agents (Claude Code), under my direction and review. Purely AI-generated material may not be eligible for copyright protection in some jurisdictions. To the extent any part of this project is protected by copyright, it is licensed under the MIT License, and the license's warranty and liability disclaimers apply to the project as a whole.

<!-- notices:start -->
### Independent development

GeoLookup is an independent, personal project developed by Per Hejndorf. It is not affiliated with, endorsed by or sponsored by GeoNames, Microsoft or any other rights holder (including OpenStreetMap Foundation). Product names and logos are trademarks of their respective owners and are used only to identify the services and tools the project works with.

### Third-party notices and asset provenance

[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) lists every third-party library, data source and online service the project uses, with version, licence, source and whether it was modified. It also records where the icons and images came from and how they are licensed.
<!-- notices:end -->
