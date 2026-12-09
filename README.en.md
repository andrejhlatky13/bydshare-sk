<div align="center">

<img src="assets/brand/logo-wordmark.svg" alt="BydShare - بث الشاشة" width="440">

# BydShare

**Mirror your Android phone to a BYD DiLink (or any Android / browser) car screen over the phone's hotspot, with touch control and audio.**

[![CI](https://github.com/Ahmadjarad47/bydShare/actions/workflows/ci.yml/badge.svg)](https://github.com/Ahmadjarad47/bydShare/actions/workflows/ci.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg)](https://dotnet.microsoft.com/)
[![Angular 22](https://img.shields.io/badge/Angular-22-DD0031.svg)](https://angular.dev/)
[![Platform: Android](https://img.shields.io/badge/platform-Android-3DDC84.svg)](https://developer.android.com/)
![Status: early release](https://img.shields.io/badge/status-early%20release-orange.svg)

[العربية](README.ar.md) · [User manual](docs/USER_MANUAL.md) · [دليل المستخدم](docs/USER_MANUAL.ar.md) · [Changelog](CHANGELOG.md) · [Contributing](CONTRIBUTING.md)

</div>

> **Early release (v0.1.0): feedback welcome.** All 720 automated tests pass and the phone app plus both web receivers were tested on a real phone (Xiaomi, Android 16): about 30 fps with motion, ~50 ms of playback buffer, two-screen takeover without dropouts. The native screen app has **not yet been validated on a real car head unit**. Expect rough edges and please [report what you find](https://github.com/Ahmadjarad47/bydShare/issues/new/choose).

## Why

The browser on many car head units is slow, so browser-only screen sharing inherits the same problem. BydShare is built around **native hardware video codecs on both sides** (the same idea as scrcpy) and a small purpose-built protocol over a direct hotspot link, with a **web receiver as a fallback** for screens that refuse to install an APK.

Everything runs **locally between your two devices**: no internet, no cloud, no accounts, no telemetry.

## Features

| | |
|---|---|
| **Screen mirroring** | H.264 / HEVC from `MediaProjection` through a hardware `MediaCodec` encoder; hardware decoder on the receiver |
| **Touch control** | Tap, long-press, drag and best-effort pinch from the car screen, injected on the phone through an accessibility service |
| **Audio** | `AudioPlaybackCapture` to a low-latency `AudioTrack` / Web Audio (navigation prompts cannot be captured by Android) |
| **Auto-connect** | Wi-Fi gateway first, then NSD (`_bydshare._tcp`), then last used address; reconnects forever with capped backoff; optional start at boot |
| **Adaptive bitrate & resolution** | AIMD controller (2-20 Mbps) with Auto / High / Balanced / Saver presets; resolution Auto / 720p / 1080p / Native chosen on the receiver |
| **Rotation & display modes** | Re-configures on rotation; Fit / Fill / Stretch with correct touch mapping |
| **Car controls** | Back / Home / Recents, volume, text input, quick-launch dock (Maps, Waze, YouTube, Spotify, Phone) |
| **Web receiver** | Angular Material app served by the phone itself (HTTP 27184, HTTPS 27185): WebCodecs with an MSE fallback, plus a lightweight ES5 page (`/legacy/`) that old car browsers are sent to automatically |
| **Reliability** | "Newest connection wins", handshake and idle timeouts, dead-link detection, key-frame recovery, encoder fallbacks |
| **Diagnostics** | Stats overlay: resolution, fps, Mbps, RTT, decode time, dropped frames, audio buffer |
| **Bilingual UI** | Arabic-first (RTL) interfaces with light/dark themes; English and Arabic documentation |

## How it works

```mermaid
flowchart LR
  subgraph Phone["Android phone: BydShare Phone"]
    MP["MediaProjection + VirtualDisplay"] --> ENC["MediaCodec encoder (H.264 / HEVC)"]
    AC["AudioPlaybackCapture"] --> SESS
    ENC --> SESS["Session + packet writer"]
    ACC["Accessibility service: touch, keys, text"]
    NSD["NSD advert + listener"]
  end
  SESS -- "TCP 27183" --> NATIVE["Native receiver: MediaCodec decoder, SurfaceView, AudioTrack"]
  SESS -- "WebSocket 27184 (http) / 27185 (https)" --> WEB["Web receiver: WebCodecs or MSE, canvas, Web Audio"]
  NATIVE -- "touch / keys / text / launch" --> ACC
  WEB -- "touch / keys / text / launch" --> ACC
```

The same session logic serves both receivers: a WebSocket is exposed as a plain stream, so every packet is one binary message.

**Protocol (v2):** `[type:1][flags:1][len:4 BE][pts_us:8 BE][payload]`

| Type | Direction | Purpose |
|---|---|---|
| `Hello`, `Config` | receiver to phone, phone to receiver | capabilities, then codec / size / rotation |
| `Video`, `Audio` | phone to receiver | H.264/HEVC Annex B access units (flags: key frame, codec config); PCM16 48 kHz stereo in 10 ms chunks |
| `Touch`, `Key`, `Text`, `LaunchApp` | receiver to phone | input and remote commands |
| `AppList` | phone to receiver | which quick-launch apps are installed |
| `RequestKeyframe`, `Ping`, `Pong`, `Bye` | both | control and liveness |

The C# and TypeScript implementations are verified byte-for-byte against shared test vectors.

### Phone service model

- **Listening:** a lightweight foreground service (type `connectedDevice`) opens the ports and advertises over NSD, so the car can connect *before* you start casting and trigger the "tap to start casting" notification. It does not capture anything.
- **Casting:** after you approve screen capture (Android asks every session) the service is promoted to `mediaProjection`. The projection and the single `VirtualDisplay` stay alive between receiver connections; if the receiver stays away longer than the configured time the projection is released and the phone returns to listening.

## Quick start

**Users:** read the **[User Manual](docs/USER_MANUAL.md)** ([Arabic](docs/USER_MANUAL.ar.md)). In short: install `BydShare-Phone.apk` on the phone and either `BydShare-Screen.apk` on the car screen or open `https://<phone-ip>:27185` in the car browser, turn on the phone hotspot, join it from the car screen, and tap the "tap to start casting" notification on the phone.

### Build from source

Requirements: **.NET SDK 10.0.404** (pinned in `global.json`) with the `maui-android` workload, Android SDK (platform 36) and JDK 17, and **Node.js 22.22+ / 24.15+ / 26+** for the web app.

```bash
dotnet workload install maui-android

# tests
dotnet test BydShare.sln
(cd web && npm ci && npx ng test --watch=false)

# debug builds
dotnet build src/BydShare.Sender -c Debug
dotnet build src/BydShare.Receiver -c Debug
(cd web && npx ng build)
```

**One command, signed release APKs** (Windows PowerShell): `./build.ps1` runs the .NET and web tests, builds the web app, embeds it in the phone app, builds both Release APKs and copies them to `dist/` (`BydShare-Phone.apk`, `BydShare-Screen.apk`, `web/`). Signing uses the `BYDSHARE_KEYSTORE*` environment variables or a git-ignored `signing.props`; if neither exists a local **development** keystore is generated in `.signing/` (git-ignored). Use your own keystore for anything you distribute.

## Project structure

```text
src/BydShare.Protocol/   Packet framing, payload codecs, sizing helpers (net10.0)
src/BydShare.Core/       Pure, unit-tested logic: bitrate controller, backoff, gesture builder, jitter buffer,
                         touch mapping, HTTP/WebSocket server, TLS certificate helper, reliability helpers
src/BydShare.Sender/     "BydShare Phone": .NET MAUI Android app (capture, encode, serve, inject input)
src/BydShare.Receiver/   "BydShare Screen": .NET MAUI Android app (decode, render, connect, input)
web/                     Angular 22 + Angular Material web receiver
tests/                   xUnit test projects (Protocol, Core)
docs/                    User manuals (Arabic and English)
build.ps1                Test + build + sign + package script
```

Architecture rule of thumb: **Android code stays thin; decisions live in `BydShare.Core` / `web/src/app/core` as pure, tested classes.**

## Tech stack

.NET 10 · .NET MAUI (Android) · Android `MediaProjection` / `MediaCodec` / `AudioPlaybackCapture` / `AccessibilityService` / NSD · TCP and a hand-written HTTP + RFC 6455 WebSocket server · Angular 22 (standalone, signals, zoneless) · Angular Material 3 · WebCodecs / MSE ([jmuxer](https://github.com/samirkumardas/jmuxer), vendored) · Web Audio · xUnit · Vitest.

## Performance design notes

These are **design goals, not measured results** (no real-device benchmarks yet):

- Hardware encode and decode on both ends so a weak head unit is not CPU-bound.
- Minimal copying per frame: pooled buffers on the hot paths, one copy between `ByteBuffer` and `byte[]`.
- Low-latency settings: `KEY_LATENCY`, `KEY_PRIORITY`, immediate output release (no clock sync), tiny send buffers with `TCP_NODELAY`.
- Backpressure: late non-key frames are dropped and a key frame requested; adaptive bitrate reacts to queue growth and slow sends.
- Target: video latency well under 100 ms on a direct hotspot link for the native receiver; the web receiver is expected to be slower.

## Testing

| Suite | Tests | Run |
|---|---|---|
| Protocol (xUnit) | 65 | `dotnet test tests/BydShare.Protocol.Tests` |
| Core (xUnit) | 311 | `dotnet test tests/BydShare.Core.Tests` |
| Web (Vitest) | 344 | `cd web && npx ng test --watch=false` |

Android-specific code (services, codecs, accessibility) is not covered by automated tests yet.

## Roadmap

- Audio/video sync via PTS and drift compensation
- Opus audio for weak networks
- Delete / cursor movement and full Arabic text entry from the car keyboard
- Configurable quick-launch apps with icons from the phone
- Alternative links (USB, Wi-Fi Direct) and loss tolerance
- Pairing and channel encryption (PIN / keys)
- Clipboard and file transfer
- Secondary virtual display instead of mirroring the main display
- Real-device validation, benchmarks and UI test automation

## Contributing

Contributions are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) and the [Code of Conduct](CODE_OF_CONDUCT.md). Field reports from real phones and car screens are especially valuable.

## Security

Anyone on the hotspot can reach the phone's ports, so **set a hotspot password**. See [SECURITY.md](SECURITY.md) to report vulnerabilities privately.

## Author

Designed and developed by **Ahmad Jarad** ([@Ahmadjarad47](https://github.com/Ahmadjarad47)).
Questions, ideas and field reports: [open an issue](https://github.com/Ahmadjarad47/bydShare/issues/new/choose).

## License

[MIT](LICENSE), copyright 2026 Ahmad Jarad. The vendored [jmuxer](web/src/vendor/LICENSE-jmuxer.txt) keeps its own MIT license.

## Disclaimer

Not affiliated with, endorsed by, or sponsored by BYD Company Ltd. BYD and DiLink are trademarks of their respective owners. **Do not use the screen or phone while driving**; follow local laws. Provided "as is" without warranty.
