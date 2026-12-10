# Changelog

All notable changes to this project are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/) (0.x: the protocol and settings may change).

## [0.1.4] - 2026-12-10 (Slovak fork)

Phone app 0.1.4 (versionCode 5), screen app 0.1.4 (versionCode 4). Protocol unchanged.

### Fixed

- **Echo / doubled voice while streaming.** The phone's mute of its own media sound is now verified on every poll (4 times a second): if the vendor ignores the stream mute for the active route (Bluetooth / Samsung), the music volume index is set to 0 instead and restored afterwards. The phone's status line now says whether the phone is really silent ("mobil je stlmený" / "mobil zatiaľ nestlmený"). The mute is applied when audio starts flowing to the car, so reconnecting the car app re-applies it.
- The output-latency probe (0.1.3) created a short-lived AudioTrack every 5 s; it now runs at the start and then once a minute.
- The version label in both apps showed a hard-coded old number; it now shows the installed version.

### Added

- Car app: switch **"Automatické zosúladenie zvuku s obrazom"** in the Synchro panel. Off = plain playback without any deliberate sound delay (as in 0.1.2), useful to tell a lip-sync delay from a phone that still plays its own sound.

## [0.1.3] - 2026-12-09 (Slovak fork)

Phone app 0.1.3 (versionCode 4), screen app 0.1.2 (versionCode 3). No protocol change: older apps keep working together (lip sync needs both new apps).

### Added

- **Lip sync (A/V synchronisation).** Audio packets now carry the phone's CLOCK_MONOTONIC capture time (from `AudioRecord.getTimestamp`, like scrcpy), the same clock as the video encoder's frame timestamps, plus the phone's own output latency (Bluetooth media is 150–300 ms; video apps on the phone delay the picture by that much, while playback capture takes the sound before it). The screen app maps every played audio frame back to its phone timestamp (`AudioTrack.getTimestamp`), compares it with each decoded frame and corrects about once a second: it delays the sound (silence + deeper jitter buffer), skips queued sound, or holds video frames briefly (up to 120 ms, self-limiting if the decoder runs short).
- **"Synchronizácia zvuku"** on the car screen (button "Synchro" in the control bar, or Nastavenia): manual offset −500…+500 ms in 20 ms steps, saved; + = sound later.
- **Quality "Najvyššia"** on the phone (30 Mbps start, up to 40 Mbps).

### Changed

- Higher bitrates: Automaticky starts at 10/14/18 Mbps (720p/1080p/larger), floor 4 Mbps (was 2), ceiling 24 Mbps (was 20); Vysoká 14–24 Mbps start, up to 30. The bitrate recovers faster (+1 Mbps after 3 healthy seconds instead of +0.5 after 5).
- Key-frame interval 5 s (was 3 s).

### Fixed

- **Picture quality sinking over time.** A key frame takes much longer to send than a delta frame; it was judged by the delta-frame limits (100 ms, 2 queued frames), so every key frame counted as congestion (−25 % bitrate every 3 s, while a raise needed 5 calm seconds) and the frames behind it were dropped, which requested yet another key frame. Key frames now get their own limits (400 ms, 8 queued frames) and are left out of the congestion signal.

## [0.1.2] - 2026-12-09 (Slovak fork)

