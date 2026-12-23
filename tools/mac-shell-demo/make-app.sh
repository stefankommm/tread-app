#!/bin/sh
# Publishes the demo the way the product will ship (self-contained single file) and wraps it in an ad-hoc signed
# .app, for what needs a bundle: launch at login (SMAppService) and the app's own Bluetooth grant. $1 = output folder.
set -eu
here="$(cd "$(dirname "$0")" && pwd)"
out="${1:?output folder}"
app="$out/TreadShellDemo.app"
rm -rf "$app" "$out/publish"
dotnet publish "$here/MacShellDemo.csproj" -c Release -r osx-arm64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none \
  -o "$out/publish" --nologo -v quiet
mkdir -p "$app/Contents/MacOS"
mv "$out/publish/MacShellDemo" "$app/Contents/MacOS/"
rm -rf "$out/publish"
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>TreadShellDemo</string>
  <key>CFBundleIdentifier</key><string>local.tread.shell-demo</string>
  <key>CFBundleExecutable</key><string>MacShellDemo</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>0.1.0</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>LSUIElement</key><true/>
  <key>NSBluetoothAlwaysUsageDescription</key><string>Tread connects to your walking pad.</string>
</dict>
</plist>
PLIST
codesign --force --deep --sign - "$app"
echo "$app"
