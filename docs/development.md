> **Scope:** Building, checking and installing Tray Control for Servers, and where it stores data.
> **Governs:** `Directory.Build.props`, `package.json`, `windows-build.json`, `TrayControlForServersMSIX/**`

# Tray Control for Servers development

This page is about the Windows app and what both apps share. The Linux version's building, data and checks are in [linux.md](linux.md).

## Prerequisites

- Linux with this repository cloned on it, including submodules: clone with `--recurse-submodules`, or run `git submodule update --init` (the app builds on `external/winui-app-kit` and `external/promo`).
- [lefthook](https://lefthook.dev) for the git hooks in `lefthook.yml`: run `lefthook install` once after cloning. Its secrets check is the kit's `scripts/devkit precommit`, which needs Node 22.12 or later, below 25, and installs its pinned tools inside the kit on first use.
- Node.js for the root `npm run` commands, and Python 3 for the catalog check.
- The [shared Windows build tools](https://github.com/Dynamic-Solutions-Canada/windows-build-tools), which run the Windows build from Linux and document their own Windows-side requirements, the disposable Windows TEMP copy and the local build VM.

## Build and install

Run these from the repository root:

| Command | What it does | What it proves |
| --- | --- | --- |
| `npm run verify:desktop` | Debug compile on Windows | The app compiles, XAML included |
| `npm run package:desktop:dev` | Signed dev MSIX | The package builds; not that it installs or runs |
| `npm run install:desktop -- --store-identity` | Builds a Store-identity bundle, installs it over the Store copy and launches it (only for an update-over-Store test; see below) | That it installs and starts; check behaviour in the app |
| `npm run install:desktop` | Builds the separate dev-identity MSIX and launches it (one-off tests only) | That it installs and starts |
| `npm run package:desktop` | Unsigned Store MSIX | The Store package builds, with manifest text resolved for every language |

Signed dev builds (`package:desktop:dev`, `install:desktop`) install under the separate dev identity `TechnicallyReal.TrayControlForServers`, so they never replace a Store install; `npm run install:desktop -- --store-identity` builds a signed bundle with the Store identity, signed with the windows-build-tools dev key made for the Store publisher (`store_publisher` in `windows-build.json`, `CN=B55B96A5-F10C-49D3-8D0B-7260EDBE7625`), and installs it over the Store copy (Windows rejects a plain MSIX over an installed bundle). Use it only when an update-over-Store test is asked for: the Store never updates a developer-signed package under its identity again, and getting back means uninstalling, which deletes the app's settings (back up `settings.json` from the package's `LocalCache\Roaming\TrayControlForServers` first, then reinstall from the Store and restore it). The usual way to try a build is the dev identity: stop the running Store copy (its processes only), `npm run install:desktop`, test, then remove the dev package (`Get-AppxPackage TechnicallyReal.TrayControlForServers | Remove-AppxPackage`) and start the Store copy again. `npm run package:desktop` uses the Store identity for upload. It is `DynamicSolutionsCA.TrayControlforServers`, with a small "for", as Partner Center assigned it, in `Package.appxmanifest` and `windows-build.json`. Never uninstall to get past an update error.

Packaging runs winui-app-kit's `build/build-msix.ps1`, configured by `windows-build.json` (the manifest folder, the dev and Store identities, and `manifest_strings`, which writes the manifest's translated text from the catalogs). `<Version>` in `Directory.Build.props` is the only version source. Dev builds raise the revision only in the staged copy, so the tracked version changes only for a release.

The app icon and MSIX images come from the SVG masters in `assets/brand/` (`icon.svg`, and `icon-mono.svg` for the light taskbar), sized by devkit through `npm run icons`, which writes `TrayControlForServersMSIX/Images/`, `TrayControlForServers/Resources/TrayControlForServers.ico` and `.png`, and `assets/generated/` (the README, website and promo icon). The output is committed; never edit it by hand.

## Checks

`npm run validate` is the Linux gate. It runs, in order:

