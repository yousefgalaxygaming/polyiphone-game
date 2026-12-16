# PolyiPhone

**PolyiPhone is an unofficial app that brings Polytoria to iPhone and iPad.**

[Polytoria](https://polytoria.com) is a free online platform where people build
and play 3D games. Its game client is open source and made for computers.
polyiphone takes that open-source client and builds it as a real iOS app
(native ARM64, no emulator), with touch controls made for a phone or tablet.

> **Status: early beta, work in progress.** The app builds, opens, shows its
> launcher and signs you in through an in-app browser. **Joining a game does not
> work yet.** See [Current status](#current-status).

> **Not affiliated with Polytoria.** polyiphone is an independent fan project.
> It is not made, endorsed or supported by Polytoria. Polytoria's name, logos
> and other brand assets belong to them and are not part of this repository.

## What is polyiphone?

- **What it is:** a community-made iOS and iPadOS app, built from Polytoria's
  public Godot client, with its own launcher, in-app browser, touch controls
  and settings.
- **Who it is for:** people who want to play Polytoria on an iPhone or iPad and
  are happy to install an unsigned app themselves (sideloading).
- **What it is not:** it is not an official Polytoria app, it is not on the App
  Store, and it does not bypass Polytoria's login or servers. Playing needs
  details that only Polytoria can provide (see below).
- **Where it is today:** you can install it, open it, sign in and change
  settings. You cannot play yet.

## At a glance

| | |
| --- | --- |
| Platform | iOS 15+ and iPadOS, ARM64 (landscape) |
| Based on | The open-source Polytoria client (Godot 4.7.2, C# / .NET 10) |
| Install | Sideload the unsigned IPA from [Releases](../../releases) |
| Maker | A community fan project, unofficial |
| Stage | Early beta, joining games not working yet |

## Features

- **Launcher.** The app opens straight to a simple launcher with **Polytoria**
  and **Settings** buttons. It does not connect to any server when it starts.
- **In-app browser.** The Polytoria button opens polytoria.com inside the app
  (a native `WKWebView`) with Back, Forward and Close buttons, so you can sign
  in, browse worlds and press Play without leaving the app.
- **Game-link hand-off.** The browser catches `polytoria://` game links and
  passes the session token to the Polytoria client (`ClientEntry`).
- **Touch controls.** A floating left-thumb joystick, right-thumb camera look,
  two-finger pinch to zoom (zoom all the way in for first person), Jump,
  Sprint and Interact buttons, a three-slot hotbar and extra key buttons
  (F, Q, R, C).
- **In-game menu.** The round **Menu** button (a bold **P** with three lines)
  opens the Settings screen, with a **Leave** button at the bottom. Tap Menu
  again to close it. Leave asks "Are you sure you want to leave the game?" and
  then returns you to Polytoria's website in the in-app browser. There is also
  a chat button. These are not tested in a real game yet.
- **Settings.** 3D render scale (50% / 75% / 100%), max FPS (30 / 60 / 120 /
  144), an **FPS counter** switch and camera sensitivity, with a **Save
  changes** button. Your choices are remembered after you restart the app.
- **Native ARM64.** Built for iOS (arm64) with .NET 10 NativeAOT, Godot 4.7.2
  and Xcode.

## Current status

| Part | State |
| --- | --- |
| Build and IPA packaging | Working |
| App opens, launcher shows | Working |
| In-app browser and sign-in | Working |
| `polytoria://` link hand-off | Working |
| Joining a game | **Not working yet** |

Joining a game stops with *"Client Connector component missing"*. The public
Polytoria source has an empty slot for the "Client Connector", the part that
turns the login token into a game-server address, and Polytoria has not
published its implementation. Until the details are available, polyiphone
cannot connect to game servers.

## Download

Go to the [**Releases**](../../releases) page of this repository and download
`polyiphone.ipa`. The IPA is **unsigned**, so you need to sign and install it
yourself with a sideloading tool such as SideStore, AltStore, Sideloadly,
Feather or ESign.

> polyiphone is in **early beta**. A release may not be available yet, and
> joining games does not work yet. Check back later.

## How to install

polyiphone is not on the App Store. You install it by signing the IPA with your
own Apple ID or certificate. The steps are the same for every tool, and you can
do them on the iPhone or iPad itself.

1. **Download the IPA.** Open the [Releases](../../releases) page on your device
   and download `polyiphone.ipa` from the latest release. Save it to the Files
   app.
2. **Pick a signing tool.** Use one you trust and already have, for example
   ESign, SideStore, AltStore, Sideloadly or Feather. Follow that tool's own
   setup guide if you have not used it before.
3. **Import and sign.** Open the tool, import `polyiphone.ipa`, choose your
   certificate or Apple ID, and sign it.
4. **Install.** Tap Install in the tool. The polyiphone icon (a white **P** on
   dark blue) appears on your Home Screen.
5. **Trust the developer.** If iOS says the app is from an untrusted developer,
   open **Settings > General > VPN & Device Management**, tap your certificate
   or Apple ID and choose **Trust**.
6. **Open the app.** It opens to a launcher with **Polytoria** and **Settings**
   buttons. Tap **Polytoria** to sign in through the in-app browser.

Notes:

- Apps signed with a free Apple ID usually stop working after **7 days** and
  need to be signed and installed again. Paid certificates last longer.
- Reinstalling over the old copy keeps your settings. If the Home Screen still
  shows an old icon, delete the app and install it again.
- Joining games does not work yet (see [Current status](#current-status)), so
  you can open the app, sign in and use the settings, but not play.
- Only download polyiphone from this repository's Releases page. Do not trust
  copies from other sites.

## Project structure

- `.github/workflows/build-polyiphone.yml` - the cloud build. It builds Godot,
  exports the game pack, compiles the C# code as a NativeAOT library, builds
  the native iOS bridge and packages the IPA.
- `Polytoria/scripts/mobile/PolyTouchControls.cs` - the launcher, settings
  screens, touch HUD and the `polytoria://` hand-off.
- `Polytoria/` - the open-source Polytoria Godot client.

## Credits

- **[Polytoria](https://polytoria.com)** for the open-source client this port is
  built on. Their source is used under the Mozilla Public License 2.0.
- **[PolyDroid 2](https://github.com/cetotos/polydroid2)** by **cetotos**, the
  Android project that inspired the launcher idea and layout (a simple
  Polytoria and Settings launcher with an in-app browser). polyiphone is a
  separate project, written from scratch for iOS, and it does not contain
  PolyDroid's code. Thank you, cetotos, for the idea.
- **[Godot Engine](https://godotengine.org)** and the **.NET** team.

## License

Source files from the Polytoria client stay under the
[Mozilla Public License 2.0](LICENSE). Files changed or added here are also
shared under the MPL-2.0. See `CONTRIBUTING.md` and `DCO.md`. Third-party
assets and native binaries keep their own licenses.

If you are a rights holder and want something changed or removed, please open
an issue and it will be looked at right away.
