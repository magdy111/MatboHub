#!/bin/bash
# Builds MatboHub.app from this Swift package. No Xcode project, no code signing identity,
# no paid Apple account, no network.
#
#   bash build.sh            -> builds build/MatboHub.app
#   bash build.sh --open     -> builds and opens it
#   bash build.sh --install  -> builds, copies to /Applications, opens
#   bash build.sh --dist     -> builds, then leaves three files in ../dist:
#                                 MatboHub-<version>-mac.dmg   (drag to Applications)
#                                 MatboHub-<version>-mac.pkg   (Installer, one step)
#                                 MatboHub-<version>-mac.zip   (what the Hub downloads for updates)
#                               ready to upload as GitHub Release assets.
set -euo pipefail

DIR="$(cd "$(dirname "$0")" && pwd)"
# The shared UI sits at the repository root once the two shells live in one tree, and in
# mac/ui in a Mac-only checkout. Both are the same folder; take whichever is there.
UI_DIR="$DIR/../ui"
[ -d "$UI_DIR" ] || UI_DIR="$DIR/ui"
# mac/VERSION is the one the workflow writes and the one this build stamps; the root VERSION
# is still read when a checkout keeps it there.
VERSION="$(tr -d '[:space:]' < "$DIR/VERSION" 2>/dev/null || true)"
if [ -z "$VERSION" ]; then
  VERSION="$(tr -d '[:space:]' < "$DIR/../VERSION" 2>/dev/null || true)"
fi
[ -n "$VERSION" ] || VERSION="0.0.0"
NAME="MatboHub"
BUILD="$DIR/build"
APP="$BUILD/$NAME.app"
LOG="$BUILD/build-log.txt"
mkdir -p "$BUILD"

# The report key comes from the environment, never from this repository, which is public.
# The file it lives in ships empty; this puts the key in for the length of one build and puts
# the empty one back afterwards. With no key the build still works: the app logs and keeps a
# copy of a report on disk, and only the upload is skipped.
KEY_FILE="$DIR/Sources/MatboHub/ReportKey.swift"
KEY_BACKUP="$(mktemp)"
cp "$KEY_FILE" "$KEY_BACKUP"

# The commit this build came from, for the About panel. Same rule as the key: the file ships
# empty, and the value only lives for the length of one build.
STAMP_FILE="$DIR/Sources/MatboHub/BuildStamp.swift"
STAMP_BACKUP="$(mktemp)"
cp "$STAMP_FILE" "$STAMP_BACKUP"
COMMIT="$(git -C "$DIR" rev-parse --short HEAD 2>/dev/null || true)"
printf 'import Foundation\n\nenum BuildStamp {\n    static let commit = "%s"\n}\n' "$COMMIT" > "$STAMP_FILE"
echo "== build stamp: ${COMMIT:-none, there is no git checkout here}"

restore_key() {
  cp "$KEY_BACKUP" "$KEY_FILE"; rm -f "$KEY_BACKUP"
  cp "$STAMP_BACKUP" "$STAMP_FILE"; rm -f "$STAMP_BACKUP"
}
trap restore_key EXIT
if [ -n "${MATBOHUB_REPORT_KEY:-}" ]; then
  printf 'import Foundation\n\nenum ReportKey {\n    static let value = "%s"\n}\n' "$MATBOHUB_REPORT_KEY" > "$KEY_FILE"
  echo "== report key: present for this build (kept out of the repository)"
else
  echo "== report key: none in the environment, reports stay on disk and are not uploaded"
fi

echo "== 1/6 Checking for Swift"
if ! command -v swift >/dev/null 2>&1; then
  echo "Swift was not found. Install Apple's Command Line Tools (xcode-select --install) and run again."
  exit 1
fi
swift --version | head -2

echo "== 2/6 Compiling (first build takes a minute or two)"
# One binary for both kinds of Mac. His is an Intel Hackintosh, and an arm64-only build is
# refused there with "not supported on this type of Mac", so both slices are built and the
# build fails loudly if the result is not universal.
ARCHS="--arch arm64 --arch x86_64"
swift build -c release $ARCHS --package-path "$DIR" 2>&1 | tee "$LOG"
BIN="$(swift build -c release $ARCHS --package-path "$DIR" --show-bin-path)/$NAME"
if [ ! -f "$BIN" ]; then echo "The build produced no binary. See $LOG"; exit 1; fi
if command -v lipo >/dev/null 2>&1; then
  echo "   architectures: $(lipo -archs "$BIN")"
  case "$(lipo -archs "$BIN")" in
    *x86_64*arm64*|*arm64*x86_64*) ;;
    *) echo "The binary is not universal, so an Intel Mac cannot open it."; exit 1 ;;
  esac
fi

echo "== 3/6 Assembling the app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
cp "$BIN" "$APP/Contents/MacOS/$NAME"
chmod +x "$APP/Contents/MacOS/$NAME"
cp "$DIR/Packaging/Info.plist" "$APP/Contents/Info.plist"
# The version in the bundle comes from ../VERSION, so the build, the file names and the
# release tag always agree.
/usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $VERSION" "$APP/Contents/Info.plist" 2>/dev/null \
  || echo "   (could not stamp the version into Info.plist)"
/usr/libexec/PlistBuddy -c "Set :CFBundleVersion $(printf '%s' "$VERSION" | tr -cd '0-9')" "$APP/Contents/Info.plist" 2>/dev/null || true
cp "$DIR/Resources/catalog.json" "$APP/Contents/Resources/catalog.json"
printf 'APPL????' > "$APP/Contents/PkgInfo"

