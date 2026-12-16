# ImageFolderSync

A WinTAK plugin that watches a folder for GPS-tagged photos and automatically plots them as map markers, with support for broadcasting or targeting specific contacts and DataSync missions.

---

## Features

- **Automatic folder watching** — monitors a selected folder for new images in real time
- **GPS EXIF extraction** — reads latitude, longitude, and altitude directly from image metadata
- **HEIC/HEIF photos** — `.heic`/`.heif`/`.hif` files from newer iPhones and Android phones are watched too. Their GPS and capture time are read by a built-in parser (no codec or extra package needed). When Windows has the free *HEIF Image Extensions* (and *HEVC Video Extensions*) from the Microsoft Store, the marker's attachment is saved as a JPEG so it opens in WinTAK and on ATAK/iTAK; without them the original `.heic` is attached and the thumbnail shows the file name
- **Thumbnail strip** — a scrollable row of thumbnails above the list; click one to select it and pan to its marker
- **Time-window filter** — show only photos taken in the last 15 min / hour / 6 h / 24 h / 7 days (EXIF capture time, else the file's modified time). The filter applies to the thumbnails and the list and is saved with the other settings
- **Map markers** — places a marker for each geotagged image; clicking a marker in the list pans the map to it
- **Flexible auto-send** — choose how new markers are distributed:
  - **None** — local map only
  - **Broadcast** — sends to all connected TAK server outputs
  - **Specific contacts** — unicast to selected contacts only
  - **DataSync mission** — pushes into a mission feed on a connected TAK server
- **Attachment support** — images are linked to their map marker and accessible via the marker detail popup
- **Persistent settings** — watched folder, send mode, selected contacts, and selected mission are saved across restarts

---

## Requirements

- WinTAK 5.6.0.151 or later
- Images must contain GPS EXIF data (lat/lon). Most smartphones and drones embed this automatically.

---

## Installation

1. Download `ImageFolderSync-<version>-5.6.0.151.wpk` from the [Releases](../../releases) page
2. In WinTAK, go to **Tools → Plugins Manager**
3. Click **Import** and select the `.wpk` file
4. Restart WinTAK when prompted

---

## Usage

1. Click the **Image Folder Sync** button in the **Home → VISTA Tools** ribbon group to open the pane
2. Click **Browse...** and select the folder to watch
3. Under **Auto-Send**, choose how markers should be distributed:
   - Select **Specific contacts** and click **Refresh** to load contacts from WinTAK, then check the ones that should receive markers
   - Select **DataSync mission**, click **Refresh** to load missions from connected TAK servers, then pick one from the dropdown
4. Drop GPS-tagged images into the watched folder — markers appear on the map automatically
5. Use **Retry Missing GPS** to re-attempt EXIF reading on any images that had no coordinates when first detected
6. Click a row in the list, or a thumbnail, to pan the map to that marker
7. Use the **Taken** drop-down to limit the thumbnails and list to recent photos. Photos outside the window stay on the map; only the pane is filtered

### Status indicators

| Color | Meaning |
|---|---|
| Green | On map |
| Orange | Pending (GPS found, not yet posted) |
| Red | No GPS data found |

---

## Developer Setup

### Prerequisites

- Visual Studio 2022
- .NET Framework 4.8
- WinTAK 5.6.0.151 installed at `D:\Apps\`

### SDK DLLs

The `libs\` folder is git-ignored. Copy the following files from your WinTAK installation (`D:\Apps\`) into `libs\`:

```
TAK.Engine.dll
WinTak.Framework.dll
WinTak.Common.dll
WinTak.CursorOnTarget.dll
WinTak.Net.dll
Prism.dll
Prism.Mef.Wpf.dll
Prism.Wpf.dll
```

### Build

| Configuration | Output |
|---|---|
| `Debug` | Compiles and copies DLL to `D:\Apps\Plugins\` for live testing |
| `Release` | Compiles and produces `bin\Release\ImageFolderSync-<version>-5.6.0.151.wpk` |

### Releasing a new version

1. Bump `<WpkVersion>` in `ImageFolderSync.csproj`
2. Build in Release configuration
3. Create a GitHub release, tag it (e.g. `v1.2`), and attach the `.wpk` from `bin\Release\`

### Portable logic tests

`ImageFolderSync.Core.Tests/` covers the logic that needs neither WPF nor WinTAK: the HEIF container reader, the TIFF/EXIF GPS and capture-time parser, and the time-window filter. Every test file is generated in memory with made-up coordinates. It targets plain `net8.0`, so it runs on any OS:

```
dotnet test ImageFolderSync.Core.Tests
```

It is not part of `ImageFolderSync.sln`.

---

## License

Copyright 2026 Jonathan V. Pattara

Licensed under the [Apache License, Version 2.0](LICENSE).
