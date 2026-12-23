#!/bin/sh
# Builds the Mac app into dist/:
#   ./publish.sh       dist/Tread.app        self-contained, one program file inside: nothing to install on the Mac it runs on
#                      dist/Tread-mac.zip    the same, to hand over
#   ./publish.sh dmg   those, and what a release offers:
#                      dist/Tread.dmg        the disk image: drag Tread onto Applications
#                      dist/Tread.pkg        the installer: puts Tread in Applications by itself
# Needs a Mac with Apple Silicon, the .NET 10 SDK and pnpm: the .app is put together and signed with macOS's own tools.
# The disk image also needs python3 (dmgbuild, installed into a folder of its own under dist/).
set -eu
cd "$(dirname "$0")"
case "${1:-}" in ""|dmg) ;; *) echo "usage: ./publish.sh [dmg]" >&2; exit 2 ;; esac

(cd web && pnpm install --frozen-lockfile && pnpm build)

# Only what this script makes is replaced.
app="dist/Tread.app"
rm -rf "$app" dist/Tread-mac.zip dist/Tread.dmg dist/Tread.pkg dist/mac-build dist/pkg-build
dotnet publish src/Tread.App -c Release -r osx-arm64 --self-contained \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -p:PublishDocumentationFiles=false \
  -o dist/mac-build --nologo -v quiet

mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
mv dist/mac-build/* "$app/Contents/MacOS/"
rmdir dist/mac-build
cp assets/AppIcon.icns "$app/Contents/Resources/AppIcon.icns"
cp LICENSE THIRD-PARTY-NOTICES.md "$app/Contents/Resources/"
# The version is the solution's (Directory.Build.props); the build number tells two builds of it apart.
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -n 1)
build=$(date +%Y%m%d%H%M)
cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Tread</string>
  <key>CFBundleDisplayName</key><string>Tread</string>
  <key>CFBundleIdentifier</key><string>app.tread.desktop</string>
  <key>CFBundleExecutable</key><string>Tread</string>
  <key>CFBundleIconFile</key><string>AppIcon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
  <key>CFBundleShortVersionString</key><string>${version:-0.1.0}</string>
  <key>CFBundleVersion</key><string>${build}</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.healthcare-fitness</string>
  <key>NSHighResolutionCapable</key><true/>
  <!-- A Dock icon while the window is open; the app hides it itself when only the menu bar item is left. -->
  <key>LSUIElement</key><false/>
  <key>NSBluetoothAlwaysUsageDescription</key><string>Tread connects to your treadmill over Bluetooth to control the belt and record your walks.</string>
  <!-- The window and the menu bar view load the app's own page over plain http from 127.0.0.1. -->
  <key>NSAppTransportSecurity</key><dict><key>NSAllowsLocalNetworking</key><true/></dict>
  <!-- No NSMicrophoneUsageDescription on purpose: Tread never records sound. "Quiet in calls" only asks CoreAudio
       whether some other program uses a microphone, which needs no permission. -->
</dict>
</plist>
PLIST
# Not signed with a developer certificate: a downloaded copy has to be allowed once (README.md, Install). The Bluetooth
# permission belongs to this signature, so macOS asks again after each new build.
codesign --force --deep --sign - "$app"

# ditto keeps what a plain zip loses: the program's right to run and the signature.
ditto -c -k --keepParent "$app" dist/Tread-mac.zip

if [ "${1:-}" = dmg ]; then
  # dmgbuild writes the window's layout straight into the image; scripting Finder would need a desktop, which a build
  # server does not have.
  [ -x dist/dmg-venv/bin/dmgbuild ] || {
    python3 -m venv dist/dmg-venv
    dist/dmg-venv/bin/pip install --quiet --disable-pip-version-check dmgbuild==2.0.0
  }
  dist/dmg-venv/bin/dmgbuild -s assets/dmg-settings.py -D app="$app" -D icon=assets/AppIcon.icns Tread dist/Tread.dmg >/dev/null

  # Not relocatable: the installer would otherwise replace whichever copy of Tread it finds on the Mac (the one in
  # dist/, say) instead of putting one in Applications.
  mkdir -p dist/pkg-build/root
  ditto "$app" dist/pkg-build/root/Tread.app
  pkgbuild --quiet --analyze --root dist/pkg-build/root dist/pkg-build/components.plist
  plutil -replace 0.BundleIsRelocatable -bool NO dist/pkg-build/components.plist
  pkgbuild --quiet --root dist/pkg-build/root --component-plist dist/pkg-build/components.plist --install-location /Applications \
    --identifier app.tread.desktop.pkg --version "${version:-0.1.0}" dist/pkg-build/Tread-app.pkg
  # What it refuses to install on: an Intel Mac, and a macOS older than the app's.
  cat > dist/pkg-build/requirements.plist <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>arch</key><array><string>arm64</string></array>
  <key>os</key><array><string>14.0</string></array>
</dict>
</plist>
PLIST
  productbuild --quiet --product dist/pkg-build/requirements.plist --package dist/pkg-build/Tread-app.pkg dist/Tread.pkg
  rm -rf dist/pkg-build
fi

echo
ls -lh "$app/Contents/MacOS" dist/Tread*.*
