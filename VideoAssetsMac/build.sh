#!/bin/bash
# Builds VideoAssets.app from this Swift package.
# No Xcode project, no dependencies, no signing identity, no network.
#
#   bash build.sh              -> builds build/VideoAssets.app and opens it
#   bash build.sh --no-open    -> builds only
#
set -euo pipefail

DIR="$(cd "$(dirname "$0")" && pwd)"
NAME="VideoAssets"
VERSION="0.1.0"
BUILD="$DIR/build"
APP="$BUILD/$NAME.app"

echo "== swift build (release)"
swift build -c release --package-path "$DIR"
BIN="$(swift build -c release --package-path "$DIR" --show-bin-path)/$NAME"

if [ ! -f "$BIN" ]; then
  echo "!! no binary at $BIN"
  exit 1
fi

echo "== assemble $APP"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/$NAME"
if [ -f "$DIR/icon.icns" ]; then
  cp "$DIR/icon.icns" "$APP/Contents/Resources/icon.icns"
fi

cat > "$APP/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>Video Assets</string>
  <key>CFBundleDisplayName</key><string>Video Assets</string>
  <key>CFBundleIdentifier</key><string>com.magdy.videoassets</string>
  <key>CFBundleExecutable</key><string>$NAME</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleIconFile</key><string>icon.icns</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>1</string>
  <key>LSMinimumSystemVersion</key><string>13.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSDesktopFolderUsageDescription</key><string>Video Assets reads the project folder you choose.</string>
  <key>NSDocumentsFolderUsageDescription</key><string>Video Assets reads the project folder you choose.</string>
  <key>NSDownloadsFolderUsageDescription</key><string>Video Assets reads the project folder you choose.</string>
  <key>NSRemovableVolumesUsageDescription</key><string>Video Assets reads the project folder you choose.</string>
</dict>
</plist>
PLIST

# Ad-hoc signature: enough for a local build to open without complaint.
codesign --force --deep --sign - "$APP" 2>/dev/null || true

echo "== built: $APP"

if [ "${1:-}" != "--no-open" ]; then
  open "$APP"
fi
