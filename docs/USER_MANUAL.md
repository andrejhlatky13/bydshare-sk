# BydShare User Manual

> **Early release (v0.1.0):** the phone app and the web receivers were tested on a real phone; the native screen app has **not yet been tested on a real car screen**. This manual describes what the apps are designed to do. Feedback and field reports are very welcome via [Issues](https://github.com/Ahmadjarad47/bydShare/issues).

**Arabic (primary):** [دليل المستخدم](USER_MANUAL.ar.md) · **Project home:** [README](../README.en.md) · **Developer:** Ahmad Jarad ([@Ahmadjarad47](https://github.com/Ahmadjarad47))

## Contents

1. [What is BydShare?](#1-what-is-bydshare)
2. [Requirements](#2-requirements)
3. [Three ways to use it: which one should I pick?](#3-three-ways-to-use-it-which-one-should-i-pick)
4. [Installation, step by step](#4-installation-step-by-step)
5. [First-time setup checklist](#5-first-time-setup-checklist)
6. [Daily use](#6-daily-use)
7. [Screens and buttons explained](#7-screens-and-buttons-explained)
8. [Audio](#8-audio)
9. [The web version](#9-the-web-version)
10. [Troubleshooting and FAQ](#10-troubleshooting-and-faq)
11. [Privacy and safety](#11-privacy-and-safety)
12. [Uninstall](#12-uninstall)

---

## 1. What is BydShare?

BydShare shows your **Android phone's screen on the car screen** (for example a BYD DiLink display) over your **phone's Wi-Fi hotspot**, and lets you **control the phone by touching the car screen**, with optional **audio**.

```text
   Phone (BydShare Phone)                         Car screen
  ┌───────────────────────┐    phone hotspot    ┌───────────────────────┐
  │ captures screen+audio │ ══════════════════▶ │ BydShare Screen app   │
  │ performs touch & keys │ ◀══════════════════ │   or the browser      │
  └───────────────────────┘    (local network)  └───────────────────────┘
```

- Everything stays **inside your car, between your two devices**: no internet, no cloud, no accounts.
- Video is compressed by the phone's hardware encoder and decoded by the screen's hardware decoder where available, to keep delay low.

> Not affiliated with, endorsed by, or sponsored by BYD Company Ltd. BYD and DiLink are trademarks of their respective owners.

## 2. Requirements

| Item | Needed |
|---|---|
| **Phone** | Android **10 or newer** (BydShare Phone app) |
| **Car screen** | An Android **7 or newer** screen (e.g. DiLink) for the BydShare Screen app, **or** any modern web browser (web version) |
| **Network** | The phone's hotspot (the car screen joins it). No internet required |
| **Touch control** | Enable the accessibility service on the phone (once) |
| **Audio (optional)** | Microphone/recording permission on the phone |

## 3. Three ways to use it: which one should I pick?

```mermaid
flowchart TD
    A[Does the car screen let you install an APK?] -->|Yes| N[Way 1: native screen app]
    A -->|No / prefer not to| B[Does the screen's browser work well?]
    B -->|Yes| S[Way 2: web over https - best]
    S -->|Browser refuses the secure link| H[Way 3: web over http]
```

| | **1) Native screen app** | **2) Web, https** | **3) Web, http** |
|---|---|---|---|
| Install on the car screen | Yes (APK) | No | No |
| Connecting | **Automatic** when the app starts | Open the link | Open the link |
| Performance / delay | **Best** (designed for lowest delay) | Good (WebCodecs) | Slower (MSE fallback) |
| Audio | Works | Needs one tap | Needs one tap |
| Certificate warning | No | **Once** (self-signed) | No |
| Start with the car | Possible | No (open the link manually) | No |
| Address | — | `https://PHONE-IP:27185` | `http://PHONE-IP:27184` |

**Recommendation:** try Way 1 first. If the screen refuses to install the file use Way 2, and if that does not work use Way 3.

## 4. Installation, step by step

### a) Download

1. Open the project's **[Releases](https://github.com/Ahmadjarad47/bydShare/releases)** page.
2. Download:
   - **`BydShare-Phone.apk`**: for the phone.
   - **`BydShare-Screen.apk`**: for the car screen (not needed if you only use the web version).

> If there are no ready-made files in Releases you can build them yourself (see the [README](../README.en.md#build-from-source)).

### b) Install on the phone

1. Copy `BydShare-Phone.apk` to the phone (or download it there) and tap it.
2. If Android says installing from unknown sources is blocked: tap **Settings**, enable **Allow from this source** for the app you opened the file from (browser or file manager), go back and tap **Install**.
3. Open **BydShare Phone**.

### c) Install on a BYD (DiLink) screen

The easiest way is a **USB stick**:

1. On a computer, copy `BydShare-Screen.apk` to a USB stick (FAT32 or exFAT).
2. Plug it into the car's USB port.
3. On the car screen open the **File Manager**, browse the stick and tap the file.
4. If asked to allow installing from unknown sources, enable it in the settings shown, then try again.
5. After installing, open **BydShare Screen** once.

> Some DiLink versions block APK installs or hide the file manager. In that case use the **web version**; it needs no installation.

## 5. First-time setup checklist

Do these once:

**On the phone**

- [ ] **Hotspot:** turn it on in the phone settings (set a **password** on it).
- [ ] **Notifications:** allow them when asked. They carry the "tap to start casting" prompt. If a red card in the app says notifications are off, tap **Enable notifications**.
- [ ] **Touch control:** tap **Open Accessibility settings** and enable the **BydShare** service. (It only performs touch, buttons and text input.) **On Android 13+** the service may be greyed out because the app was sideloaded from an APK: tap **Open App info** → ⋮ (top of the screen) → **Allow restricted settings**, then go back and enable the service.
- [ ] **Display over other apps:** in the app's **Settings** tap **Allow display over other apps** and enable it. Needed for "Force landscape", "Keep phone awake", and launching apps from the dock while the phone is in the background.
- [ ] **Capture prompt (Android 14+):** choose **entire screen** if the system offers "share one app" (BydShare asks for the entire screen by default).
- [ ] **Audio (optional):** allow the recording permission when asked.
- [ ] **Battery:** in the **Readiness** card tap **Fix** on "Do not stop the app in the background" and allow the exemption from battery optimisation. **Xiaomi / Redmi / POCO (HyperOS / MIUI):** tap **Open** on "Protection from cleaning", enable **Autostart**, set battery to **No restrictions**, and **lock the app** in the recents list (long-press its card, then Lock).

**On the car screen (native app)**

- [ ] **Autostart:** in the app's **Settings** tap **Allow auto start at boot** and enable "Display over other apps".
- [ ] **Autostart / whitelist:** in the DiLink settings add BydShare Screen to the apps allowed to start at boot and run in the background (if such a list exists) and exclude it from power saving.

## 6. Daily use

```mermaid
sequenceDiagram
    participant You
    participant Phone
    participant Screen as Car screen
    You->>Phone: Turn on the hotspot
    You->>Screen: Start the car (screen joins the hotspot)
    Screen->>Phone: Connects automatically
    Phone-->>You: Notification "Screen connected - tap to start casting"
    You->>Phone: Tap it and approve screen capture
    Phone->>Screen: Phone screen appears
```

1. **Turn on the hotspot** on the phone.
2. **Start the car.** The screen joins the hotspot and opens BydShare Screen (or open it manually).
3. **Tap the notification** on the phone ("Screen connected, tap to start casting") and approve the system prompt for screen capture. (Android asks for this approval **every session** for security; it cannot be skipped.)
4. **Done.** Your phone appears on the car screen.

Other ways to start casting: the **Start casting** button in the app, or the **BydShare** Quick Settings tile.

> The phone keeps a lightweight "listening" service running, so the screen can connect before you tap anything. If the screen disconnects (for example the car is switched off), it reconnects by itself next time.

## 7. Screens and buttons explained

### a) Phone page (BydShare Phone)

| Element | What it does |
|---|---|
| **Status** | What is happening: ready, waiting for the screen, casting, etc. |
| **Phone address** | The phone's addresses on the hotspot, the port 27183, and the web-version links (http and https) |
| **Start / Stop casting** | Starts capture (after the system approval) or stops casting and listening |
| **Touch control** | State of the accessibility service, with a button to open its settings |
| **Notifications are off** (red card) | Shown when notifications are blocked; **Enable notifications** opens the settings |
| **Settings** (expand/collapse) | The following: |
| ‑ Audio on the screen | Sends the phone's media audio to the screen (needs the recording permission) |
| ‑ Listen when the app opens | Starts listening automatically so the screen can connect first |
| ‑ Quality | **Auto** (adapts to the network) / **High** / **Balanced** / **Saver** |
| ‑ Force landscape | Makes apps render in landscape to fill the car screen (needs "display over other apps") |
| ‑ Keep phone awake while casting | Prevents sleep while connected; stops holding when battery is below 15% unless charging |
| ‑ Stop capture automatically after the screen is gone | Off / 5 / 10 / 30 minutes (the phone returns to listening mode) |
| ‑ Allow display over other apps | Opens the required system setting |

### b) Car screen: BydShare Screen app

**Waiting screen:** the app logo, one status line ("Waiting for the phone…" / "Waiting for the phone's approval: tap the notification on the phone") and three short steps. You do not have to enter anything. The **Settings** button opens:

- **Phone address (manual)** (IP or IP:port) and **Connect**: for the rare cases where automatic connection does not work.
- **Auto**: return to automatic connection.
- **Resolution:** **Auto** (default: fits your screen with a minimum of 1280 px on the long edge) / **720p** / **1080p** / **Native (highest quality)** = the phone's full resolution. Changes apply immediately with a quick reconnect and no new approval. Higher resolutions need a faster network and screen (the bitrate rises with the resolution automatically).
- **Display mode:** **Fit** (whole picture, black bars if the aspect differs) / **Fill** (covers the screen, edges cropped) / **Stretch** (stretches to the screen, ignoring aspect ratio).
- **Play audio from the phone.**
- **Allow auto start at boot.**

**While casting:**

- **Touch the picture** to control the phone (tap, drag, two-finger pinch: pinch is best effort).
- **Control bar:** tap or swipe up from the **bottom edge**; it appears and **hides again by itself** after about 5 seconds:

| Button | Function |
|---|---|
| Installed apps (Google Maps, Waze, YouTube, Spotify, Phone) | Opens the app on the phone. **Only apps installed on your phone are shown.** Launching while the phone is in the background needs "display over other apps" |
| **Back / Home / Recents** | The three Android buttons on the phone |
| **Volume − / Volume +** | The phone's media volume |
| **Keyboard** | Opens a text box; the text is **appended** to the field currently focused on the phone (no deleting or cursor movement) |

- **Session stats:** in the native app tap the **top corner** to show/hide this line (in the web version enable "Session stats" in Settings):

```text
480x1072 H.264 | 60 fps | 8.2 Mbps | RTT 12 ms | decode 3.4 ms | drops 2 | audio 48 ms
```

| Value | Meaning | What is good? |
|---|---|---|
| **Resolution & codec** | Size of the picture sent and the compression type | n/a |
| **fps** | Frames shown per second | Close to 60 during motion (lower on a still screen) |
| **Mbps** | Incoming video rate | Adapts automatically to network quality |
| **RTT** | Round-trip time of a message to the phone (network delay) | Lower is better |
| **decode** | Time the screen needs to decode a frame | Small number = fast screen |
| **drops** | Frames discarded because they were late or lost | Rises when the network is weak |
| **audio** | Audio buffer size in milliseconds | Small and steady is normal |

### c) Web version

See [section 9](#9-the-web-version).

## 8. Audio

| Option | How |
|---|---|
| **In-app audio** | Enable "Audio on the screen" on the phone and "Play audio from the phone" on the screen |
| **Car Bluetooth** | Pair the phone with the car over Bluetooth and keep in-app audio off |

**Limitations to know:**

- **Navigation voice prompts** and some protected apps **cannot be captured** by Android. Use car Bluetooth if you want to hear them through the car.
- Apps using **DRM** (some video apps) may show a **black screen** and silent audio. This is a system restriction.
- In the **web version** audio needs **one tap** on the page ("Play audio") because of browser autoplay policy.

## 9. The web version

Use it when the screen refuses to install the app. Open one of these addresses in the car's browser (the address is usually the network gateway such as `192.168.43.1`, shown in the phone app under "Web version"):

- **`https://PHONE-IP:27185`** (best performance)
- `http://PHONE-IP:27184`

### Certificate warning (https): accept it once

The phone generates its own **self-signed security certificate**, so the browser will show a warning such as "Your connection is not private". This is expected for a local connection to your own device:

1. Tap **Advanced**.
2. Tap **Proceed to … (unsafe)**.
3. The browser usually will not ask again for that address.

> Why https? Browsers enable WebCodecs (fast decoding) in secure contexts only. On plain http a slower fallback (MSE) is used and playback may stutter a little. A small dismissible tip appears on the page when you open the http address.

### Using it

- The page connects **automatically**; tap the phone notification "tap to start casting".
- **Touch the bottom edge** to reveal the buttons: **Back, Home, Recents, Volume −/+, Type, Fullscreen, Settings**, plus the quick-launch apps.
- **Fullscreen:** the "Fullscreen" button (needs a tap because of browser policy).
- **Audio:** tap "Play audio" (or touch the picture).
- **Settings** (all advanced options live here): **resolution** (Auto/720p/1080p/Native), display mode (Fit/Fill/Stretch), audio, **Session stats**, and a manual phone address under "Advanced".
- Browser requirements: **Chrome/Chromium 94+** for best performance (WebCodecs); otherwise the MSE fallback is used.

## 10. Troubleshooting and FAQ

| Problem | Likely causes | Fix |
|---|---|---|
| **Black screen after connecting** | Capture not approved; the app shown is DRM-protected; encoder failure | Tap the phone notification and approve. Try another app (protected video shows black). Stop and start casting again. Try "Balanced" or "Saver" quality |
| **No connection / "Waiting for the phone…" for long** | Screen not on the hotspot; app not open on the phone; hotspot isolation | Make sure the screen joined the same hotspot and BydShare Phone is open (or listening is enabled). In the screen app's Settings enter the phone address manually (shown in the phone app) |
| **Picture not sharp** | Resolution "Auto" on a small window | In **Settings** choose **1080p** or **Native (highest quality)** |
| **Stutter or delay** | Weak network; high quality / resolution; phone far away or enclosed | Move the phone closer, choose "Auto" or "Saver", disconnect other hotspot devices, use the native screen app instead of the web |
| **No sound** | Audio off on one side; recording permission missing; the app blocks capture; web: "Play audio" not tapped | Enable audio on both phone and screen, grant the permission, tap "Play audio" on web. Navigation voice cannot be captured: use car Bluetooth |
| **Touch does not work** | Accessibility service not enabled | Enable the BydShare service from "Touch control" in the phone app. Re-enable it if the system stopped it (battery saver) |
| **Accessibility service greyed out / "restricted setting"** (Android 13+, sideloaded APK) | Android blocks sensitive settings for apps installed outside a store | In the phone app tap **Open App info** → tap **⋮** (top corner) → **Allow restricted settings** → go back and enable the BydShare service |
| **Blank page in the car browser** (`http://<phone-ip>:27184`) | The built-in browser is too old for the full web version | It switches to the lightweight version automatically; you can also open `http://<phone-ip>:27184/legacy/index.html` directly. Tap the logo there to see the browser and Android version. With Edge / Brave use `https://<phone-ip>:27185` for the best performance |
| **`ERR_EMPTY_RESPONSE` on port 27183** | 27183 is for the screen app, not the browser | The phone now redirects browsers to 27184; use 27184 (http) or 27185 (https) |
| **Black bars around the picture** | The phone and the screen have different shapes | Display mode **Auto** (default) fills the screen when the shapes are close; turn the phone sideways or enable **Force landscape** to fill a wide car screen |
| **Only "share one app" is offered** | Recent Android versions suggest sharing a single app | Pick **entire screen** in the capture prompt; BydShare requests it by default on Android 14+ |
| **A DRM app is black** | System restriction to protect content | No fix: this is intended by the protected app |
| **No "tap to start" notification** | Notification permission denied (Android 13+); battery optimisation | Tap **Enable notifications** in the phone app; exclude BydShare from battery optimisation. Or start casting from the button or the Quick Settings tile |
| **The app stops when I clear recent apps** (Xiaomi / HyperOS "OneKeyClean") | The system cleaner kills the app and its service | Lock BydShare in the recents list, enable Autostart and set battery to "No restrictions" (the buttons in the **Readiness** card open the right pages) |
| **The address does not open from my computer (timeout)** | The address you typed is not reachable from that computer's network | Addresses are labelled in the **Connection** card: "Phone hotspot (for the car)" only works for devices joined to the hotspot, "Wi-Fi network" for devices on the same Wi-Fi. Open the address from a device on the same network |
| **The car kills the app / it does not start at boot** | DiLink background restrictions | Add BydShare Screen to the autostart/whitelist, enable "Allow auto start at boot", or open it manually |
| **Certificate warning on web** | Self-signed certificate (expected) | See [section 9](#certificate-warning-https-accept-it-once), or use http |
| **Picture cropped or letterboxed** | Different aspect ratios | Change **Display mode** (Fit / Fill / Stretch) in Settings. Enable "Force landscape" on the phone |
| **Rotating the phone does not update the picture** | Resizing takes a moment | Wait under a second; if nothing changes, restart casting |
| **Casting stopped after the screen was away** | "Stop capture automatically" feature | Set it to "Off", or tap **Start casting** again |
| **Disconnects when the car is switched off** | Normal | On the next start the screen reconnects by itself; you only approve capture on the phone again |

If your problem is not solved, open an [Issue](https://github.com/Ahmadjarad47/bydShare/issues/new/choose) and include: phone model and Android version, screen model / DiLink version, receiver type (native / web), and a screenshot of the stats line.

## 11. Privacy and safety

**Privacy**

- All data travels **locally** over your phone's hotspot between your two devices. There is no external server, no accounts, no ads and no data collection.
- The accessibility service is used only to perform touch, buttons and text entry in the focused field.
- **Set a hotspot password:** any device on the hotspot can connect to the phone. Do not leave the hotspot open.
- What you cast includes any messages and notifications that appear on the phone screen: keep in mind who is in the car.

**Safety**

> ⚠️ **Do not interact with the screen or the phone while driving.** Stop in a safe place before any setup, typing or launching apps. Obey local traffic laws about using screens and phones while driving. The project is provided "as is" without any warranty (see the [License](../LICENSE)).

## 12. Uninstall

1. **Phone:** Settings → Apps → **BydShare Phone** → Uninstall. Also disable the BydShare accessibility service and remove the Quick Settings tile if you wish.
2. **Screen:** Settings → Apps → **BydShare Screen** → Uninstall.
3. **Web:** nothing to remove; clear the site's data in the browser to delete saved settings.

<!-- TODO(screenshots): add images to docs/images/ and reference them here:
     phone-main.png, phone-settings.png, screen-waiting.png, screen-controls.png, web-controls.png, stats-overlay.png -->
