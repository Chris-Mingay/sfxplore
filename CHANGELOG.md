# Changelog

## Unreleased

## 0.3.5

- Retry transient failures when fetching Godot export templates, including timeouts on the initial archive size request. Interrupted downloads retry the affected byte range, and failed extractions preserve the previous template.

## 0.3.4

- Wait for the Sound Looper waveform to finish laying out before the CI smoke test clicks it.
- Retry transient Godot editor download failures and cache the archive only after the transfer succeeds.
- Print the packaged app's Godot log in CI when its smoke test fails.

## 0.3.3

- Show the Sound Looper playhead at the clicked frame immediately, even while the audio buffer is starting up.

## 0.3.2

- Fix a CI failure when FFmpeg decodes an exported OGG loop with trailing Vorbis padding. The test checks the exact duration stored in the file and verifies the audio across the full loop.

## 0.3.1

- Synchronize the Godot project and desktop export versions for the Sound Looper release.

## 0.3.0

- Create loops from library sounds in the Sound Looper. Preview from any point on the waveform and adjust the trim points, crossfade length, and easing during playback.
- Choose where the exported loop starts and save one full cycle as WAV or OGG.
- License SFXplore under MIT, copyright 2026 Chris Mingay, and include the license in desktop release packages and itch.io listing copy.

- Fix itch publishing access to tested draft-release assets by granting the production job the required GitHub contents permission.

## 0.2.5

- Package Windows releases as ZIP while retaining tar archives for Linux/Mac and supporting existing Windows tar releases in the publisher.

## 0.2.4

- Generate Intel and Apple Silicon export templates from the official universal macOS binaries.
- Preserve template bundle metadata and permissions while validating architecture slice bounds.
- Enable ETC2/ASTC texture imports required by the Apple Silicon export preset.
- Explicitly exit the headless editor after CI exports finish.

## 0.2.3

- Resolve macOS FFmpeg dependencies using Mach-O run paths, including transitive Homebrew WebP libraries.
- Handle loader-relative and executable-relative paths while keeping bundled libraries relocatable.
- Skip dylib identifiers during dependency traversal and retain collision checks and code signing.

## 0.2.2

- Normalize older FFmpeg's float WAV headers for Godot compatibility without changing audio samples.
- Allow bounded Vorbis decoder padding while verifying lossless WAV conversion of decoded audio.
- Resolve linked ancestors inside directory-link targets, including macOS temporary-directory aliases.
- Bundle Homebrew ffmpeg-full on macOS and check required audio encoders before packaging.
- Preserve FFmpeg diagnostics when export fails with a broken pipe.
- Upgrade GitHub Actions to Node.js 24 runtimes.

## 0.2.1

- Fix CI discovery of the official Linux Godot executable.
- Report missing or ambiguous editor binaries with useful diagnostics.
- Fix a variable shadowing the release packager after ZIP extraction and SDK staging.
- Select the Mac app executable explicitly for packaged smoke tests.

## 0.2.0

- Arrange multiple sound-effect clips on each mix track.
- Drag library sounds into existing tracks or the dashed new-track area.
- Edit clip pitch, volume, timing, and easing in a popup or using inline handles.
- Adjust overall track volume independently from clip volume and the mix master.
- Automatically trim overlapping clips, with atomic undo and drag cancellation.
- Preserve older saved mixes when loading the new clip-based format.
- Export compatible 32-bit float WAV audio and convert WAV/OGG sound copies.
- Add versioned packages, draft GitHub releases, and manual itch.io publishing.

## 0.1.0

- Initial sound-library browsing, tagging, preview, mixing, and desktop export.
