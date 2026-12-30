# ImageFolderSync

Put photos in a folder and they appear on your WinTAK map, at the place where each one was taken. You can keep them to yourself or share them with your team.

**New to TAK?** WinTAK is the Windows version of TAK (Team Awareness Kit), a family of map apps that show a team where everyone is. A **plugin** is an add-on for it. Most phones and drones save the GPS position inside each photo, and that is what this plugin reads.

> **WinTAK is end of life.** This plugin is for people who already use WinTAK. For a new desktop set-up, consider TAKX. There is no TAKX version of this plugin yet.

> **Before you choose a folder, check the Auto-Send setting.** With **Broadcast** selected, a marker and a small copy of every photo in the folder goes to everyone on your TAK servers, with its exact position. Choose **None** to keep them on your computer. In the newest source code **None** is the default, but the released version 1.1 may start with a different setting.

## What it looks like

![The Image Folder Sync pane beside a map: the watched folder, the Auto-Send choice set to None, a strip of photo thumbnails and a list of photos with their coordinates, and a marker on the map for each photo with a position](docs/images/image-folder-sync.png)

*Pick a folder and each photo with a position gets a marker. Simulated: the pane is redrawn from the newest source
code, with a drawn map and made-up photos.*

---

## Features

Some of these are newer than the released version 1.1 and are only in the source code for now: HEIC photos, the thumbnail strip, the time-window filter, send once, incoming photos, camera cards, waiting for the whole photo, and sending a small copy.