- `npm run format:check`: every C# project outside `external/` matches the root `.editorconfig`, which is winui-app-kit's file copied unchanged from the tag the app pins; never hand-edit it. `npm run format` rewrites the files.
- `npm run notices`: the kit's notices generator (HYG-3), run on the last restore (`format:check` restores first). It writes a preview to `.artifacts/THIRD-PARTY-NOTICES.txt` and fails when a package's licence can't be shipped; the packaging script writes the real file into every package, so nothing is committed. The About page's link opens that bundled copy.
- `npm run check:gitignore`: `.gitignore` ends with winui-app-kit's shared block, unchanged.
- `npm run check:icons`: the committed app icons (`TrayControlForServersMSIX/Images/`, the `.ico` and `.png` and `assets/generated/`) are exactly what devkit makes from the masters in `assets/brand/`. After changing a master, run `npm run icons` and commit the output. It needs Node 22.12 or later, below 25.
- `npm run check:l10n`: winui-app-kit's catalog check, set up by the `localization` block in `windows-build.json`. Every catalog has the same keys and `{{placeholders}}`, every key is used and every used key exists, no text contains an em dash, the app defines no `kit.` key, and the manifest languages match the family's list.
- `npm run check:listing`: the Store listing text and the current version's release notes fit the Store's limits and match the README tagline.
- `npm run check:screenshots`: the Store screenshots in `store-assets/microsoft/screenshots/` are winui-app-kit's renders of the raw test-VM captures in `store-assets/raw/microsoft/` (dark, 100% scale, window effects, the dark wallpaper, each with its `.json` sidecar), and their captions match `listings.json`. `npm run shots:render` re-crops them after a recapture; see `store-assets/README.md`.
- `npm run check:hero`: the generated first Store screenshot in each listing locale is exactly what devkit draws from the tray list capture, the icon and the `heroHeadline` and `heroSubline` in `listings.json`. After changing any of them, run `npm run hero` and commit the output. The first run downloads devkit's pinned fonts (about 27 MB) into the user's cache.
- `npm test`: every portable harness under `tests/`, found by winui-app-kit's `scripts/run-tests` without a hand-kept list. Each has a README saying what it covers and does not prove: the SSH config editor, the script and the figures made from it, the Docker and storage scripts and rules, the connection rules, the settings file (the kit's real store and this app's schema steps, against real files), and the Linux app's core. `tests/linux-interface.test.sh` runs the Linux interface's own checks in a container, so `npm test` needs Docker.

Formatting and tests run through winui-app-kit's `scripts/dotnet`, which uses the .NET SDK pinned in `global.json` when it is installed and otherwise its Docker image, capped at 3 GB (`KIT_DOTNET_MEMORY`). Run them as a non-root user. Run `npm run validate` and `npm run verify:desktop` before finishing a change.

### CI

`ci.yml` runs `npm run validate` on Linux for every push to `main` and every pull request. It also compiles the app on Windows for x64 and ARM64 (Debug, the same compile as `verify:desktop`) when app source, packaging, submodules or build configuration changed, and packages the Linux AppImage and starts it on the oldest supported systems (`linux-appimage.yml`) when anything it is made from changed. `codeql.yml` scans the C# and Python code and the workflows on each push, each pull request and weekly, leaving out `external/`. Dependabot proposes grouped NuGet, Python and GitHub Actions updates weekly, and fixes to the Debian 12 image that builds the AppImage; the Windows App SDK and NLog move with winui-app-kit instead.

### Manual checks in the installed app

