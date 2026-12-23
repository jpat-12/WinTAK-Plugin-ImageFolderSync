# Field test

Two rehearsals at a desk, then one sortie. Write down the result of each step; "it seemed fine" is not a result.

You need two computers or devices on the same TAK Server (the sender runs WinTAK with this plugin, the other plays the command post), and Python 3 on the sender for the made-up photos. Use a test mission or a test server, not a live one.

## 1. Desk rehearsal with made-up photos

In the pane, pick `C:\test-photos`, tick **Include subfolders**, and set **Auto-Send** to the mode the sortie will use.

| Step | Do this | Pass when |
|---|---|---|
| Normal pace | `python tools/make-test-photos.py C:\test-photos --count 20` | 20 markers on both screens, in an orbit, none twice |
| Burst | same, `--count 200 --interval 0` | 200 more markers, none missing or listed twice |
| Slow copy | same, `--count 3 --slow 10` | Each photo appears only after its copy ends, and its attachment opens |
| No GPS | same, `--count 10 --no-gps-every 5` | 8 markers; 2 rows are red |
| Small photos | With *Also send a small copy of each photo* ticked, open three markers on the other device | The photo is there, upright, and is not the full-size file. Note the app and version: ATAK, WinTAK with and without the plugin, CloudTAK, TAKX |
| Small photos off | Untick it and send three more | Markers only |
| Restart | Close and reopen WinTAK | The command post gets nothing a second time; send mode, contacts and mission are still set |

The second and later runs write the same file names again. Delete `C:\test-photos\DCIM` between runs.

## 2. Desk rehearsal with the real camera

Take 10 photos outdoors with the camera and laptop you will fly with, then connect the card or camera and pick its `DCIM` folder.

- A camera connected over USB often shows up as a *device* (MTP), not as a drive letter. The plugin can only watch a real folder, so use a card reader or the camera maker's transfer program.
- Turn on **Include subfolders**. Cameras make a new folder every so many photos.
- RAW files (`.CR3`, `.NEF`, `.ARW`) are not read. Set the camera to RAW+JPEG or JPEG.
- Pull the card out and put it back: the list must come back without anything being sent twice.
- Compare one marker with a landmark you know. Note the distance error.

## 3. Sortie

Go only if both rehearsals passed. The photographer or observer runs this, never the pilot.

| Record | Value |
|---|---|
| WinTAK version, plugin version | |
| Camera, GPS source, transfer method | |
| Network link in the aircraft | |
| Auto-Send mode, and small copies on or off | |
| Photos taken / red (no GPS) / on the sender's map / on the command post's map / with a photo attached there | |
| Time from shutter to command post, for five photos | |
| Longest link outage, and what happened to photos taken during it | |

**Pass:** every photo with GPS is on both maps exactly once, and the five timings are written down.

## Known limits to watch for

- **The command post gets a small copy, not the full photo** (up to 640 pixels, about 40 KB of data each). ATAK shows it; CloudTAK shows only the marker. The README lists each app. Hand over the full photos after landing.
- **A missing photo is not a missing marker.** The marker goes first and the photo after it, so on a poor link you can get one without the other.
- **A photo counts as sent once WinTAK accepts it.** The plugin is not told whether it reached the server, so photos taken while the link was down may never arrive. Compare the two counts after landing. To send everything again, close WinTAK, delete `%APPDATA%\WinTAK\ImageFolderSync.sent` and start it again.
- Photos found while Auto-Send was **None** go out after the next WinTAK start if another mode is set by then.
