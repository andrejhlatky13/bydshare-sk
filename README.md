<div align="center">

<img src="assets/brand/logo-wordmark.svg" alt="BydShare" width="440">

# BydShare SK

**Obraz a zvuk z Android mobilu na obrazovke auta BYD (DiLink) cez hotspot mobilu, s ovládaním dotykom z auta.**

[![License: MIT](https://img.shields.io/badge/license-MIT-green.svg)](LICENSE)
[![Release](https://img.shields.io/github/v/release/andrejhlatky13/bydshare-sk)](https://github.com/andrejhlatky13/bydshare-sk/releases/latest)

**Slovenčina** · [English](README.en.md) · [العربية](README.ar.md) · [Changelog](CHANGELOG.md)

</div>

> **Fork of [Ahmadjarad47/bydShare](https://github.com/Ahmadjarad47/bydShare)** (autor: **Ahmad Jarad**, licencia MIT).
> Tento fork pridáva slovenské rozhranie, opravuje pád aplikácie v aute a pridáva automatické stlmenie zvuku v mobile.

## ⬇️ Stiahnutie APK

Najnovšie APK sú v sekcii **[Releases](https://github.com/andrejhlatky13/bydshare-sk/releases/latest)**:

| Súbor | Kam | Verzia |
|---|---|---|
| `BydShare-Phone.apk` | Android mobil | 0.1.4 |
| `BydShare-Screen.apk` | Obrazovka auta (BYD DiLink) | 0.1.4 |

## Čo to robí

- **Zrkadlenie obrazovky** mobilu na obrazovku auta pomocou hardvérových video kodekov (H.264 / HEVC), priamo cez hotspot mobilu. Bez internetu, bez cloudu, bez účtov.
- **Zvuk** z mobilu (hudba, video, streamovaná TV) sa prenáša do auta.
- **Ovládanie dotykom** z obrazovky auta: ťuknutie, potiahnutie, Späť / Domov / Nedávne, hlasitosť, zadanie textu.
- **Automatické pripojenie**: aplikácia v aute sa po zapnutí sama pripojí k mobilu.
- **Ostrejší obraz**: vyšší dátový tok (Automaticky 10–18 Mbit/s, až 24), nová kvalita **Najvyššia** (až 40 Mbit/s), HEVC ak ho podporujú obe strany, rozlíšenie podľa displeja auta.
- **Zvuk zosúladený s obrazom (lip-sync)**: zvuk aj obraz nesú časové značky z mobilu a auto ich automaticky zosúlaďuje; v aute je navyše ručné doladenie **Synchronizácia zvuku** (−500 až +500 ms, tlačidlo „Synchro“).
- **Webový prijímač**: ak do auta nejde nainštalovať APK, obraz sa dá otvoriť v prehliadači auta (`https://<IP-mobilu>:27185`).

### Dve aplikácie

| Aplikácia | Zariadenie | Úloha |
|---|---|---|
| **BydShare Phone** (`com.bydshare.sender`) | mobil | sníma obrazovku a zvuk a posiela ich do auta |
| **BydShare Screen** (`com.bydshare.receiver`) | auto | zobrazuje obraz a prehráva zvuk z mobilu |

## Inštalácia

### Mobil (BydShare Phone)

1. Stiahnite si `BydShare-Phone.apk` zo sekcie [Releases](https://github.com/andrejhlatky13/bydshare-sk/releases/latest).
2. Otvorte súbor (napr. v aplikácii *Moje súbory* → *Stiahnuté*) a ťuknite **Inštalovať**.
3. Ak **Google Play Protect** inštaláciu zablokuje, dočasne ho vypnite: Obchod Play → profil → *Play Protect* → ozubené koliesko → vypnúť *Kontrolovať aplikácie*. Po inštalácii ho môžete znova zapnúť.
4. Povoľte inštaláciu z neznámych zdrojov pre aplikáciu, cez ktorú APK otvárate, ak o to systém požiada.

### Auto (BydShare Screen), cez ADB cez Wi‑Fi

Skopírujte APK do auta (napr. stiahnutím v Termuxe) a nainštalujte:

```bash
adb connect <IP-auta>:5555
adb install -r -g BydShare-Screen.apk
```

(`-r` = aktualizácia existujúcej inštalácie, `-g` = povoliť oprávnenia pri inštalácii.)

### Použitie

1. V mobile zapnite **hotspot** a pripojte k nemu auto.
2. V aute otvorte **BydShare Screen**. Pripojí sa sám (stav „Čakám na mobil…“).
3. V mobile ťuknite na upozornenie **„Auto je pripojené – ťukni pre spustenie zrkadlenia“** a povoľte snímanie obrazovky.

## Stlmenie zvuku v mobile pri streamovaní

V aplikácii **BydShare Phone → Nastavenia** je prepínač **„Stlmiť zvuk v mobile pri streamovaní“** (predvolene zapnutý).

- Keď ide zvuk do auta, **mobil sa automaticky stlmí**, takže zvuk nepočujete dvakrát (z mobilu aj z auta). Zvuk v aute zostáva v plnej hlasitosti.
- Keď **niekto volá a hovor prijmete** (aj cez auto), stlmenie sa počas hovoru **uvoľní**, takže telefonáty fungujú normálne. Po skončení hovoru sa mobil znova stlmí, ak ešte streamujete.
- Po skončení streamovania sa pôvodná hlasitosť mobilu **obnoví**. Ak by sa aplikácia ukončila počas stlmenia, hlasitosť sa obnoví pri ďalšom spustení.

## Čo je nové v tomto forku

- **Slovenské rozhranie** v oboch aplikáciách aj vo webovom prijímači (namiesto arabčiny, zľava doprava), písmo IBM Plex Sans s diakritikou.
- **Oprava pádu aplikácie v aute pri spustení** (animácia bodiek: `ArgumentOutOfRangeException "finishAt"`).
- **Automatické stlmenie zvuku v mobile** počas streamovania s výnimkou počas hovorov.

## English (short)

BydShare mirrors an Android phone's screen and audio to a BYD DiLink car screen over the phone's hotspot, with touch control from the car. This repository is a **fork of [Ahmadjarad47/bydShare](https://github.com/Ahmadjarad47/bydShare)** by **Ahmad Jarad** (MIT). The fork adds a **Slovak UI**, fixes a **startup crash in the car app** (pulse animation `finishAt` out of range) and adds **automatic muting of the phone's media sound while streaming**; the mute is released during phone calls and the previous volume is restored afterwards.

Download the APKs from [Releases](https://github.com/andrejhlatky13/bydshare-sk/releases/latest): `BydShare-Phone.apk` for the phone (if Google Play Protect blocks it, turn Play Protect off temporarily) and `BydShare-Screen.apk` for the car (`adb install -r -g BydShare-Screen.apk` over Wi‑Fi ADB). Full English documentation: [README.en.md](README.en.md) and the [user manual](docs/USER_MANUAL.md).

## Upozornenie

Neoficiálny projekt, **nie je spojený s BYD**, ani ním podporovaný či sponzorovaný. BYD a DiLink sú ochranné známky ich vlastníkov. Počas jazdy nepoužívajte obrazovku ani mobil. Poskytované „tak ako je“, bez záruky.

## Autor a licencia

- Originál: **Ahmad Jarad** ([@Ahmadjarad47](https://github.com/Ahmadjarad47)), [Ahmadjarad47/bydShare](https://github.com/Ahmadjarad47/bydShare).
- Slovenský fork: úpravy pre slovenské rozhranie, oprava pádu a stlmenie zvuku.

[MIT](LICENSE), copyright © 2026 Ahmad Jarad. Písma IBM Plex Sans sú pod licenciou SIL Open Font License 1.1, [jmuxer](web/src/vendor/LICENSE-jmuxer.txt) pod MIT.
