# ImageFolderSync

A WinTAK plugin that watches a folder for GPS-tagged photos and automatically plots them as map markers, with support for broadcasting or targeting specific contacts and DataSync missions.

---

## Features

- **Automatic folder watching** — monitors a selected folder for new images in real time
- **GPS EXIF extraction** — reads latitude, longitude, and altitude directly from image metadata
- **Map markers** — places a marker for each geotagged image; clicking a marker in the list pans the map to it
- **Flexible auto-send** — choose how new markers are distributed:
  - **None** — local map only
  - **Broadcast** — sends to all connected TAK server outputs
  - **Specific contacts** — unicast to selected contacts only
  - **DataSync mission** — pushes into a mission feed on a connected TAK server
- **Attachment support** — images are linked to their map marker and accessible via the marker detail popup
- **Persistent settings** — watched folder, send mode, selected contacts, and selected mission are saved across restarts
- **Send once** — each photo is sent over the network only once, even across WinTAK restarts. Sent photos are recorded by SHA-256 of the file in `%APPDATA%\WinTAK\ImageFolderSync.sent`; delete that file to allow everything to be sent again
- **Incoming photos** — image CoT (`b-i-x-i`) from other TAK users is shown as a marker on the local map with the photo (JPEG/PNG up to 20 MB) saved as its attachment. It is not passed to WinTAK's own image handler, which crashes on photos from senders it does not know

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
6. Click a row in the list to pan the map to that marker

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

---

## License

Copyright 2026 Jonathan V. Pattara

Licensed under the [Apache License, Version 2.0](LICENSE).