Slovak fork of [Ahmadjarad47/bydShare](https://github.com/Ahmadjarad47/bydShare).

### Added

- **Slovak UI** in BydShare Phone, BydShare Screen and the web receiver (left-to-right instead of Arabic right-to-left), with IBM Plex Sans bundled for Slovak diacritics.
- **Phone app 0.1.2: automatic mute of the phone's media sound while streaming** (setting "Stlmiť zvuk v mobile pri streamovaní", on by default). The car keeps full-level audio, so the sound is no longer heard twice. The mute is released during phone calls and the previous volume is restored after streaming or on the next start if the app was killed while muted.

### Fixed

- **Screen app 0.1.1: crash on launch** (`ArgumentOutOfRangeException "finishAt"`): the waiting-dots pulse animation timeline exceeded 1.0; it is now scaled to fit, and startup errors in the animation or auto-connect are caught.

## [0.1.0] - 2026-12-08

First public, **early release**. 720 automated tests pass (65 protocol, 311 core, 344 web). The phone app and both web receivers were tested on a real phone (Xiaomi, Android 16): about 30 fps with motion, ~50 ms of playback buffer, two-screen takeover without dropouts. The native screen app is **not yet validated on a real car head unit**.

### Added (car browser support)

- **Lightweight web client** (`/legacy/`, strict ES5, MSE via jmuxer) for old car browsers: video, touch, Back / Home / Recents, volume, sound, busy / takeover screen and a diagnostics line (tap the logo). The full version sends old browsers there automatically (`nomodule` and a boot watchdog); both versions link to each other.
- **Auto display mode** (default, both web versions): fills the screen without distortion when the shapes are close and shows the whole picture when they are far apart; re-evaluated on every resize and rotation.
- **Port 27183 redirects browsers** to the web version instead of returning an empty response.
- **Screen app runs on Android 5.0+** (was 7.0): every newer API is version-guarded.
- Pages and the lightweight client are served with `Cache-Control: no-cache`, so an updated phone app is picked up immediately.
- **Session arbitration:** the active screen keeps the stream; another screen gets a "phone is showing on another screen" page with a **Show here** button and retries quietly; only one browser tab connects at a time.

### Added (UI and readiness)

- **New logo, splash screens and UI** across the phone app, the screen app and the web receiver (raad-ui design system, IBM Plex Sans Arabic bundled for the apps, vector line icons, light/dark themes).
- Automated guard (ResourceKeyGuardTests) that fails on unknown resource keys and on literal-key Resources indexers in both MAUI apps; all code lookups go through AppResources.
- Readiness rows now show a green check-in-circle / amber warning badge; the settings expander has a labelled, circled chevron.
- Connection card labels each address by interface (phone hotspot for the car / Wi-Fi network) and hides cellular, loopback and VPN interfaces.
- Readiness rows for battery-optimisation exemption (all devices) and keep-alive guidance for Xiaomi / Redmi / POCO (autostart page, recents lock).
- **Resolution setting** (Auto / 720p / 1080p / Native) on both receivers; the initial bitrate scales with the picture size.

### Fixed / changed (real-device feedback and audit)

- Android 14+: the capture prompt now asks for the entire screen by default; captured-content resize is handled like a rotation.
- Web: IBM Plex Sans Arabic (OFL) is bundled, so no Google Fonts request is made; clearer "waiting for the phone's approval" status.
- A failing touch / key / text / launch command no longer ends the streaming session; the gesture injector recovers from dispatch errors.
- Screen app: boot receiver no longer exported, full-screen-intent fallback notification where background starts are blocked, Android 16 large-screen orientation opt-out, hotspot network binding, no activity-bound services.
- Phone app: edge-to-edge safe areas, "restricted settings" guidance for the accessibility service, non-blocking service shutdown, Quick Settings tile updates on the main thread.

### Added (core features)

- **Screen mirroring** from an Android phone (Android 10+) to an Android screen (Android 5+): `MediaProjection` + hardware `MediaCodec` encoder (H.264 / HEVC) and hardware decoder, over the phone's hotspot (TCP 27183, protocol v2).
- **Touch control** through an accessibility service (tap, long-press, drag, best-effort pinch), plus Back / Home / Recents, volume control and text input from the car screen.
- **Audio** streaming with `AudioPlaybackCapture` to a low-latency `AudioTrack` (PCM16 48 kHz stereo) with a jitter buffer.
- **Auto-connect:** gateway, NSD (`_bydshare._tcp`), last used address; endless reconnect with capped backoff; start at boot; "tap to start casting" heads-up notification and Quick Settings tile on the phone.
- **Adaptive bitrate** (AIMD, 2-20 Mbps) with Auto / High / Balanced / Saver presets, honouring the encoder's range.
- **Rotation handling** (debounced encoder restart with a new `Config`), display modes (Auto / Fit / Fill / Stretch), optional force-landscape overlay.
- **Quick-launch dock** (Google Maps, Waze, YouTube, Spotify, Phone), shown only for installed apps.
- **Web receiver** (Angular 22 + Angular Material 3, zoneless, signals): served by the phone over HTTP (27184) and HTTPS with an on-device self-signed certificate (27185); WebCodecs with an MSE fallback; dark mode; Arabic RTL; zero-configuration flow.
- **Reliability:** session arbitration (see above), handshake / idle timeouts, TCP keep-alive, dead-link detection on both receivers, key-frame gating and recovery, encoder configure fallbacks, safe abort/dispose handling.
- **Diagnostics:** stats overlay (resolution, codec, fps, Mbps, RTT, decode time, drops, audio buffer).
- Keep-awake wake lock with battery policy, automatic release of an idle projection, Android 13+ notification permission handling.
- Arabic and English user manuals, `build.ps1` (tests, web build, signed release APKs, `dist/`), CI workflow.

### Known limitations

- Not yet validated on a real car head unit; no formal latency benchmarks yet.
- No pairing or encryption on the native TCP channel; HTTPS uses a self-signed certificate (see [SECURITY.md](SECURITY.md)).
- Navigation-guidance audio and DRM-protected apps cannot be captured (Android restrictions).
- Text input appends only (no delete or cursor movement).
- Android-specific code is not covered by automated tests.

[0.1.0]: https://github.com/Ahmadjarad47/bydShare/releases/tag/v0.1.0
