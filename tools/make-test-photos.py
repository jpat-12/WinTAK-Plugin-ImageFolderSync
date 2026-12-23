"""
Writes made-up geotagged photos into a folder the way a camera would, to rehearse a sortie
at a desk. Python 3 only, nothing to install. The pictures are a plain colour and the
positions are invented.

  python tools/make-test-photos.py C:\\test-photos
  python tools/make-test-photos.py C:\\test-photos --count 200 --interval 0      (a burst)
  python tools/make-test-photos.py C:\\test-photos --slow 5                      (slow copy)

Photos go in DCIM\\100TEST, then 101TEST and so on (--per-folder in each), like a card.
"""
import argparse
import base64
import datetime
import math
import struct
import time
from pathlib import Path

# A 160x120 plain-colour JPEG.
JPEG = base64.b64decode(
    "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDABsSFBcUERsXFhceHBsgKEIrKCUlKFE6PTBCYFVlZF9VXVtqeJmBanGQ"
    "c1tdhbWGkJ6jq62rZ4C8ybqmx5moq6T/2wBDARweHigjKE4rK06kbl1upKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSk"
    "pKSkpKSkpKSkpKSkpKSkpKSkpKSkpKSkpKT/wAARCAB4AKADASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAA"
    "AAP/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAFQEBAQAAAAAAAAAAAAAAAAAAAAP/xAAUEQEAAAAAAAAAAAAAAAAA"
    "AAAA/9oADAMBAAIRAxEAPwCYCyQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
    "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
    "AAAAAAAAD//Z"
)


def dms(value: float) -> bytes:
    """Degrees, minutes, seconds as three EXIF rationals."""
    value = abs(value)
    deg = int(value)
    minutes = int((value - deg) * 60)
    seconds = (value - deg - minutes / 60) * 3600
    return struct.pack("<6I", deg, 1, minutes, 1, round(seconds * 10000), 10000)


def ifd(entries, offset: int) -> bytes:
    """One little-endian TIFF directory; values over 4 bytes follow it."""
    out = struct.pack("<H", len(entries))
    data = b""
    data_at = offset + 2 + 12 * len(entries) + 4
    for tag, kind, count, value in entries:
        if len(value) <= 4:
            field = value.ljust(4, b"\0")
        else:
            field = struct.pack("<I", data_at + len(data))
            data += value + b"\0" * (len(value) % 2)
        out += struct.pack("<HHI", tag, kind, count) + field
    return out + b"\0\0\0\0" + data


def exif(lat: float, lon: float, alt: float, taken: datetime.datetime) -> bytes:
    stamp = taken.strftime("%Y:%m:%d %H:%M:%S").encode() + b"\0"
    gps_at = 8 + 2 + 12 * 2 + 4
    gps = ifd([
        (0, 1, 4, bytes([2, 3, 0, 0])),
        (1, 2, 2, b"N\0" if lat >= 0 else b"S\0"),
        (2, 5, 3, dms(lat)),
        (3, 2, 2, b"E\0" if lon >= 0 else b"W\0"),
        (4, 5, 3, dms(lon)),
        (5, 1, 1, b"\0"),
        (6, 5, 1, struct.pack("<2I", round(alt * 100), 100)),
    ], gps_at)
    exif_at = gps_at + len(gps)
    exif_dir = ifd([(0x9003, 2, 20, stamp), (0x9011, 2, 7, b"+00:00\0")], exif_at)
    root = ifd([(0x8769, 4, 1, struct.pack("<I", exif_at)),
                (0x8825, 4, 1, struct.pack("<I", gps_at))], 8)
    return b"II*\0" + struct.pack("<I", 8) + root + gps + exif_dir


def photo(lat: float, lon: float, alt: float, number: int, pad: int) -> bytes:
    block = b"Exif\0\0" + exif(lat, lon, alt, datetime.datetime.now(datetime.timezone.utc))
    app1 = b"\xff\xe1" + struct.pack(">H", len(block) + 2) + block
    # A numbered comment makes every file unique, so the plugin does not take it for a repeat.
    note = f"test photo {number} {time.time_ns()}".encode()
    comment = b"\xff\xfe" + struct.pack(">H", len(note) + 2) + note
    return JPEG[:2] + app1 + comment + JPEG[2:] + b"\0" * pad


def main() -> None:
    ap = argparse.ArgumentParser(description="Write made-up geotagged photos like a camera would.")
    ap.add_argument("folder", type=Path)
    ap.add_argument("--count", type=int, default=20)
    ap.add_argument("--interval", type=float, default=2.0, help="seconds between photos")
    ap.add_argument("--slow", type=float, default=0.0, help="seconds taken to write each photo")
    ap.add_argument("--per-folder", type=int, default=10)
    ap.add_argument("--size-kb", type=int, default=64, help="pad each file to about this size")
    ap.add_argument("--no-gps-every", type=int, default=0, help="leave the GPS out of every Nth photo")
    ap.add_argument("--lat", type=float, default=39.5)
    ap.add_argument("--lon", type=float, default=-86.2)
    args = ap.parse_args()

    for i in range(args.count):
        folder = args.folder / "DCIM" / f"{100 + i // args.per_folder}TEST"
        folder.mkdir(parents=True, exist_ok=True)
        angle = i * 0.35   # a widening orbit
        radius = 0.004 + i * 0.0002
        lat = args.lat + radius * math.sin(angle)
        lon = args.lon + radius * math.cos(angle)
        if args.no_gps_every and (i + 1) % args.no_gps_every == 0:
            data = JPEG + f"no gps {i} {time.time_ns()}".encode()
        else:
            data = photo(lat, lon, 450.0, i, max(0, args.size_kb * 1024 - len(JPEG)))

        path = folder / f"TEST{i + 1:04d}.JPG"
        with path.open("wb") as f:
            if args.slow > 0:
                step = max(1, len(data) // 10)
                for at in range(0, len(data), step):
                    f.write(data[at:at + step])
                    f.flush()
                    time.sleep(args.slow / 10)
            else:
                f.write(data)
        print(path)
        time.sleep(args.interval)


if __name__ == "__main__":
    main()
