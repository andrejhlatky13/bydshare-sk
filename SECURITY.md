# Security Policy

## Supported versions

BydShare is an early release. Only the latest release (and `main`) receives security fixes.

| Version | Supported |
|---|---|
| 0.1.x | Yes |

## Reporting a vulnerability

**Please do not open a public issue.** Report privately through GitHub Security Advisories:

<https://github.com/Ahmadjarad47/bydShare/security/advisories/new>

Include what you found, steps to reproduce, the affected version and your assessment of the impact. You can expect an acknowledgement within a few days; this is a small open-source project, so response times are best effort. Please allow reasonable time for a fix before public disclosure.

## Threat model (please read)

BydShare is designed for **a private, local link between your own phone and your own car screen**. It is deliberately simple and currently has **no authentication or encryption on the native TCP channel**.

- **Anyone who can reach the phone on the hotspot can connect** to the phone's ports (TCP 27183 native, HTTP 27184, HTTPS 27185) and, once you approve screen capture, view your screen and send touch / key / text input. **Always set a strong hotspot password** and do not leave the hotspot open.
- Screen capture still requires the user's explicit approval on the phone **every session** (an Android requirement), and touch/text injection requires the accessibility service you enabled.
- **TLS (https / wss, port 27185)** uses a **self-signed certificate generated on the phone** and stored in the app's private storage. It protects against passive eavesdropping, but because it is self-signed the browser cannot verify the phone's identity: you accept a one-time warning. (The certificate's PKCS#12 file uses a fixed built-in password; its protection relies on Android's app-private storage, not on that password.) The native TCP channel and plain HTTP are not encrypted.
- All traffic stays on the local network; the apps do not contact any server and collect no data.
- Pairing / authentication and channel encryption are on the [roadmap](README.en.md#roadmap).

## Out of scope

- Attacks that need physical access to an unlocked phone or car screen.
- Issues in third-party apps shown on the mirrored screen.
- Denial of service by someone already on the same hotspot (the server is a hobby-grade local service).

## Build and release hygiene

Release APKs must be signed with a private keystore supplied via environment variables or a git-ignored `signing.props`; the generated development keystore is for local testing only. Keystores, `signing.props` and `dist/` are git-ignored; please never commit them.
