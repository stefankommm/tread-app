#!/bin/sh
# Turns AppIcon.svg into AppIcon.icns with macOS's own tools: Quick Look renders the SVG, sips scales it, iconutil
# packs the sizes. Run it after changing the SVG; publish.sh uses the .icns that is checked in.
set -eu
cd "$(dirname "$0")"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
qlmanage -t -s 1024 -o "$work" AppIcon.svg >/dev/null
set_dir="$work/AppIcon.iconset"
mkdir "$set_dir"
for size in 16 32 128 256 512; do
  sips -z $size $size "$work/AppIcon.svg.png" --out "$set_dir/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) "$work/AppIcon.svg.png" --out "$set_dir/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$set_dir" -o AppIcon.icns
echo "$(pwd)/AppIcon.icns"
