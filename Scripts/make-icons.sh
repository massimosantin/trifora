#!/bin/bash
# Draws Trifora's icon for the three systems from Packaging/AppIcon.svg:
# AppIcon.icns (macOS), AppIcon.ico (Windows), AppIcon.png (Linux).
# Needs rsvg-convert (brew install librsvg) and macOS's iconutil. The
# results are kept in the repository: run it only after changing the SVG.
set -euo pipefail
cd "$(dirname "$0")/../Packaging"

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
mkdir "$work/AppIcon.iconset"
for size in 16 32 128 256 512; do
    rsvg-convert -w $size -h $size AppIcon.svg -o "$work/AppIcon.iconset/icon_${size}x${size}.png"
    rsvg-convert -w $((size * 2)) -h $((size * 2)) AppIcon.svg -o "$work/AppIcon.iconset/icon_${size}x${size}@2x.png"
done
iconutil -c icns "$work/AppIcon.iconset" -o AppIcon.icns
cp "$work/AppIcon.iconset/icon_256x256@2x.png" AppIcon.png

# An .ico holding PNG images, as Windows Vista and later read them.
for size in 16 24 32 48 64 256; do
    rsvg-convert -w $size -h $size AppIcon.svg -o "$work/ico-$size.png"
done
python3 - "$work" <<'PY'
import struct, sys
work = sys.argv[1]
sizes = [16, 24, 32, 48, 64, 256]
images = [open(f"{work}/ico-{s}.png", "rb").read() for s in sizes]
header = struct.pack("<HHH", 0, 1, len(images))
offset = 6 + 16 * len(images)
entries = b""
for size, data in zip(sizes, images):
    entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset)
    offset += len(data)
open("AppIcon.ico", "wb").write(header + entries + b"".join(images))
PY
echo "Made AppIcon.icns, AppIcon.ico and AppIcon.png in Packaging/."
