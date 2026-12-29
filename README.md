<p align="center">
  <img src="assets/generated/icon-256.png" alt="Tray Control for Servers" width="120">
</p>

<h1 align="center">Tray Control for Servers</h1>

<p align="center">
  See the CPU, memory, disk and network use of your servers in the Windows tray.
</p>

<!-- Badges follow README-3 (D-134): the store first, then the shared Linux badge copied from app-standards. -->
<p align="center">
  <a href="https://apps.microsoft.com/detail/9NCH8BGX7TRD"><img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Get Tray Control for Servers from the Microsoft Store" height="56" align="middle"></a>
  &nbsp;
  <a href="https://github.com/Dynamic-Solutions-Canada/tray-control-for-servers/releases/latest"><img src="assets/badges/linux.svg" alt="Download Tray Control for Servers for Linux (AppImage)" height="56" align="middle"></a>
</p>

<p align="center">
  <img src="store-assets/microsoft/screenshots/en-US/00-hero-dark.png" alt="Tray Control for Servers's name and the headline &quot;Your servers, at a glance.&quot; on a green panel, beside the app's real tray popup, enlarged: this PC and four servers, each with the last minute of its CPU, memory, disk and network use as small graphs, and a Terminal button." width="760">
</p>

<p align="center">
  <img src="store-assets/microsoft/screenshots/en-US/02-overview-dark.png" alt="The Overview page: every server in the list, with its use and a menu" width="250">
  &nbsp;
  <img src="store-assets/microsoft/screenshots/en-US/03-server-dark.png" alt="A server's page: the last minute of its CPU, memory, disk activity and network as graphs, and its disks" width="250">
  &nbsp;
  <img src="store-assets/microsoft/screenshots/en-US/04-docker-dark.png" alt="Docker containers on a server's page, by compose stack" width="250">
</p>

If you look after a few Linux servers, checking on them usually means opening a terminal for each one. Tray Control for Servers puts the answer in the tray, on Windows and Linux: one click shows how busy every server is right now, and one more opens a terminal on it. It connects over plain SSH, with your own keys, and installs nothing on the servers.

## Features

- **Every server at a glance:** click the tray icon for each server's CPU, memory, disk and network use, updated every second.
- **See what is filling up:** each figure has an upright bar that turns from green through amber to red. Show the servers as a table, tiles or filling boxes, in the order you like.
- **A terminal in one click:** each server has a Terminal button that opens an SSH session.
- **Status in the tray:** a green dot means every server is online, and amber means one needs your attention. When a server can't be read, the app says why.
- **Storage that fills up:** a warning when a partition is nearly full, by the limits you set, and every partition on the server's page.
- **Docker containers:** see which containers are failing or keep restarting, grouped by compose stack, with their logs one click away. Search, filter and sort the stacks on a busy server, and update several containers in one go. Start, stop or restart a container or a whole stack, pull newer images and recreate it, or remove it, and follow every step. Volumes are never deleted. Tell the app where your stacks are, and it also lists the ones that are down, ready to start again. Turn on update checks to see which images have a newer build.
- **Nothing to install on servers:** no agent, no open port, no account.
- **Your SSH config, made easy:** servers come from your SSH config file. Add, edit or remove one in a simple form; comments and other options stay as they are, and the previous version is kept as a backup.
- **A page for each server:** graphs of the last minute, with the server's system and connection details.
- **Fits in:** follows your desktop's light or dark theme and language, and can start when you sign in.

## Get it

- **Windows:** US$0.99 on the [Microsoft Store](https://apps.microsoft.com/detail/9NCH8BGX7TRD), with a seven-day free trial. It installs and stays up to date automatically.
- **Linux:** free. Download the AppImage from the [latest release](https://github.com/Dynamic-Solutions-Canada/tray-control-for-servers/releases/latest), make it executable and run it. It tells you when there is a newer version, and installs it when you say so.

To build it yourself, follow the [development guide](docs/development.md), or [the one for Linux](docs/linux.md).

### Requirements

- Windows 11 on x64 or ARM64, with its OpenSSH client (installed by default); or Linux on a 64-bit Intel or AMD processor, Debian 12, Ubuntu 24.04 or newer, with the `ssh` command. KDE Plasma and GNOME are tested; GNOME needs the AppIndicator extension for the tray icon, which Ubuntu includes.
- For readings: a Linux server, and an SSH key that works without typing a password (a key in an SSH agent counts). The Terminal button works with any SSH server, passwords included.

## How it works

Nothing connects until you add a server. The app then keeps one SSH connection open to it, through your system's own `ssh`, so your config, keys and jump servers work as they do in a terminal. A small script, sent with the connection and never saved on the server, reads Linux's own counters each time the app asks. The app asks once a second while the tray list or window is open, and every 10 seconds otherwise, at low priority, so the graphs are filled in when you look.

The app never accepts a server's identity by itself. The first time, open the server with the Terminal button and confirm its identity there; if a known server's identity changes, the app stops and tells you.

A container is measured by its own use and limits, not its host's.

Where the account may use Docker, the app also lists the containers every 30 seconds. By itself it only looks: it starts, stops, recreates or removes containers only when you choose that in a menu, and asks first where it matters. If you turn on update checks, each server asks the registries its images come from, once a day, whether the same tag has a newer build.

Tray Control for Servers collects no telemetry or crash reports.

## Languages

Tray Control for Servers is available in English (United States and Canada), Spanish, French (France and Canada), German, Simplified Chinese, Brazilian Portuguese and Japanese. It follows your system's language unless you pick one in Settings.

## Developers

- [Development guide](docs/development.md): build, install, checks, and where the app stores data.
- [Agent instructions](AGENTS.md): architecture, behavior rules and conventions.

## License

Copyright (c) 2026 Dynamic Solutions. Licensed under the [PolyForm Noncommercial License 1.0.0](LICENSE), free for personal and other noncommercial use.