The harnesses cannot see the screen, `ssh.exe` or Windows. Before a release, install the dev-identity build in the `win11` test VM (or on a PC, with the Store copy stopped) and check it against [test servers](#test-servers):

- The first start with no `.ssh` folder: the window invites you to add a server, and adding one creates the config.
- A server the PC has never connected to says so; confirming it in Terminal brings it online without another click.
- The flyout shows figures within a second of opening, and they roughly match `top`, `free` and `iostat` on the server. With the flyout and window closed for a minute, opening it shows full graphs at once, and `ssh.exe` uses next to no CPU.
- Stop a test server: it goes amber within about 15 seconds, and comes back by itself after it starts again.
- A refused sign-in, a wrong port, a changed host key and a mistake in the config each show their own explanation.
- Add, edit, rename and remove a server, then compare the config with `config.before-tray-control`: only the intended lines changed. `ssh <name>` works from a terminal. An edit made in another editor shows up in the app.
- Terminal opens in the default terminal app, asks for a password when it needs one, stays open after a failed connection, and closes after `exit`.
- The tray icon: no dot with an empty list, green, amber; the tooltip summary. Click and double-click both open the flyout once.
- End the app from Task Manager: its `ssh.exe` processes end too.
- Settings: start at sign-in, theme, and a language change that relabels the flyout, the window and the tray tooltip without reopening them. Reset settings asks first, then puts theme and language back and empties the server list, without changing Start with Windows or the SSH config.
- This PC: its figures roughly match Task Manager's (Task Manager's CPU counts turbo speed, so it can read higher), its Terminal opens an ordinary terminal, and hiding it and bringing it back in Settings changes the popup, Overview and the navigation at once.
- Task Manager's Details tab: `ssh.exe` always has below normal priority, and `TrayControlForServers.exe` only while no window of it is open. A terminal opened from the app has normal priority.
- A container test server: its page asks for the link speed, and after entering one (Edit keeps it) the network shows a percentage, a coloured graph and a gauge in Tiles, for the last minute too.
- A test server with Docker (a pretend `docker` program on the path is enough): a failing container shows under the server's name, in the popup's list and in its open stack, and turns the tray icon amber; its logs button opens a terminal that stays open. Its menu and its stack's menu start, stop, restart, pull and recreate, and remove or take down, asking first for all but Start and Restart; with its folder entered under Edit, a stack that is down stays listed and comes back with Compose up; the progress shows in the stack and the popup stays in step. Both Docker switches in Settings and the one in Edit take effect without reconnecting.
- Storage: a server's page lists the same partitions as `df`, and this PC's its fixed drives. Lowering the percentage or raising the GB in Settings brings up warnings at once; an emptied box goes back to the saved value.
- Settings from an earlier version survive the update, and a second launch opens the window of the copy already running instead of starting another.
- Exit from the tray menu removes the tray icon and ends the app at once, without a pause, and the log for that run ends with "Exit requested" and has no "Orderly shutdown took longer" warning.
- About: the identity card with the icon and version, Check for updates (opens the Store's updates page when installed from a package), each link, and "Open logs folder" opening the folder with the current log.
- A settings file that can't be read (replace `settings.json` with text that isn't JSON, then start the app): the window opens on Settings with the "settings were reset" notice naming the `.bad` backup, also when started at sign-in.
- Light, dark and high contrast.

### Test servers

Never test against a real server. A disposable one is an Alpine container with `openssh-server`, a user with a throwaway key, and its port published on `127.0.0.1`; limit it (`--memory 512m --cpus 1`) to check container limits. The test VM reaches it through a reverse tunnel from this machine, opened in a shell that holds the VM (`app_test_use win11`, then `app_test_lock`):

```bash
app_test_ssh -N -R 22301:127.0.0.1:22301
```

The VM's `.ssh\config` then names `127.0.0.1` port 22301. End the tunnel and remove the containers afterwards.

## Releases

Releases follow the `release` skill ([.agents/skills/release/SKILL.md](../.agents/skills/release/SKILL.md)). In short:

1. Write the notes for the new version as user-facing bullets in `release-notes/<version>.md`, plus one translated file per other wording catalog, and get them approved before anything else changes.
2. Set `<Version>` in `Directory.Build.props`, run `npm run validate` and `npm run verify:desktop`, and commit the version and notes together as `Bump version to v<version>`.
3. Tag `v<version>` (annotated) and push the branch and tag together.
4. The "Build and Package" workflow (`build-msix.yml`) runs the gate, builds x64 and ARM64 packages as a check, builds the Linux AppImage, and creates the GitHub Release from the notes, with the AppImage and `SHA256SUMS` attached. The Release carries no Windows package: that is a paid Microsoft Store app, so the Store is its only download.
5. The same tag runs "Publish to Microsoft Store" (`store-publish.yml`): the gate, then winui-app-kit's reusable Store workflow builds both architectures, uploads them to Partner Center with each locale's "What's new" from the notes files and its listing text and screenshots from `store-assets/`, and stops at a draft (REL-7). Its summary names the draft ID.
6. Submitting the draft for certification is a separate, deliberate step: run "Publish to Microsoft Store" manually on the same tag with `submit_draft` set to that ID and `no_commit` unchecked. A manual run with `dry_run` checks everything without any Store call.

The app has been in the Store since December 28, 2026 (Store ID `9NCH8BGX7TRD`); its first submission was completed in Partner Center by hand (REL-7), because Microsoft's submission API can't create it. `credential-expiry.yml` fails weekly from 60 days before the Store secret expires (the organisation variable `STORE_SECRET_EXPIRES`). Both Store workflows call the kit's reusable ones; their `uses:` tag must equal the `external/winui-app-kit` pin.

The Store listing text is in `store-assets/microsoft/listings.json`, with its limits, the claims it must keep true and the console-only fields in [listings.md](../store-assets/microsoft/listings.md). `npm run check:listing` checks it and the current version's notes.