echo "== 4/6 Copying the shared UI (the same folder the Windows shell uses)"
if [ ! -d "$UI_DIR" ]; then echo "The ui folder is missing next to mac/. Both shells need it."; exit 1; fi
rm -rf "$APP/Contents/Resources/ui"
cp -R "$UI_DIR" "$APP/Contents/Resources/ui"

echo "== 5/6 Icon and signature"
ICON="$UI_DIR/img/matbohub-256.png"
if [ -f "$ICON" ] && command -v sips >/dev/null 2>&1 && command -v iconutil >/dev/null 2>&1; then
  SET="$BUILD/AppIcon.iconset"; rm -rf "$SET"; mkdir -p "$SET"
  for s in 16 32 128 256 512; do
    sips -z $s $s "$ICON" --out "$SET/icon_${s}x${s}.png" >/dev/null
    d=$((s*2)); sips -z $d $d "$ICON" --out "$SET/icon_${s}x${s}@2x.png" >/dev/null
  done
  iconutil -c icns "$SET" -o "$APP/Contents/Resources/AppIcon.icns" >/dev/null 2>&1 || echo "   (icon skipped)"
fi
# Ad-hoc signing: free, no account, and it keeps macOS from complaining about a broken
# signature after the app is copied. It is not notarization.
codesign --force --deep --sign - "$APP" >/dev/null 2>&1 || echo "   (ad-hoc signing skipped)"
codesign --verify --deep --strict "$APP" >/dev/null 2>&1 && echo "   signed ad-hoc, verified"

echo "== 6/6 Done"
echo "   $APP  (version $VERSION)"
du -sh "$APP" | awk '{print "   size: "$1}'

if [ "${1:-}" = "--dist" ]; then
  DIST="$DIR/../dist"
  BASE="MatboHub-$VERSION-mac"
  rm -rf "$DIST"; mkdir -p "$DIST"

  echo "== dist 1/3 packing the zip (this is what the Hub downloads for its own updates)"
  ditto -c -k --sequesterRsrc --keepParent "$APP" "$DIST/$BASE.zip"

  echo "== dist 2/3 building the disk image"
  STAGE="$BUILD/dmg-stage"
  rm -rf "$STAGE"; mkdir -p "$STAGE"
  cp -R "$APP" "$STAGE/MatboHub.app"
  ln -s /Applications "$STAGE/Applications"
  {
    echo "MatboHub $VERSION"
    echo
    echo "1. Drag MatboHub onto the Applications folder next to this file."
    echo "2. The first time you open it: right-click MatboHub, choose Open, then Open again."
    echo
    echo "It is not signed with a paid Apple account, so macOS asks once. After that it opens"
    echo "normally, and updates arrive inside the Hub."
  } > "$STAGE/READ ME FIRST.txt"
  hdiutil create -volname "MatboHub $VERSION" -srcfolder "$STAGE" -ov -format UDZO \
    "$DIST/$BASE.dmg" >/dev/null
  rm -rf "$STAGE"

  echo "== dist 3/3 building the installer package"
  PKGROOT="$BUILD/pkg-root"
  rm -rf "$PKGROOT"; mkdir -p "$PKGROOT/Applications"
  cp -R "$APP" "$PKGROOT/Applications/MatboHub.app"
  pkgbuild --root "$PKGROOT" --install-location / \
    --identifier com.magdy.matbohub --version "$VERSION" \
    "$DIST/$BASE.pkg" >/dev/null
  rm -rf "$PKGROOT"

  echo
  echo "   ready in $DIST"
  for f in "$DIST/$BASE.dmg" "$DIST/$BASE.pkg" "$DIST/$BASE.zip"; do
    [ -f "$f" ] || continue
    printf "   %-26s %s\n" "$(basename "$f")" "$(du -h "$f" | cut -f1)"
    shasum -a 256 "$f" | awk '{print "     sha256 " $1}'
  done
  echo
  echo "   UNSIGNED: no paid Apple account, so the first open is right-click then Open."
  echo "   That one line belongs in the release notes."
  case "$VERSION" in
    *-*)
      echo "   THIS IS A PRERELEASE ($VERSION)."
      echo "   Upload it with --prerelease and never write this version into catalog.json."
      ;;
    *)
      echo "   release tag: matbo-hub-v$VERSION"
      echo "   gh release create matbo-hub-v$VERSION \\"
      echo "     \"$DIST/$BASE.dmg\" \"$DIST/$BASE.pkg\" \"$DIST/$BASE.zip\" \\"
      echo "     --title \"MatboHub $VERSION\" --notes \"First open: right-click MatboHub, then Open.\""
      ;;
  esac
fi

if [ "${1:-}" = "--install" ]; then
  # The old bundle is never deleted: it is moved into the Hub's own folder first, the same
  # way the Hub's own installer does it, so a bad build can always be swapped back.
  TARGET="/Applications/$NAME.app"
  [ -w /Applications ] || { TARGET="$HOME/Applications/$NAME.app"; mkdir -p "$HOME/Applications"; }
  if [ -d "$TARGET" ]; then
    KEEP="$HOME/Library/Application Support/MatboHub/Replaced Apps"
    mkdir -p "$KEEP"
    OLD="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$TARGET/Contents/Info.plist" 2>/dev/null || echo unknown)"
    mv "$TARGET" "$KEEP/$NAME-$OLD-$(date +%s).app" && echo "   previous $NAME $OLD kept in $KEEP"
  fi
  echo "   copying to $TARGET"
  cp -R "$APP" "$TARGET"
  open "$TARGET"
elif [ "${1:-}" = "--open" ]; then
  open "$APP"
fi
