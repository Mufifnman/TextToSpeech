# TTS Companion (iOS)

Phone companion for the Text to Speech relay: lists notifications, reads them aloud, takes a spoken reply.
Requires Xcode 16+, iOS 17+. The Xcode project is generated from `project.yml` (not committed).

## Quick path: script + XcodeGen (your own iPhone)
1. `brew install xcodegen` (or put a release build on PATH).
2. Put your team id in `ios/local.xcconfig` (not committed): `DEVELOPMENT_TEAM = XXXXXXXXXX`.
3. `ios/scripts/build-and-test.sh` runs the simulator build and unit tests.
4. `ios/scripts/build-and-test.sh device` builds with automatic signing, installs and launches on a connected, unlocked, trusted iPhone.

## Signed builds: fastlane (repeatable, CI-friendly)
Modelled on AR-Visualizer's `build_development` lane. No secrets are stored in the repo.
1. `cd ios && bundle install && xcodegen generate`
2. Export `APPLE_TEAM_ID`, `MATCH_REPOSITORY` (org/repo of your private certs repo) and `MATCH_PASSWORD`; `IOS_BUNDLE_ID` is optional (default `com.luckyharp.ttscompanion`).
3. `bundle exec fastlane build_development` syncs development certs via match (registering new devices) and writes a signed `.ipa` to `ios/build/ipa`.
   `bundle exec fastlane sync_certificates` only refreshes certs and profiles.

Use the script for day-to-day device installs; use fastlane when you want match-managed signing or CI.