## Where the app stores data

Tray Control for Servers collects no telemetry or crash reports. It reads the user's SSH config (`%UserProfile%\.ssh\config` and the files it includes), and watches that folder for changes to the config and `known_hosts`. It never opens a key file: Windows' `ssh.exe` does, with the user's own settings.

It reads this PC's processor, memory, disk and network counters from Windows at the same pace as the servers', and how full its fixed drives are once a minute, unless the user hid this PC. They are kept in memory only and never leave it.

It makes these connections, and sends nothing about the user anywhere else:

- **Servers in the list:** for each server the user added, `ssh.exe` keeps one connection open for as long as the app runs, signed in as the user. A short script goes with it, is not saved on the server, reads counters from `/proc` and `/sys` when asked, and ends with the connection. Readings are asked for once a second while the flyout or window is open, and every 10 seconds otherwise; SSH also sends its own keep-alive every 5 seconds. The server's own sign-in log records the connection. Unless the user turned Docker off, a second script asks the server's Docker for its containers and their images every 30 seconds, and changes nothing. Where the user entered stack folders, it also lists the compose files in them and reads the lines that name a stack from those and their `.env` files. Only when the user picks an action on a container or stack does the app send one that starts, stops, pulls, recreates or removes; it reads the stack's compose files where they are and writes none, and it runs to its end even when the connection breaks. Another script asks `df` (and `zfs list`) how full the server's own disks are, once a minute. The answers are kept in memory only.
- **Image registries (off by default):** with "Check for image updates" on, each server, not the PC, asks the registries its images come from about each tag once a day, after the app starts, and when the user chooses "Check for updates". The registry sees the server's address and the image's name, and, where the server's own Docker is signed in to a registry other than Docker Hub, that account.
- **"Our other apps":** when the page opens, it downloads the app catalogue (`apps.json`) and its icons from the apps-promo repository on GitHub (`raw.githubusercontent.com`), so GitHub sees the request's IP address.
- **Check for updates (About page):** a packaged install opens the Microsoft Store's updates page and makes no request itself. A copy run without a package asks this repo's GitHub Releases (`api.github.com`) for the latest version.

The About page's links (source, privacy policy, support, licence) open in the browser, and its third-party notices link opens the bundled file in the default text app, only when clicked.

The editor changes a file outside the app: the SSH config, which every SSH program on the PC shares. The changes stay after uninstall, because they are the user's.

It writes:

| What | Where | After uninstall |
| --- | --- | --- |
| Settings (`settings.json`) | `%AppData%\TrayControlForServers\` | Removed, see below |
| Settings backups: `settings.json.v<version>.bak` before an upgrade, `.bad` for an unreadable file, `.<time>.reset` after Reset settings | `%AppData%\TrayControlForServers\` | Removed, see below |
| Logs (`logs.<start time>.txt`, the last few kept) | `%AppData%\TrayControlForServers\` | Removed, see below |
| Start at sign-in | The package's startup task | Removed with the package |
| Servers added or changed in the app | `%UserProfile%\.ssh\config` | Kept |
| The SSH config from before the app's last edit (one copy, replaced by each edit) | `%UserProfile%\.ssh\config.before-tray-control` | Kept |
| "Our other apps" cache (`apps.json` and icons) | The package's `LocalState\PromotedApps\` | Removed with the package |

Every install, including dev installs from `install:desktop`, is an MSIX package, so Windows redirects `%AppData%\TrayControlForServers\` into the package's own data folder and deletes it on uninstall. The About page's "Open logs folder" opens the real location. A copy run without a package (straight from a build output folder) writes to the real `%AppData%\TrayControlForServers\`, keeps the promo cache in `%LocalAppData%\TechnicallyReal\PromotedApps\` and, for start at sign-in, sets a `HKCU\...\CurrentVersion\Run` value; all three remain until removed by hand. A packaged copy removes such Run values when it starts.

Windows redirects only folders the packaged app creates itself: if `%AppData%\TrayControlForServers\` already existed when the package was first installed (from a copy run without a package), the packaged app keeps using the real folder, and it remains after uninstall. DisplaySwitchr saw this on 2026-11-16; it applies to this app the same way.

This list has not yet been confirmed against a real uninstall.

There is nothing to back up or export beyond `settings.json` and the SSH config itself; the promo cache is downloaded again when needed. Reset settings (Settings page) starts again from the defaults and keeps the old file as a `.reset` backup. To delete all data, uninstall the app, and delete the config backup.
