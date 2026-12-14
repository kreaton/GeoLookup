# Third-party notices

**GeoLookup** is © 2026 Per Hejndorf and is licensed under the [MIT License](LICENSE), except where stated below. This file lists the third-party components, data and assets it uses, each under its own licence. Licence texts and copyright notices are kept by the upstream projects at the *Source* links; where a licence requires its notice to travel with binaries, the upstream package already carries it.

_Last reviewed: 2026-12-14. Versions are the ones resolved in this repository at that date; Dependabot keeps them current, so check the project files for the exact version of a given release._

## Libraries included in the application

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| NGeoNamesCore | 1.7.1 | MIT | [NuGet](https://www.nuget.org/packages/NGeoNamesCore/1.7.1) · [source](https://github.com/Hypnotoad08/NGeoNamesCore) (fork of [NGeoNames](https://github.com/RobThree/NGeoNames)) | No |
| MetadataExtractor | 2.10.0 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/MetadataExtractor/2.10.0) · [source](https://github.com/drewnoakes/metadata-extractor-dotnet) | No |
| Microsoft.Web.WebView2 | 1.0.4370.26 | BSD-3-Clause-style (Microsoft WebView2 SDK licence) | [NuGet](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4370.26) · [source](https://aka.ms/webview) | No |
| Velopack | 1.3.39-g8d2844f | MIT | [NuGet](https://www.nuget.org/packages/Velopack/1.3.39-g8d2844f) · [source](https://github.com/velopack/velopack) | No |
| Leaflet (vendored in `GeoLookup.Wpf/Map`) | 1.9.4 | BSD-2-Clause | [Leaflet/Leaflet](https://github.com/Leaflet/Leaflet) | No |

<details>
<summary>Indirect (transitive) dependencies — 2 packages</summary>

These packages are pulled in by the libraries above and are shipped with the application. All are used unmodified.

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| KdTree (via NGeoNamesCore; GeoLookup uses its own k-d tree) | 1.4.1 | MIT | [NuGet](https://www.nuget.org/packages/KdTree/1.4.1) · [source](https://github.com/codeandcats/KdTree) | No |
| XmpCore | 6.1.10.1 | BSD-3-Clause (Adobe XMP Toolkit) | [NuGet](https://www.nuget.org/packages/XmpCore/6.1.10.1) · [source](https://github.com/drewnoakes/xmp-core-dotnet) | No |

</details>

## Build, test and tooling (not distributed)

| Library | Version | Licence | Source | Modified |
|---|---|---|---|---|
| .NET Desktop Runtime (prerequisite, installed separately; not bundled) | 10.0 | MIT | [dotnet/runtime](https://github.com/dotnet/runtime) | No |
| coverlet.collector | 10.1.1 | MIT | [NuGet](https://www.nuget.org/packages/coverlet.collector/10.1.1) · [source](https://github.com/coverlet-coverage/coverlet) | No |
| Microsoft.NET.Test.Sdk | 17.14.2 | MIT | [NuGet](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.14.2) · [source](https://github.com/microsoft/vstest) | No |
| xunit | 2.9.3 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/xunit/2.9.3) · [source](https://github.com/xunit/xunit) | No |
| xunit.runner.visualstudio | 4.0.2 | Apache-2.0 | [NuGet](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.2) · [source](https://github.com/xunit/visualstudio.xunit) | No |

## Data and online services

These are used at run time but are not bundled in this repository or in the installer. Their own terms apply.

| Service | Used for | Terms | Source |
|---|---|---|---|
| GeoNames data dumps | Place names, positions, regions and countries, downloaded at the user's request into `%LOCALAPPDATA%\GeoLookup\Data` | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), © GeoNames | [www.geonames.org](https://www.geonames.org) · [download.geonames.org/export/dump](https://download.geonames.org/export/dump/) |
| OpenStreetMap tiles | Background map tiles, loaded at run time | Map data © OpenStreetMap contributors, ODbL 1.0; tiles subject to the OSMF Tile Usage Policy | [www.openstreetmap.org](https://www.openstreetmap.org/copyright) |
| GitHub Releases | Update check and downloads | GitHub Terms of Service | [github.com/kreaton/GeoLookup/releases](https://github.com/kreaton/GeoLookup/releases) |

## Icons and images

| Asset(s) | Origin | Licence |
|---|---|---|
| `GeoLookup.Wpf/app.ico` | Drawn for this project by a script (a globe with a red map pin), generated with AI coding assistance | MIT (as part of this project) |
| `GeoLookup.Wpf/Map/images/marker-icon-2x.png`, `GeoLookup.Wpf/Map/images/marker-icon.png`, `GeoLookup.Wpf/Map/images/marker-shadow.png` | Leaflet 1.9.4 marker and control images | BSD-2-Clause (Leaflet) |
| `GeoLookup.Wpf/Assets/bmc-button.png` | Buy Me a Coffee's official yellow button from their brand assets, resized by the author to 256 × 72 px; links to the author's own Buy Me a Coffee page | Buy Me a Coffee brand asset, used as they provide it for creators' links; not covered by this project's MIT License |

## Trademarks

Microsoft, Windows, .NET and other Microsoft product names are trademarks of the Microsoft group of companies. GeoNames is a trademark of its owner. Buy Me a Coffee and its cup logo are trademarks of Buy Me a Coffee. All other product names, logos and brands mentioned in this repository are the property of their respective owners. They are used only to identify the services and tools this project works with, and their use does not imply endorsement.