- **Automatic folder watching** — monitors a selected folder for new images in real time
- **Camera cards** — turn on *Include subfolders* to watch a whole `DCIM` folder, including folders the camera adds later. A removed card or lost network drive is picked up again when it returns
- **Waits for the whole photo** — a photo is read only after it has stopped growing and no program is still writing it
- **GPS EXIF extraction** — reads latitude, longitude, and altitude directly from image metadata
- **HEIC/HEIF photos** — `.heic`/`.heif`/`.hif` files from newer iPhones and Android phones are watched too. Their GPS and capture time are read by a built-in parser (no codec or extra package needed). When Windows has the free *HEIF Image Extensions* (and *HEVC Video Extensions*) from the Microsoft Store, the marker's attachment is saved as a JPEG so it opens in WinTAK and on ATAK/iTAK; without them the original `.heic` is attached and the thumbnail shows the file name
- **Thumbnail strip** — a scrollable row of thumbnails above the list; click one to select it and pan to its marker
- **Time-window filter** — show only photos taken in the last 15 min / hour / 6 h / 24 h / 7 days (EXIF capture time, else the file's modified time). The filter applies to the thumbnails and the list and is saved with the other settings
- **Map markers** — places a marker for each geotagged image; clicking a marker in the list pans the map to it
- **Flexible auto-send** — choose how new markers are distributed:
  - **None** — local map only (the default, so photo positions stay on this machine until you choose)
  - **Broadcast** — sends to all connected TAK server outputs
  - **Specific contacts** — unicast to selected contacts only
  - **DataSync mission** — pushes into a mission feed on a connected TAK server
- **Attachment support** — images are linked to their map marker and accessible via the marker detail popup on this WinTAK. The full-size photo never leaves this computer
- **Small copy for other users**: after each marker, a small copy of the photo (up to 640 pixels and 30 KB) goes to the same people. It carries no camera details, owner name, serial number or embedded position; the marker itself gives the position. Turn it off with *Also send a small copy of each photo*. See [who can see it](#who-sees-the-small-copy)
- **Persistent settings** — watched folder, send mode, selected contacts, and selected mission are saved across restarts
- **Send once** — each photo is sent over the network only once, even across WinTAK restarts. Sent photos are recorded by SHA-256 of the file in `%APPDATA%\WinTAK\ImageFolderSync.sent`; delete that file to allow everything to be sent again
- **Incoming photos** — image CoT (`b-i-x-i`) from other TAK users is shown as a marker on the local map with the photo (JPEG/PNG up to 20 MB) saved as its attachment. It is not passed to WinTAK's own image handler, which crashes on photos from senders it does not know

---

## Requirements

- WinTAK, in the exact version named in the `.wpk` file (for example `5.6.0.151`). A build for one WinTAK version does not load in another
- Images must contain GPS EXIF data (lat/lon). Most smartphones and drones embed this automatically.

---

## Installation

1. Download the `.wpk` for your WinTAK version, for example `ImageFolderSync-1.1-5.6.0.151.wpk`, from the [Releases](../../releases) page
2. In WinTAK, go to **Tools → Plugins Manager**
3. Click **Import** and select the `.wpk` file
4. Restart WinTAK when prompted
5. Look for the **Image Folder Sync** button under **Home → VISTA Tools**

To remove it, uninstall it in the same Plugins Manager.

---

## Usage

1. Click the **Image Folder Sync** button in the **Home → VISTA Tools** ribbon group to open the pane
2. Click **Browse...** and select the folder to watch. For a camera card, pick `DCIM` and tick **Include subfolders**
3. Under **Auto-Send**, choose how markers should be distributed:
   - Select **Specific contacts** and click **Refresh** to load contacts from WinTAK, then check the ones that should receive markers
   - Select **DataSync mission**, click **Refresh** to load missions from connected TAK servers, then pick one from the dropdown
   - Select **None** to keep the photos on your own map
   - *Also send a small copy of each photo* is on to begin with. Untick it if the link is very slow or the pictures should stay with you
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

### Who sees the small copy

| Receiver | Marker | Small photo |
|---|---|---|
| ATAK | Yes | Yes, as the marker's attachment. ATAK's public source handles it |
| WinTAK with this plugin, 1.1.2 or newer | Yes | Yes, as the marker's attachment |
| WinTAK without this plugin, TAKX, iTAK | Yes | Not known yet. Try it before you rely on it |
| CloudTAK | Yes | No. It reads the photo but doesn't display it; it only shows files stored on the TAK server |

None of this has been tried between real devices yet. [docs/FIELD-TEST.md](docs/FIELD-TEST.md) has the steps.

<details><summary>Why it works this way</summary>

The photo is a base64 `<image mime="image/jpeg">` detail inside the marker's own CoT event. The other ways were to upload each photo to the TAK server, or to send a data package per photo. The first needs a server, and no upload call turned up in WinTAK 5.8's public plugin interfaces. The second only goes to named contacts and gives each of them a separate file to receive for every photo.

- The marker is sent first and the photo follows as a second message for the same marker. If the photo is lost, the marker still arrives.
- TAK messages are limited to 64 KB, so the photo is shrunk until it is at most 30 KB (40 KB as sent). If that isn't possible, only the marker goes.
- On a local network without a server, a message this size is split into many pieces, and losing one loses the photo.
- In a DataSync mission, ATAK may save the photo again each time the mission is downloaded again.

</details>

### If a photo doesn't appear

- **Red in the list:** the photo has no position. Photos sent through chat apps or social media usually lose it, so copy the original file from the phone or drone. Location must also have been on for the camera when the photo was taken.
- **Not in the list:** check that the file is in the watched folder itself (or turn on **Include subfolders**), and that the **Taken** filter isn't hiding it.
- **The plugin isn't in WinTAK:** the `.wpk` only loads in the WinTAK version in its file name. Check your version under WinTAK's About window.

---

## Developer Setup

### Prerequisites

- Visual Studio 2022
- .NET Framework 4.8
- WinTAK installed. The build looks in `C:\Program Files\WinTAK`; pass `-p:WinTakDir="<path>"` (or set a `WinTakDir` environment variable) if it is somewhere else

### SDK DLLs

The build references the WinTAK DLLs in `WinTakDir`. For the default version (5.6.0.151) you can copy these into `libs\` (git-ignored) instead:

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

1. Install Python 3 and make sure `python` is on `PATH` (the Release build calls it to package the `.wpk`).
2. Make sure the WinTAK DLLs can be found (see above).
3. Open `ImageFolderSync.sln` in Visual Studio 2022 and build (solution platform **Any CPU**; the project itself sets `PlatformTarget` to x64). Or from a Developer Command Prompt:

   ```
   msbuild ImageFolderSync.sln /p:Configuration=Release "/p:Platform=Any CPU"
   ```

| Configuration | Output |
|---|---|
| `Debug` | Compiles and copies DLL to `<WinTakDir>\Plugins\` for live testing (`-p:WinTakPluginDir=` to change, `-p:DeployPlugin=false` to skip) |
| `Release` | Compiles and produces `bin\Release\WinTAK-Plugin-ImageFolderSync-<version>-5.6-civ-release.wpk` |

#### Building for another WinTAK version

WinTAK only loads a plugin built for its own version. Build once per version, against that version's DLLs. The full version number is shown in Windows under Settings → Apps, or in the properties of `WinTAK.exe`:

```
msbuild ImageFolderSync.sln /p:Configuration=Release "/p:Platform=Any CPU" -p:WinTakSdkVersion=<version> -p:WinTakDir="<path to that WinTAK>"
```

This sets the plugin's `TakSdkVersion`, the package manifest and the file name, and writes to `bin\Release-<version>\`.

#### Packaging with build-wpk.py

The Release build runs `build-wpk.py` for you (the `PackageWpk` target). To package a DLL by hand:

```
python build-wpk.py <version> <sdk_version> <dll_path> <assets_dir> <out_path>

python build-wpk.py 1.1 5.6.0.151 bin\Release\ImageFolderSync.dll Assets bin\Release\WinTAK-Plugin-ImageFolderSync-1.1-5.6-civ-release.wpk
```

| Argument | Meaning |
|---|---|
| `version` | Plugin version written into the package manifest (the build passes `WpkVersion`) |
| `sdk_version` | WinTAK SDK version written into the manifest (`5.6.0.151`) |
| `dll_path` | The compiled `ImageFolderSync.dll` |
| `assets_dir` | Folder holding `Large.png`, used as the package icon if present |
| `out_path` | The `.wpk` to write (overwritten if it exists) |

The `.wpk` is a zip containing `manifest.xml` (generated by the script), `icon.png` and `plugin/x64/ImageFolderSync/ImageFolderSync.dll`.

### Tests

`ImageFolderSync.Tests/` holds xUnit tests for the EXIF GPS reader and for making the small photo copy. They make their pictures in memory, so no real photos are involved. Both use WPF/WIC, so the tests target `net8.0-windows` and run on Windows only; they do not need the WinTAK DLLs:

```
dotnet test ImageFolderSync.Tests
```

The test project is not part of `ImageFolderSync.sln`, so the plugin build does not need the .NET 8 SDK.

### Field test

[docs/FIELD-TEST.md](docs/FIELD-TEST.md) has the desk rehearsal and the sortie test sheet. `tools/make-test-photos.py` writes made-up geotagged photos the way a camera would.

### Releasing a new version

1. Bump `<WpkVersion>` in `ImageFolderSync.csproj`
2. Build in Release configuration
3. Create a GitHub release, tag it (e.g. `v1.2`), and attach one `.wpk` per WinTAK version

### Portable logic tests

`ImageFolderSync.Core.Tests/` covers the logic that needs neither WPF nor WinTAK: the HEIF container reader, the TIFF/EXIF GPS and capture-time parser, the time-window filter, the small photo copy (size, metadata removal) and the folder watcher (on a temporary folder). Every test file is generated in memory with made-up coordinates. It targets plain `net8.0`, so it runs on any OS:

```
dotnet test ImageFolderSync.Core.Tests
```

It is not part of `ImageFolderSync.sln`.

---

## License

Copyright 2026 Jonathan V. Pattara

Licensed under the [Apache License, Version 2.0](LICENSE).
