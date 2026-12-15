# Reverie Android Companion (Experimental)

`android/` is an experimental native Android companion client (Kotlin + Jetpack Compose) designed to turn an Android phone or tablet into a wireless LAN secondary display for Reverie on macOS.

## Current status

- Implemented on both sides (WebSocket server in `app/Sources/Remote/` and Android client in `android/`) against [protocol.md](./protocol.md), with JVM/Compose unit tests.
- **Not yet verified on physical Android hardware**, and the macOS UI toggle for the LAN server is currently disabled in `app/Sources/Settings/SettingsStore.swift` (`remoteEnabled = false`).
- Kept in the repository so Android users or contributors interested in wireless secondary displays can pick it up, test on real devices, and continue development.

## Build & test (Android)

Requires JDK 21 and the Android SDK (`compileSdk 37`, `targetSdk 36`):

```bash
cd android
./gradlew assembleDebug
./gradlew testDebugUnitTest
```

For the wire protocol, pairing flow, and message schemas, see [protocol.md](./protocol.md) and the sample payloads in [samples/](./samples/).
