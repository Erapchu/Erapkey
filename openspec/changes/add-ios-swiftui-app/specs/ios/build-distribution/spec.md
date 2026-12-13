# Spec Delta

## Purpose

Defines how the iPhone app is built, checked and delivered when development happens without a Mac. Hosted CI is the only build machine and simulator screenshots are the visual feedback loop. GitHub Releases carry the `.ipa` for manual installation.

## ADDED Requirements

### Requirement: CI builds the app on every relevant push
A CI job on a hosted macOS runner SHALL build Core as a NativeAOT iOS library and the SwiftUI app on every push that touches the iOS app, the bridge or Core. A failing build MUST fail the job.

#### Scenario: Core change
- **WHEN** a commit changes a file under Erapkey.Core
- **THEN** the iOS build job runs and reports success or failure on that commit

### Requirement: Bridge contract is tested without a simulator
The bridge commands SHALL be covered by automated tests that run as ordinary .NET tests on any OS. The tests cover unlock, list, edit, trash, groups, merge and lock against temporary vault files.

#### Scenario: Contract test on Windows
- **WHEN** the developer runs the test suite on the Windows machine
- **THEN** the bridge command tests run and pass without Xcode or a simulator

### Requirement: Simulator screenshots of the real app
The CI job SHALL install the built app in an iPhone Simulator and capture screenshots of the main screens in light and dark appearance: unlock, list, details, edit, trash, sync settings and settings. The app's own Core opens a synthetic vault for this, and the screenshots SHALL be published as a job artifact.

#### Scenario: Screenshots available
- **WHEN** the iOS job finishes successfully
- **THEN** a downloadable artifact holds one PNG per listed screen and appearance

#### Scenario: Screen fails to load
- **WHEN** a screen does not reach its ready state within the time limit
- **THEN** the job fails and the artifact holds the app's log output for that screen

### Requirement: Synthetic data only in test builds
Screenshot fixtures and capture hooks SHALL exist only in simulator test builds. Device builds and release `.ipa` files MUST NOT contain them.

#### Scenario: Release build inspection
- **WHEN** the exported symbols of the bridge in a release `.ipa` are listed
- **THEN** no fixture or capture entry point is present

### Requirement: Release `.ipa` on GitHub
A release workflow SHALL build a device `.ipa` and attach it to a GitHub Release. Its version SHALL come from the release tag and its build number SHALL increase with each build.

#### Scenario: Tagged release
- **WHEN** the owner pushes a release tag for the iPhone app
- **THEN** a GitHub Release with that tag has an `.ipa` asset whose version matches the tag

### Requirement: Installable without a Mac
The released `.ipa` SHALL be installable on the owner's iPhone from a Windows machine. Without signing secrets in CI it is an unsigned `.ipa` that a re-signing installer signs with the owner's Apple ID. With signing secrets configured, CI SHALL sign it for the owner's registered device.

#### Scenario: Unsigned release
- **WHEN** no signing secrets are configured and the owner installs the `.ipa` with a re-signing tool and their Apple ID
- **THEN** the app installs and runs on the iPhone

#### Scenario: Signed release
- **WHEN** a signing certificate and a provisioning profile for the owner's device are configured as CI secrets
- **THEN** the release `.ipa` is signed in CI and installs on that device without re-signing

### Requirement: Secrets stay out of the repository
OAuth client identifiers, signing certificates and provisioning profiles SHALL come from CI secrets at build time. They MUST NOT be committed. A build without them SHALL still succeed with cloud sync shown as unavailable.

#### Scenario: Fork build
- **WHEN** the workflow runs without the OAuth secrets
- **THEN** the app builds, and its sync settings say that cloud sync is not configured in this build
