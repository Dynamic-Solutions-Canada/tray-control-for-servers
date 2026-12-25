> **Scope:** the Linux version of Tray Control for Servers: what users get, its limits, where it stores data, how it is built and released, and the draft app standards that come out of it.
> **Governs:** `linux/**`

# Tray Control for Servers on Linux

A native Linux version, delivered as one AppImage on this repo's GitHub Releases, free. It shares the Windows app's version and `v*` tag. It follows [Little Launcher's Linux app](https://github.com/Dynamic-Solutions-Canada/little-launcher/tree/main/linux) in its toolkit, tray, popup placement and updates. **Not released yet:** the first release goes out together with a Windows version, after 1.0.0 is certified.

## The shape

| Part | Built with | Does |
| --- | --- | --- |
| Interface | Python and Qt Widgets | Tray icon, popup, window, settings, dialogs, updates |
| Core | This repo's C# code, compiled for Linux | SSH connections, readings, Docker, storage, the SSH config editor, all wording |

They exchange one JSON message per line over the core's input and output; [Messages.cs](../linux/core/Protocol/Messages.cs) and [Session.Requests.cs](../linux/core/Host/Session.Requests.cs) describe them. The core ends when its input closes, and the interface starts it again if it ever ends by itself.

A second copy of the logic in Python was ruled out because every later change to what counts as failing, how a config is edited or how a stack is recreated would have to be made twice. A C# interface was ruled out because it would draw its own controls instead of the desktop's.

## What the user gets, by desktop

| | KDE Plasma | GNOME |
| --- | --- | --- |
| Tray icon | Built in | Needs the AppIndicator extension: Ubuntu includes it, Fedora doesn't |
| One click on the icon | Opens the popup | Opens the icon's menu, with Servers at the top |
| Popup beside the icon | Yes, after the user turns on a small KWin script | No, an ordinary window |

Without a tray, the app opens its window after 10 seconds and says why. When a tray that was there goes away, only the window's notice says so. "This computer" is read with the same script as a server, so its Docker containers show too, which the Windows app doesn't offer.

## How it compares with Windows

Every screen has the Windows app's layout, order, sizes and wording, compared side by side with the Windows app's own screens on 2026-12-24. What differs does so on purpose:

- **Solid surfaces** instead of acrylic. As on Windows, cards and buttons stand out by their fill, without outlines; the light theme has a faint one. What floats, such as a menu, keeps a thin line.
- **The desktop's own** font, light or dark theme, window frame and dialog windows; on KDE its colours and accent colour too. A dialog's title is in its title bar.
- **Its own icons** for servers, terminals and disks, because Windows' come from a font that can't be shipped.
- **No menu button** that folds the navigation, which always shows.
- **"Our other apps"** lists the same apps from the same catalogue. Its buttons open an app's website where there is one, and otherwise its Microsoft Store page.

## Limits and defaults

| What | Value | Reached, or noticed, when |
| --- | --- | --- |
| Systems | 64-bit Intel and AMD; Debian 12, Ubuntu 24.04 or newer | Older systems and ARM can't start it |
| Update check | 15 seconds after the start, then every 6 hours; download and install only on a click | A line at the top of the window, and About |
| Update download | At most 1 GiB and one hour; the previous version is kept beside the new one | About says that it failed, and the installed version stays |
| Start at login | On; the app's Settings or the desktop's own turn it off, and the app never turns it back on by itself | First start |
| Desktop without a tray | The window opens once, 10 seconds after the start | The panel may still be starting until then |
| "Our other apps" | The catalogue is fetched each time the page opens: 10 seconds a request, 30 in all, 1 MiB a file, 50 apps | The page shows the last copy, or the one in the package |
| KWin script | Off until turned on, loaded only while the app runs | Asked once on KDE, and in Settings |
| Log | 1 MiB, plus one previous file | Never noticed |
| Core that ended by itself | Started again after 1, 5, then every 30 seconds | The figures stand still until then, and the log says why |

Readings, reconnecting, Docker and storage have the Windows app's rules, because the code is the same. The app ID `ca.dynamicsolutions.traycontrolforservers` and the AppImage's name are permanent after the first release: installed copies look for the file by its name.

## Where it stores data

The app uses the user's own `ssh` and `~/.ssh/config`, as on Windows. Besides the servers and registries in [development.md](development.md#where-the-app-stores-data), it asks `api.github.com` for this repo's latest release, and downloads from GitHub when the user installs an update. Opening "Our other apps" fetches the public catalogue and its icons from `raw.githubusercontent.com`; nothing is fetched before. The requests name no app version and nothing about the user.

| What | Where |
| --- | --- |
| Settings and their backups, `interface.json`, `host.log` | `~/.config/ca.dynamicsolutions.traycontrolforservers/`, readable by the user only |
| Menu entry and icon | `~/.local/share/applications/`, `~/.local/share/icons/` |
| Start at login | `~/.config/autostart/` |
| KWin script, when turned on | `~/.local/share/ca.dynamicsolutions.traycontrolforservers/` |
| The last catalogue of "Our other apps" | `~/.cache/ca.dynamicsolutions.traycontrolforservers/promoted-apps/` |
| A lock and a socket for one copy at a time | `$XDG_RUNTIME_DIR`, or `~/.cache/ca.dynamicsolutions.traycontrolforservers/` on a system without it |
| The version before an update | A hidden `.previous` file beside the AppImage |

An AppImage has no uninstaller: deleting the file leaves these behind.

## Building

Needs Docker; nothing is installed on the host. The first run builds a Debian 12 image with every tool in it.

| Command | What it does |
| --- | --- |
| `npm run verify:linux` | Compiles the core, then checks the interface's style and runs its unit tests |
| `npm run test:linux` | Only the interface's checks; also part of `npm test` |
| `npm run format:linux` | Applies the style |
| `npm run preview:linux` | Draws every window into `.artifacts/evidence/linux-preview/` with pretend servers; takes a theme and a language |
| `npm run package:linux` | Builds the AppImage into `.artifacts/packages/<version>/` |

`linux/packaging/check-systems.sh` starts the package on Debian 12 and Ubuntu 24.04. The AppImage runtime is locked by checksum in `runtime-lock.txt`, and packaging runs without a network. Every library in the package has its licence in the bundled third-party notices; packaging fails when one is missing.

`ci.yml` packages the app when something it is made from changed. On a tag, `build-msix.yml` attaches the AppImage and `SHA256SUMS` to the GitHub Release.

### Checking on a real desktop

Unit tests and previews don't prove the tray, the popup's place, terminals, start at login, sign-out, or restarting into an update. Check those on the `linux` test VM of windows-build-tools, on KDE and on GNOME, before a release. Checked by hand on Ubuntu 26.04 on 2026-12-24: all of them, with a stand-in for GitHub in the update test. Not checked: a screen with scaling, several screens, X11, Fedora, and other desktops.

## Draft app standards

To be proposed for `app-standards` as a Linux stack page. They come from Little Launcher and held up here:

- **Where it lives:** a native Linux version is in `linux/` in the product's repo, shares its version and `v*` tag, and shares catalogs and data formats with the Windows app.
- **Toolkit:** Qt Widgets with PySide6 for native apps, Electron only for web content (D-057 already covers web products).
- **Shared logic:** logic that already exists and is tested in C# runs as a separate process, and is not written again in Python.
- **Tray:** the desktop's own StatusNotifierItem protocol rather than Qt's tray icon, which doesn't say where it was clicked, with a menu that can do everything a click can, and a stated fallback where there is no tray.
- **Popup placement:** an optional KWin helper that the user turns on; never installed silently.
- **Delivery:** AppImage only, built in a Debian 12 container without network, with the runtime locked by checksum.
- **Updates:** per DIST-10: a fixed repo and file name, size and checksum verified, the previous file kept, installed only on a click.
- **Files:** XDG folders, private file permissions, menu and login entries that point at the AppImage itself and not at its temporary mount.
- **Commands:** `verify:linux`, `test:linux`, `format:linux`, `package:linux`, `preview:linux`.
- **Testing:** portable tests in CI, pictures of every window drawn without a desktop, a start on the oldest supported systems, then the Linux test VM on both KDE and GNOME before a release.
- **Code style:** Python formatted and linted by one shared configuration. Little Launcher has none, and its dense one-line style is not to be copied.
- **Sign-out:** an AppImage's files can vanish before the app has ended, so it ends quietly when they do. Otherwise every sign-out leaves a crash report.
