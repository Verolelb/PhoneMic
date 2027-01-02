# PhoneMic — turn your Android phone into a wireless PC microphone

[![Buy Me a Coffee](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/Y1S32DARR7)


[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)

PhoneMic works like WO Mic, but with no setup: the phone finds the PC by itself on the Wi-Fi
and streams the microphone at 48 kHz / 16-bit mono (768 kbit/s) with low latency (~100–150 ms).

The interface has two languages: French when Windows (or the phone) is in French, English for all other languages. The PC app, the installer and the Android app detect the language by themselves.

If you like it, you can buy me a coffee: **https://ko-fi.com/Y1S32DARR7**

## Screenshots

**Windows app**

![PhoneMic on Windows](docs/screenshot-pc.png)

**Android app**

![PhoneMic on Android](docs/screenshot-android.png)

## What you get (`dist/`)

| File | Role |
|---|---|
| `PhoneMicSetup.exe` | Complete Windows installer (one file, the app is inside): copies the app, enables start with Windows, installs the virtual mic VB-Cable (hidden), creates shortcuts and the Installed apps entry |
| `PhoneMic.exe` | PC app (tray icon): waits for the phone and plays the sound to the virtual mic |
| `PhoneMic-Android.apk` | Android app (Android 8 and newer) |

The Windows executables are not stored in this repository (they are large, ~120 MB).
Build them with the commands in [Build from source](#build-from-source).

## Installation

### 1. On the PC

Double-click `PhoneMicSetup.exe` (one file, complete), then click **Installer**.
A Windows prompt (UAC) asks for administrator rights: it is needed to install the free
**VB-Cable** audio driver (vb-audio.com), which creates the virtual microphone.

After installation, Windows shows a new microphone: **CABLE Output (VB-Audio Virtual Cable)**.
Pick it in Discord, Zoom, OBS, Teams, your games, etc.

PhoneMic starts at every Windows sign-in and stays in the notification area.

PhoneMic shows as a **single entry** in **Installed apps** (Settings → Apps).
VB-Cable is installed silently with it and stays invisible in that list.
To remove everything, click **Uninstall** next to PhoneMic in Windows Settings.
It has a **☕ Buy Me a Coffee** button in the window and in the tray menu.

### 2. On the phone

1. Copy `dist/PhoneMic-Android.apk` to the phone (USB cable, Drive, etc.).
2. Open it and allow installation from this source.
3. Open **PhoneMic**.
4. Allow the microphone (and notifications).
5. Turn on **Connexion automatique** (automatic connection).
6. Recommended: tap **Autoriser le fonctionnement en arrière-plan** (background / battery setting).

The app has a **☕ Buy Me a Coffee** button too.

## Daily use

- The PC is on and PhoneMic runs in the background: nothing to do.
- You come home and the phone joins the home Wi-Fi: the app finds the PC (network beacon),
  connects and sends the microphone **with no action from you**.
- You leave the home: the connection drops and the phone searches again.
  When you come back, it connects again by itself.
- The phone notification shows “Connecté à PCNAME” (connected to PCNAME), then “Micro actif”.

## Useful settings

- **Phone → Micro brut (haute qualité)**: off = voice mode with noise reduction;
  on = raw microphone sound, no processing.
- **PC → “Sortie audio” list**: lets you pick a device other than `CABLE Input`.
- **PC → “Echo reduction” checkbox** (on by default): removes the PC sound (assistant voice,
  music, game…) that the phone microphone picks up. The PC default output is used as the reference.
- **PC → “Lancer au démarrage de Windows”** checkbox.
- Both apps show an input level meter (VU meter, −60 to 0 dB).

## Known limits

- The phone and the PC must be on the same Wi-Fi (home network, without client isolation).
- The phone Wi-Fi must stay on. Android does not let an app turn it back on by itself.
- On Android 14 and newer, the system may refuse a microphone start launched automatically
  after a phone reboot. Open the app once: automatic connection stays active afterwards
  while the service runs.
- Some phones (Xiaomi, Huawei, Samsung…) stop background services: use the
  “Autoriser le fonctionnement en arrière-plan” button and, if needed, allow PhoneMic
  in the manufacturer's battery settings.
- Echo reduction works only if the sound plays on the PC default output and the phone hears the
  speakers. A small amount can remain; headphones remove the echo completely.
- Windows Firewall: on first launch, allow PhoneMic on private networks
  (TCP 47811 and UDP 47812).

## How it works

- Discovery: UDP 47812. The PC broadcasts `PHONEMIC|1|<port>|<name>` every second;
  the phone sends a `PHONEMIC_PROBE` probe and gets an immediate answer.
- Audio: TCP 47811. Header `PMIC` + version + sample rate + channels + bits, then frames
  `[4-byte length LE][16-bit PCM]` of 20 ms.
- PC: .NET 11 WinForms + NAudio (shared WASAPI, automatic format conversion).
  Echo reduction: WebRTC AEC3 (WebRTC Audio Processing Module, package `SoundFlow.Extensions.WebRtc.Apm`),
  with the PC default output captured as a loopback reference.
- Phone: plain Java, no external component, `AudioRecord` (MIC or VOICE_RECOGNITION),
  foreground service, automatic restart after boot.

## Build from source

PC (requires the .NET 11 SDK):

```bash
cd pc
dotnet publish PhoneMic/PhoneMic.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ../dist
dotnet publish PhoneMic.Setup/PhoneMic.Setup.csproj -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ../dist
```

Android (requires JDK 21 and the Android SDK, platform 35 + build-tools 35.0.0):

```bash
PM_TOOLS=/path/to/tools bash android/build-apk.sh   # tools/jdk and tools/sdk
```

Sources: `pc/PhoneMic` (app), `pc/PhoneMic.Setup` (installer), `pc/Shared` (protocol and VB-Cable),
`android/app/src/main` (Android app).

French README: [README.fr.md](README.fr.md)

## License

PhoneMic is free software under the **GNU General Public License v3.0** — see [LICENSE](LICENSE).
You can use, modify and share it. If you share it or a modified version, you must
share the source code too, under the same license.

Third-party libraries: NAudio (MIT), VB-Cable (donationware, vb-audio.com), WebRTC Audio Processing
Module / AEC3 (BSD-3-Clause) via SoundFlow.Extensions.WebRtc.Apm (MIT).

## Support

PhoneMic is free. If it helps you, buy me a coffee:

[![Buy Me a Coffee](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/Y1S32DARR7)
