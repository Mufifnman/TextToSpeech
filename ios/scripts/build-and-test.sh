#!/usr/bin/env bash
# Build and test the iOS companion on a Mac (no XcodeGen needed; the Xcode project is checked in). Usage:
#   ios/scripts/build-and-test.sh            # simulator build + unit tests
#   DEVELOPER_DIR=/path/to/Xcode.app/Contents/Developer ios/scripts/build-and-test.sh device   # pick an Xcode without xcode-select
#   ios/scripts/build-and-test.sh device     # build, install and launch on a connected iPhone (needs DEVELOPMENT_TEAM in ios/local.xcconfig)
set -euo pipefail
cd "$(dirname "$0")/.."
BUILD_NUMBER=$(date +%y%m%d.%H%M)   # unique per build, shown in Settings > About so you can tell which build is installed
[ -f local.xcconfig ] || { echo "// DEVELOPMENT_TEAM = XXXXXXXXXX" > local.xcconfig; echo "Created ios/local.xcconfig (set your team id for device builds)."; }
if [ "${1:-}" = "device" ]; then
  xcodebuild -project TTSCompanion.xcodeproj -scheme TTSCompanion -destination 'generic/platform=iOS' -derivedDataPath build -allowProvisioningUpdates CURRENT_PROJECT_VERSION="$BUILD_NUMBER" build
  APP=build/Build/Products/Debug-iphoneos/TTSCompanion.app
  DEV=$(xcrun devicectl list devices 2>/dev/null | grep -v -i simulat | grep -E 'connected|available' | grep -oE '[0-9A-F]{8}-[0-9A-F]{16}|[0-9A-F]{8}-([0-9A-F]{4}-){3}[0-9A-F]{12}' | head -1)
  [ -n "$DEV" ] || { echo "No connected iPhone found (unlock it, trust this Mac)."; exit 1; }
  xcrun devicectl device install app --device "$DEV" "$APP"
  xcrun devicectl device process launch --device "$DEV" com.luckyharp.ttscompanion
else
  SIM=$(xcrun simctl list devices available | grep -E 'iPhone [0-9]' | tail -1 | grep -oE '[0-9A-F]{8}-([0-9A-F]{4}-){3}[0-9A-F]{12}')
  [ -n "$SIM" ] || { echo "No iPhone simulator available."; exit 1; }
  xcodebuild -project TTSCompanion.xcodeproj -scheme TTSCompanion -destination "platform=iOS Simulator,id=$SIM" -derivedDataPath build CURRENT_PROJECT_VERSION="$BUILD_NUMBER" test
fi
